using Godot;
using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using Tessera.Online;

public partial class OnlineSession : Node
{
	private const string LocalRelay = "ws://127.0.0.1:8080/ws";
	private const ulong ConnectionTimeoutMs = 12000;
	private const int MaxQueuedActions = 128;
	private static readonly UTF8Encoding Utf8 = new(false, true);
	private readonly Queue<RoomMessage> _commits = new();
	private WebSocketPeer _socket;
	private RoomMessage _handshake;
	private string _joiningCode;
	private int _nextSequence = 1;
	private Grid _grid;
	private ulong _deadline;
	private bool _matched;
	private bool _executing;
	private MatchAction _pending;
	private bool _opponentLeft;

	public event Action Changed;
	public string Relay { get; private set; }
	public string Code { get; private set; }
	public string DisplayCode => Code == null ? null : $"{Code[..4]}-{Code[4..8]}-{Code[8..]}";
	public Uri InvitationServer { get; private set; }
	public string Notice { get; private set; }
	public bool Connecting => _socket != null;
	public bool Started { get; private set; }
	public bool IsHost { get; private set; }
	public UnitData.Faction LocalTeam => IsHost ? UnitData.Faction.Player : UnitData.Faction.Enemy;
	internal bool IsBusy => _pending != null || _executing || _commits.Count > 0;
	public string Invitation => Relay == LocalRelay ? DisplayCode : $"{DisplayCode}@{Relay}";

	public static string DefaultRelay =>
		System.Environment.GetEnvironmentVariable("TESSERA_RELAY_URL")
		?? (ProjectSettings.HasSetting("tessera/online/relay_url")
			? (string)ProjectSettings.GetSetting("tessera/online/relay_url") : LocalRelay);

	public void CreateRoom(string relay) => Connect(relay, new RoomMessage(RoomEvent.Create));

	public void JoinRoom(string relay, string invitation)
	{
		if (_socket != null) return;
		var parts = invitation.Trim().Split('@', 2);
		string code = parts[0].Trim().Replace("-", "").ToUpperInvariant();
		if (!RoomProtocol.IsCode(code))
		{
			Fail($"Проверьте код комнаты. В нём {RoomProtocol.CodeLength} букв и цифр.");
			return;
		}
		if (parts.Length == 2 && TryRelayAddress(parts[1], out var destination)
			&& (!TryRelayAddress(relay, out var selected) || destination != selected))
		{
			InvitationServer = destination;
			_joiningCode = code;
			Notice = null;
			Changed?.Invoke();
			return;
		}
		Connect(parts.Length == 2 ? parts[1] : relay, new RoomMessage(RoomEvent.Join, code));
	}

	public void ConfirmInvitation()
	{
		if (InvitationServer != null)
			Connect(InvitationServer.AbsoluteUri, new RoomMessage(RoomEvent.Join, _joiningCode));
	}

	private static bool TryRelayAddress(string relay, out Uri address) =>
		Uri.TryCreate(relay?.Trim(), UriKind.Absolute, out address)
		&& (address.Scheme == "wss" || address.Scheme == "ws" && RoomProtocol.IsLoopbackLiteral(address.Host))
		&& address.UserInfo.Length == 0 && address.Fragment.Length == 0 && address.Query.Length == 0;

	private void Connect(string relay, RoomMessage handshake)
	{
		if (_socket != null) return;
		if (!TryRelayAddress(relay, out var address))
		{
			Fail("Для онлайн-игры нужен адрес wss://. Адрес ws:// доступен только на этом компьютере.");
			return;
		}

		var socket = new WebSocketPeer
		{
			MaxQueuedPackets = MaxQueuedActions,
			InboundBufferSize = 64 * 1024,
			OutboundBufferSize = 16 * 1024
		};
		using var tls = address.Scheme == "wss" ? TlsOptions.Client() : null;
		if (socket.ConnectToUrl(address.AbsoluteUri, tls) != Error.Ok)
		{
			socket.Dispose();
			Fail("Не удалось подключиться к серверу комнат.");
			return;
		}
		Relay = address.AbsoluteUri;
		InvitationServer = null;
		Notice = "Подключение к серверу…";
		IsHost = handshake.Type == RoomEvent.Create;
		_socket = socket;
		_handshake = handshake;
		_joiningCode = handshake.Code;
		_deadline = Time.GetTicksMsec() + ConnectionTimeoutMs;
		Changed?.Invoke();
	}

