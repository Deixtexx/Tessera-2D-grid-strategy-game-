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
	private readonly Queue<MatchAction> _commits = new();
	private WebSocketPeer _socket;
	private RoomMessage _handshake;
	private Grid _grid;
	private ulong _deadline;
	private bool _matched;
	private bool _executing;
	private bool _pending;
	private bool _opponentLeft;

	public event Action Changed;
	public string Relay { get; private set; }
	public string Code { get; private set; }
	public string Notice { get; private set; }
	public bool Connecting => _socket != null;
	public bool Started { get; private set; }
	public bool IsHost { get; private set; }
	public UnitData.Faction LocalTeam => IsHost ? UnitData.Faction.Player : UnitData.Faction.Enemy;
	internal bool IsBusy => _pending || _executing || _commits.Count > 0;
	public string Invitation => Relay == LocalRelay ? Code : $"{Code}@{Relay}";

	public static string DefaultRelay =>
		System.Environment.GetEnvironmentVariable("TESSERA_RELAY_URL")
		?? (ProjectSettings.HasSetting("tessera/online/relay_url")
			? (string)ProjectSettings.GetSetting("tessera/online/relay_url") : LocalRelay);

	public void CreateRoom(string relay) => Connect(relay, new RoomMessage(RoomEvent.Create));

	public void JoinRoom(string relay, string invitation)
	{
		var parts = invitation.Trim().Split('@', 2);
		string code = parts[0].Trim().ToUpperInvariant();
		if (!RoomProtocol.IsCode(code))
		{
			Fail("Проверьте код комнаты. Он состоит из шести символов.");
			return;
		}
		Connect(parts.Length == 2 ? parts[1] : relay, new RoomMessage(RoomEvent.Join, code));
	}

	private void Connect(string relay, RoomMessage handshake)
	{
		if (_socket != null) return;
		if (!Uri.TryCreate(relay.Trim(), UriKind.Absolute, out var address)
			|| address.Scheme is not ("ws" or "wss") || address.Host.Length == 0
			|| address.UserInfo.Length != 0 || address.Fragment.Length != 0)
		{
			Fail("Укажите адрес сервера, начинающийся с ws:// или wss://.");
			return;
		}

		var socket = new WebSocketPeer { MaxQueuedPackets = MaxQueuedActions };
		if (socket.ConnectToUrl(address.AbsoluteUri) != Error.Ok)
		{
			socket.Dispose();
			Fail("Не удалось подключиться к серверу комнат.");
			return;
		}
		Relay = address.AbsoluteUri;
		Notice = "Подключение к серверу…";
		IsHost = handshake.Type == RoomEvent.Create;
		_socket = socket;
		_handshake = handshake;
		_deadline = Time.GetTicksMsec() + ConnectionTimeoutMs;
		Changed?.Invoke();
	}

	public override void _Process(double delta)
	{
		var socket = _socket;
		if (socket == null) return;
		socket.Poll();
		if (socket.GetReadyState() == WebSocketPeer.State.Open)
		{
			if (_handshake != null)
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
					Receive(RoomProtocol.Decode(Encoding.UTF8.GetString(packet)));
				}
				catch (JsonException)
				{
					Fail("Сервер прислал недопустимое сообщение.");
				}
			}
		}

		if (_socket == socket && !_opponentLeft && (socket.GetReadyState() == WebSocketPeer.State.Closed
			|| _deadline != 0 && Time.GetTicksMsec() >= _deadline))
			EndConnection(_matched ? "Связь с сервером потеряна." : "Сервер комнат недоступен.");
	}

	private void Receive(RoomMessage message)
	{
		switch (message?.Type)
		{
			case RoomEvent.Created when IsHost && RoomProtocol.IsCode(message.Code):
				Code = message.Code;
				Notice = "Отправьте код другу. Матч начнётся автоматически.";
				_deadline = 0;
				Changed?.Invoke();
				break;
			case RoomEvent.Matched when !_matched:
				_matched = true;
				Code = message.Code;
				_deadline = Time.GetTicksMsec() + ConnectionTimeoutMs;
				if (GetTree().ChangeSceneToFile(GameSetup.OnlineArena) != Error.Ok)
					Fail("Не удалось загрузить арену.");
				break;
			case RoomEvent.Start when _grid != null && !Started:
				Started = true;
				Notice = null;
				_deadline = 0;
				_grid.OnlineStarted(LocalTeam);
				break;
			case RoomEvent.Request when Started && IsHost && message.Action != null && !_executing:
				ExecuteOnHost(message.Action, UnitData.Faction.Enemy);
				break;
			case RoomEvent.Applied when Started && !IsHost && message.Action != null && _commits.Count < MaxQueuedActions:
				_commits.Enqueue(message.Action);
				ApplyCommits();
				break;
			case RoomEvent.Rejected when Started && !IsHost && _pending:
				_pending = false;
				_grid.ReportAction(message.Detail ?? "Действие недоступно.");
				_grid.RefreshOnlineControls();
				break;
			case RoomEvent.Closed:
				EndConnection("Соперник покинул комнату.");
				break;
			case RoomEvent.Error:
				Fail(message.Detail switch
				{
					"missing" => "Комната с таким кодом не найдена.",
					"full" => "В этой комнате уже два игрока.",
					"capacity" => "Сервер занят. Попробуйте позже.",
					"version" => "Версии игры и сервера различаются.",
					_ => "Сервер отклонил сообщение комнаты."
				});
				break;
			default:
				Fail("Нарушена последовательность сообщений комнаты.");
				break;
		}
	}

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
		if (IsHost)
			ExecuteOnHost(action, LocalTeam);
		else
		{
			_pending = true;
			_grid.RefreshOnlineControls();
			Send(new RoomMessage(RoomEvent.Request, Action: action));
		}
	}

	private async void ExecuteOnHost(MatchAction action, UnitData.Faction team)
	{
		var socket = _socket;
		var grid = _grid;
		_executing = true;
		grid.RefreshOnlineControls();
		try
		{
			var error = await grid.ExecuteAction(action, team);
			if (_socket != socket) return;
			if (error == null)
			{
				Send(new RoomMessage(RoomEvent.Applied, Action: action));
				if (_socket == socket && team == LocalTeam) grid.ReportAction(null, action);
			}
			else if (team == LocalTeam)
				grid.ReportAction(error);
			else
				Send(new RoomMessage(RoomEvent.Rejected, Detail: error));
		}
		catch (Exception exception)
		{
			GD.PushError(exception.ToString());
			if (_socket == socket) Fail("Не удалось выполнить действие. Комната закрыта.");
		}
		finally
		{
			if (_socket == socket)
			{
				_executing = false;
				grid.RefreshOnlineControls();
			}
		}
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
			while (_commits.TryDequeue(out var action))
			{
				var team = grid.TurnManager.CurrentTeam;
				var error = await grid.ExecuteAction(action, team);
				if (_socket != socket) return;
				if (error != null)
				{
					Fail("Состояние арены разошлось. Проверьте, что у обоих одна сборка игры.");
					return;
				}
				if (team == LocalTeam)
				{
					_pending = false;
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
		if (!IsHost && _executing)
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
		_matched = false;
		_executing = false;
		_pending = false;
		_opponentLeft = false;
		_deadline = 0;
		_commits.Clear();
		_grid = null;
		Started = false;
		Code = null;
		Notice = notice;
		Changed?.Invoke();
	}
}
