using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Tessera.Online;

internal sealed class MatchAuthority(IConfiguration config, IHostApplicationLifetime lifetime,
    ILogger<MatchAuthority> logger) : IHostedService
{
    private readonly ConcurrentDictionary<long, TaskCompletionSource<AuthorityReply>> _pending = new();
    private readonly TaskCompletionSource<AuthorityReply> _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly SemaphoreSlim _input = new(1, 1);
    private Process _worker;
    private Task _reader;
    private long _nextId;
    private int _stopped;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        string project = config["Tessera:GodotProject"] ?? FindProject();
        var start = new ProcessStartInfo
        {
            FileName = config["Tessera:GodotExecutable"] ?? "godot",
            WorkingDirectory = Path.GetFullPath(project),
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8
        };
        foreach (var argument in new[] { "--headless", "--path", ".", "--max-fps", "60", "res://scenes/server/MatchWorker.tscn" })
            start.ArgumentList.Add(argument);

        _worker = Process.Start(start) ?? throw new InvalidOperationException("Could not start the Godot match worker.");
        _reader = ReadReplies();
        try
        {
            var reply = await _ready.Task.WaitAsync(TimeSpan.FromSeconds(20), cancellationToken);
            if (!reply.Accepted || reply.Version != RoomProtocol.Version)
                throw new InvalidOperationException("The Godot match worker has a different protocol version.");
        }
        catch
        {
            await StopAsync(CancellationToken.None);
            throw;
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_worker == null || Interlocked.Exchange(ref _stopped, 1) != 0) return;
        try
        {
            _worker.StandardInput.Close();
            await _worker.WaitForExitAsync(cancellationToken).WaitAsync(TimeSpan.FromSeconds(3), cancellationToken);
        }
        catch (Exception error) when (error is IOException or TimeoutException or OperationCanceledException)
        {
            if (!_worker.HasExited) _worker.Kill(entireProcessTree: true);
            await _worker.WaitForExitAsync();
        }

        await _reader;
        _worker.Dispose();
    }

    public async Task<AuthorityReply> Invoke(AuthorityOperation operation, string match, int team = 0, MatchAction action = null)
    {
        var command = new AuthorityCommand(Interlocked.Increment(ref _nextId), operation, match, team, action);
        var reply = new TaskCompletionSource<AuthorityReply>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending.TryAdd(command.Id, reply);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(lifetime.ApplicationStopping);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));

        try
        {
            await _input.WaitAsync(timeout.Token);
            try
            {
                var line = JsonSerializer.Serialize(command);
                await _worker.StandardInput.WriteLineAsync(line.AsMemory(), timeout.Token);
                await _worker.StandardInput.FlushAsync(timeout.Token);
            }
            finally
            {
                _input.Release();
            }

            return await reply.Task.WaitAsync(timeout.Token);
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or OperationCanceledException)
        {
            StopForWorkerFailure(error, "The Godot match worker did not answer.");
            return new AuthorityReply(command.Id, false, Detail: AuthorityProtocol.Unavailable);
        }
        finally
        {
            _pending.TryRemove(command.Id, out _);
        }
    }

    private async Task ReadReplies()
    {
        try
        {
            while (await _worker.StandardOutput.ReadLineAsync() is { } line)
            {
                if (!line.StartsWith(AuthorityProtocol.ReplyPrefix, StringComparison.Ordinal)) continue;
                var reply = JsonSerializer.Deserialize<AuthorityReply>(line[AuthorityProtocol.ReplyPrefix.Length..]);
                if (reply == null) continue;
                if (reply.Id == 0) _ready.TrySetResult(reply);
                else if (_pending.TryRemove(reply.Id, out var waiting)) waiting.TrySetResult(reply);
            }
        }
        catch (Exception error) when (error is IOException or JsonException)
        {
            logger.LogError(error, "Could not read the Godot match worker's response.");
        }
        finally
        {
            var failure = new IOException("The Godot match worker stopped.");
            _ready.TrySetException(failure);
            foreach (var entry in _pending)
                entry.Value.TrySetException(failure);
            StopForWorkerFailure(failure, "Stopping the relay without an authoritative game process.");
        }
    }

    private void StopForWorkerFailure(Exception error, string message)
    {
        if (lifetime.ApplicationStopping.IsCancellationRequested) return;
        logger.LogError(error, "{Message}", message);
        Environment.ExitCode = 1;
        lifetime.StopApplication();
    }

    private static string FindProject()
    {
        for (var directory = new DirectoryInfo(Directory.GetCurrentDirectory()); directory != null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "project.godot"))) return directory.FullName;

        throw new InvalidOperationException("Set Tessera:GodotProject to the directory containing project.godot.");
    }
}
