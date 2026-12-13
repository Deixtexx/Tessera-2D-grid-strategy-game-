using Godot;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;
using Tessera.Online;

public partial class MatchWorker : Node
{
	private const int MaxMatches = 16;
	private readonly Dictionary<string, Grid> _matches = new();
	private readonly ConcurrentQueue<AuthorityCommand> _commands = new();
	private PackedScene _arena;
	private Task _input;
	private bool _executing;

	public override void _Ready()
	{
		GameAudio.SilenceMatchWorker();
		_arena = GD.Load<PackedScene>(GameSetup.OnlineArena)
			?? throw new InvalidOperationException("The match arena could not be loaded.");
		_input = Task.Run(ReadCommands);
		Reply(new AuthorityReply(0, true));
	}

	// Godot nodes stay on the main thread. The background task only reads the relay's pipe.
	private void ReadCommands()
	{
		while (Console.ReadLine() is { } line)
		{
			var command = JsonSerializer.Deserialize<AuthorityCommand>(line);
			if (command != null) _commands.Enqueue(command);
		}
	}

	public override void _Process(double delta)
	{
		if (_executing) return;
		if (_commands.TryDequeue(out var command))
			Execute(command);
		else if (_input.IsCompleted)
		{
			if (_input.Exception != null) GD.PushError(_input.Exception.ToString());
			GetTree().Quit();
		}
	}

	private async void Execute(AuthorityCommand command)
	{
		_executing = true;
		try
		{
			switch (command.Operation)
			{
				case AuthorityOperation.Open:
					Reply(Open(command));
					break;
				case AuthorityOperation.Apply:
					Reply(await Apply(command));
					break;
				case AuthorityOperation.Close:
					Close(command.Match);
					Reply(new AuthorityReply(command.Id, true));
					break;
				default:
					throw new ArgumentOutOfRangeException(nameof(command.Operation));
			}
		}
		catch (Exception exception)
		{
			GD.PushError(exception.ToString());
			Close(command.Match);
			Reply(new AuthorityReply(command.Id, false, Detail: AuthorityProtocol.Unavailable));
		}
		finally
		{
			_executing = false;
		}
	}

	private AuthorityReply Open(AuthorityCommand command)
	{
		if (_matches.Count >= MaxMatches)
			return new AuthorityReply(command.Id, false, Detail: AuthorityProtocol.Capacity);
		if (_matches.ContainsKey(command.Match))
			return new AuthorityReply(command.Id, false, Detail: AuthorityProtocol.Unavailable);

		var arena = _arena.Instantiate<Node2D>();
		var grid = arena.GetNode<Grid>("Grid");
		grid.IsMatchAuthority = true;
		arena.Hide();
		arena.GetNode<CanvasLayer>("CanvasLayer").Hide();
		_matches.Add(command.Match, grid);
		AddChild(arena);
		if (grid.Buildings.GetMainBuilding(UnitData.Faction.Player) == null
			|| grid.Buildings.GetMainBuilding(UnitData.Faction.Enemy) == null)
			throw new InvalidOperationException("The arena is missing a core.");

		return Describe(command, grid);
	}

	private async Task<AuthorityReply> Apply(AuthorityCommand command)
	{
		if (!_matches.TryGetValue(command.Match, out var grid))
			return new AuthorityReply(command.Id, false, Detail: AuthorityProtocol.Unavailable);
		if ((uint)command.Team > 1 || !RoomProtocol.IsAction(command.Action))
			return Describe(command, grid, "Недопустимое действие.");

		var error = await grid.ExecuteAction(command.Action, (UnitData.Faction)command.Team);
		return Describe(command, grid, error);
	}

	private void Close(string match)
	{
		if (_matches.Remove(match, out var grid)) grid.GetParent().QueueFree();
	}

	private static AuthorityReply Describe(AuthorityCommand command, Grid grid, string error = null) =>
		new(command.Id, error == null, (int)grid.TurnManager.CurrentTeam,
			MatchState.Fingerprint(grid), error, grid.BattleEnded);

	private static void Reply(AuthorityReply reply)
	{
		Console.WriteLine(AuthorityProtocol.ReplyPrefix + JsonSerializer.Serialize(reply));
		Console.Out.Flush();
	}
}