	public override void _Process(double delta)
	{
		var socket = _socket;
		if (socket == null) return;
		socket.Poll();
		if (_handshake != null && socket.GetReadyState() == WebSocketPeer.State.Open)
		{
			var handshake = _handshake;
			_handshake = null;
			Send(handshake);
		}

		while (_socket == socket && socket.GetAvailablePacketCount() > 0)
		{
			var packet = socket.GetPacket();
			if (packet.Length > RoomProtocol.MaxMessageBytes || !socket.WasStringPacket())
			{
				Fail("Сервер прислал недопустимое сообщение.");
				return;
			}

			try
			{
				Receive(RoomProtocol.Decode(Utf8.GetString(packet)));
			}
			catch (Exception error) when (error is JsonException or DecoderFallbackException)
			{
				Fail("Сервер прислал недопустимое сообщение.");
			}
		}

		if (_socket == socket && !_opponentLeft && (socket.GetReadyState() == WebSocketPeer.State.Closed
			|| _deadline != 0 && Time.GetTicksMsec() >= _deadline))
			EndConnection(ConnectionClosedNotice(socket));
	}

	private string ConnectionClosedNotice(WebSocketPeer socket)
	{
		if (socket.GetReadyState() == WebSocketPeer.State.Closed && socket.GetCloseCode() == 1008)
			return RelayError(socket.GetCloseReason());
		if (_matched) return "Связь с сервером потеряна.";
		if (Code != null) return "Комната закрыта по истечении времени или из-за потери связи.";
		return Relay.StartsWith("wss://", StringComparison.Ordinal)
			? "Сервер недоступен или проверка сертификата не прошла."
			: "Сервер комнат недоступен.";
	}

	private void Receive(RoomMessage message)
	{
		if (message?.Version != RoomProtocol.Version)
		{
			Fail("Версии игры и сервера различаются.");
			return;
		}

		switch (message?.Type)
		{
			case RoomEvent.Created when IsHost && Code == null && RoomProtocol.IsCode(message.Code):
				Code = message.Code;
				Notice = "Отправьте код другу. Матч начнётся автоматически.";
				_deadline = 0;
				Changed?.Invoke();
				break;
			case RoomEvent.Matched when !_matched && RoomProtocol.IsCode(message.Code)
				&& message.Code == (IsHost ? Code : _joiningCode):
				_matched = true;
				Code = message.Code;
				_deadline = Time.GetTicksMsec() + ConnectionTimeoutMs;
				if (GetTree().ChangeSceneToFile(GameSetup.OnlineArena) != Error.Ok)
					Fail("Не удалось загрузить арену.");
				break;
			case RoomEvent.Start when _grid != null && !Started && RoomProtocol.IsState(message.State):
				if (!VerifyState(message.State)) return;
				Started = true;
				Notice = null;
				_deadline = 0;
				_grid.OnlineStarted(LocalTeam);
				break;
			case RoomEvent.Applied when Started && RoomProtocol.IsAction(message.Action)
				&& RoomProtocol.IsState(message.State) && message.Sequence == _nextSequence
				&& _commits.Count < MaxQueuedActions:
				_nextSequence++;
				_commits.Enqueue(message);
				ApplyCommits();
				break;
			case RoomEvent.Rejected when Started && _pending != null
				&& message.Sequence == _nextSequence && RoomProtocol.IsRejection(message.Detail):
				_pending = null;
				_grid.ReportAction(message.Detail);
				_grid.RefreshOnlineControls();
				break;
			case RoomEvent.Closed:
				EndConnection("Соперник покинул комнату.");
				break;
			case RoomEvent.Error:
				Fail(RelayError(message.Detail));
				break;
			default:
				Fail("Нарушена последовательность сообщений комнаты.");
				break;
		}
	}

	private static string RelayError(string detail) => detail switch
	{
		"missing" => "Комната с таким кодом не найдена.",
		"full" => "В этой комнате уже два игрока.",
		"capacity" => AuthorityProtocol.Capacity,
		"rate" => "Слишком много сообщений. Попробуйте позже.",
		"version" => "Версии игры и сервера различаются.",
		"authority" => AuthorityProtocol.Unavailable,
		_ => "Сервер отклонил сообщение комнаты."
	};

	internal void Attach(Grid grid)
	{
		if (!_matched || _socket == null) return;
		_grid = grid;
		Send(new RoomMessage(RoomEvent.Ready));
	}

	internal void Detach(Grid grid)
	{
		if (_grid == grid) _grid = null;
	}

	internal void Submit(MatchAction action)
	{
		if (!Started || IsBusy || _opponentLeft || _grid.TurnManager.CurrentTeam != LocalTeam) return;
		if (!RoomProtocol.IsAction(action))
		{
			_grid.ReportAction("Проверьте цель действия или границы поля.");
			return;
		}
		_pending = action;
		_grid.RefreshOnlineControls();
		Send(new RoomMessage(RoomEvent.Request, Action: action, Sequence: _nextSequence));
	}

	private bool VerifyState(string state)
	{
		if (MatchState.Fingerprint(_grid) == state) return true;
		Fail("Состояние арены отличается от серверного. Проверьте версию игры.");
		return false;
	}

	private async void ApplyCommits()
	{
		if (_executing) return;
		var socket = _socket;
		var grid = _grid;
		_executing = true;
		grid.RefreshOnlineControls();
		try
		{
			while (_commits.TryDequeue(out var commit))
			{
				var action = commit.Action;
				var team = grid.TurnManager.CurrentTeam;
				if (team == LocalTeam && action != _pending)
				{
					Fail("Сервер подтвердил действие, которого вы не отправляли.");
					return;
				}
				var error = await grid.ExecuteAction(action, team);
				if (_socket != socket) return;
				if (error != null)
				{
					Fail("Состояние арены разошлось. Проверьте, что у обоих одна сборка игры.");
					return;
				}
				if (!VerifyState(commit.State)) return;
				if (team == LocalTeam)
				{
					_pending = null;
					grid.ReportAction(null, action);
				}
			}
		}
		catch (Exception exception)
		{
			GD.PushError(exception.ToString());
			if (_socket == socket) Fail("Не удалось синхронизировать арену. Комната закрыта.");
		}
		finally
		{
			if (_socket == socket)
			{
				_executing = false;
				if (_opponentLeft) EndConnection("Соперник покинул комнату.");
				else grid.RefreshOnlineControls();
			}
		}
	}

	private void Send(RoomMessage message)
	{
		if (_socket == null || _socket.SendText(RoomProtocol.Encode(message)) != Error.Ok)
			Fail("Связь с сервером потеряна.");
	}

	public void Disconnect() => Reset(null);

	private void EndConnection(string notice)
	{
		if (_executing)
			_opponentLeft = true;
		else if (_grid?.BattleEnded == true)
			Disconnect();
		else
			Fail(notice);
	}

	private void Fail(string notice)
	{
		bool returnToMenu = _matched;
		Reset(notice);
		if (returnToMenu)
			GetTree().ChangeSceneToFile(GameSetup.MainMenu);
	}

	private void Reset(string notice)
	{
		if (_socket != null)
		{
			_socket.Close();
			_socket.Dispose();
		}
		_socket = null;
		_handshake = null;
		_joiningCode = null;
		_nextSequence = 1;
		_matched = false;
		_executing = false;
		_pending = null;
		_opponentLeft = false;
		_deadline = 0;
		_commits.Clear();
		_grid = null;
		Started = false;
		Code = null;
		InvitationServer = null;
		Notice = notice;
		Changed?.Invoke();
	}
}
