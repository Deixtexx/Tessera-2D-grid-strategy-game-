using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Tessera.Online;

public partial class Grid : TileMapLayer
{
	[Export] public int MapWidth { get; set; } = 8;
	[Export] public int MapHeight { get; set; } = 8;

	[Export] public UnitManager UnitManager { get; set; }
	[Export] public TurnManager TurnManager { get; set; }
	[Export] public MessageUI MessageUI { get; set; }
	[Export] public BattleResultUI BattleResult { get; set; }
	[Export] public UnitDetailsUI UnitDetails { get; set; }
	[Export] public BuildingData MainBuilding { get; set; }
	[Export] public bool BotEnabled { get; set; }
	[Export] public bool OnlineEnabled { get; set; }
	[Export] public DeploymentUI Shop { get; set; }
	[Export] public Button EndTurnButton { get; set; }
	[Export] public Button MenuButton { get; set; }

	[Export] public TileMapLayer HighlightLayer { get; set; }
	[Export] public int HighlightSourceId { get; set; } = 1;
	[Export] public Vector2I HighlightAtlasCoords { get; set; } = new Vector2I(0, 0);

	[Export] public TileMapLayer AttackHighlightLayer { get; set; }
	[Export] public int AttackHighlightSourceId { get; set; } = 0;
	[Export] public Vector2I AttackHighlightAtlasCoords { get; set; } = new Vector2I(0, 0);

	[Export] public TileMapLayer PreviewHighlightLayer { get; set; }
	[Export] public int PreviewSourceId { get; set; } = 0;
	[Export] public Vector2I PreviewAtlasCoords { get; set; } = new Vector2I(0, 0);

	[Export] public TileMapLayer AbilityRangeLayer { get; set; }
	[Export] public int AbilityRangeSourceId { get; set; } = 0;
	[Export] public Vector2I AbilityRangeAtlasCoords { get; set; } = new Vector2I(0, 0);

	private SelectionController _selection;
	private MovementController _movement;
	private AttackController _attack;
	private AbilityController _ability;
	private TurnController _turn;
	private HighlightController _highlight;
	private DeploymentController _deployment;
	private PotionController _potions;
	private Building _potionThrowStation;
	private OnlineSession _online;

	public BuildingManager Buildings { get; private set; }

	private Dictionary<Vector2I, int> _reachableCosts;
	private Vector2I? _previewCell;

	private bool _busy;
	private bool _battleEnded;
	private bool _mainBuildingsPlaced;

	public bool IsBotTurn => BotEnabled && TurnManager.CurrentTeam == UnitData.Faction.Enemy;
	public bool CanTakeLocalTurn => !_battleEnded && !IsBotTurn
		&& (!OnlineEnabled || _online?.Started == true && _online.LocalTeam == TurnManager.CurrentTeam);
	public bool CanIssueOrders => CanTakeLocalTurn && !_busy && _online?.IsBusy != true;
	internal bool BattleEnded => _battleEnded;
	internal bool IsMatchAuthority { get; set; }

	private Unit ControllableUnit => CanTakeLocalTurn && CanControl(_selection.SelectedUnit)
		? _selection.SelectedUnit : null;

	private bool CanControl(Unit unit) =>
		IsInstanceValid(unit) && unit.CurrentHealth > 0 && unit.Team == TurnManager.CurrentTeam && !unit.IsStunned();

	public Rect2I BoardBounds => new(0, 0, MapWidth, MapHeight);

	public bool IsInsideBoard(Vector2I cell) => BoardBounds.HasPoint(cell);

	private Vector2I CellUnderMouse() => LocalToMap(ToLocal(GetGlobalMousePosition()));
	public Vector2 CellCenterGlobal(Vector2I cell) => ToGlobal(MapToLocal(cell));

	public ICombatTarget GetCombatTargetAt(Vector2I cell) =>
		(ICombatTarget)UnitManager.GetUnitAt(cell) ?? Buildings?.GetBuildingAt(cell);

	public bool IsCellOccupied(Vector2I cell) => GetCombatTargetAt(cell) != null;

	internal bool IsFlyoverBarrier(Vector2I cell) => Buildings?.GetBuildingAt(cell)?.Data.CanFlyOver == true;

	internal bool HasClearTargetLine(Unit caster, Vector2I targetCell) =>
		HasClearTargetLine(caster, caster.GridPosition, targetCell);

	internal bool HasClearTargetLine(Unit caster, Vector2I origin, Vector2I targetCell) =>
		HasClearTargetLine(caster, origin, targetCell, GetCombatTargetAt);

	internal bool HasClearTargetLine(Unit caster, Vector2I origin, Vector2I targetCell,
		Func<Vector2I, ICombatTarget> occupantAt)
	{
		var target = occupantAt(targetCell);
		return TraceClearLine(origin, targetCell, IsBlocked);

		bool IsBlocked(Vector2I position)
		{
			var occupant = occupantAt(position);
			return occupant != null && occupant != target
				&& (occupant is Building || occupant.Team != caster.Team);
		}
	}

	internal bool CanCrossWalls(Unit unit, Vector2I targetCell) =>
		unit.Data.Movement == UnitData.MovementType.Flying
		|| TraceClearLine(unit.GridPosition, targetCell, IsFlyoverBarrier);

	internal static bool TraceClearLine(Vector2I cell, Vector2I targetCell, Func<Vector2I, bool> isBlocked)
	{
		var delta = targetCell - cell;
		var distance = delta.Abs();
		var horizontal = new Vector2I(Math.Sign(delta.X), 0);
		var vertical = new Vector2I(0, Math.Sign(delta.Y));
		var crossed = Vector2I.Zero;

		while (cell != targetCell)
		{
			// Compare the distances to the next grid edges from the ray's origin.
			long nextX = (2L * crossed.X + 1) * distance.Y;
			long nextY = (2L * crossed.Y + 1) * distance.X;
			if (nextX == nextY)
			{
				// A corner is open when at least one of its neighboring cells is open.
				if (isBlocked(cell + horizontal) && isBlocked(cell + vertical)) return false;
				cell += horizontal + vertical;
				crossed += Vector2I.One;
			}
			else if (nextX < nextY)
			{
				cell += horizontal;
				crossed.X++;
			}
			else
			{
				cell += vertical;
				crossed.Y++;
			}

			if (cell != targetCell && isBlocked(cell)) return false;
		}

		return true;
	}

	public bool IsInDeploymentZone(Vector2I cell, UnitData.Faction team)
	{
		if (!IsInsideBoard(cell)) return false;

		const int maxLegLength = 8;
		var board = BoardBounds;
		// Cap the triangles on smaller boards so a neutral diagonal remains between them.
		int neutralLimit = (board.Size.X + board.Size.Y - 2) / 2;
		int legLength = Math.Min(maxLegLength, Math.Min(neutralLimit, Math.Min(board.Size.X, board.Size.Y)));
		var distance = team == UnitData.Faction.Player
			? cell - board.Position
			: board.End - Vector2I.One - cell;
		return distance.X + distance.Y < legLength;
	}

	internal Rect2 GetCellBounds(Rect2I cells)
	{
		var tileSize = (Vector2)TileSet.TileSize;
		return new Rect2(MapToLocal(cells.Position) - tileSize / 2f, (Vector2)cells.Size * tileSize);
	}

	internal static IEnumerable<Vector2I> GetCellsInArea(Rect2I area)
	{
		var end = area.End;
		for (int y = area.Position.Y; y < end.Y; y++)
		{
			for (int x = area.Position.X; x < end.X; x++)
				yield return new Vector2I(x, y);
		}
	}

	public IEnumerable<Vector2I> GetCellsInPattern(Vector2I origin, IEnumerable<Vector2I> offsets)
	{
		foreach (var offset in offsets)
		{
			var cell = origin + offset;
			if (IsInsideBoard(cell))
				yield return cell;
		}
	}

	public override void _Ready()
	{
		if (UnitManager is null || TurnManager is null || MessageUI is null)
		{
			GD.PushError("Grid: назначь UnitManager / TurnManager / MessageUI в Inspector.");
			SetProcessUnhandledInput(false);
			SetProcess(false);
			return;
		}

		_highlight = new HighlightController(
			HighlightLayer, HighlightSourceId, HighlightAtlasCoords,
			AttackHighlightLayer, AttackHighlightSourceId, AttackHighlightAtlasCoords,
			PreviewHighlightLayer, PreviewSourceId, PreviewAtlasCoords,
			AbilityRangeLayer, AbilityRangeSourceId, AbilityRangeAtlasCoords);

		_selection = new SelectionController();
		_selection.SelectionChanged += OnSelectionChanged;

		_movement = new MovementController(TurnManager, this);
		_attack = new AttackController(this, TurnManager);
		_ability = new AbilityController(this, TurnManager);
		_turn = new TurnController(UnitManager, TurnManager);
		Buildings = new BuildingManager(this);
		_deployment = new DeploymentController(this);
		_potions = new PotionController(this);
		TurnManager.TurnStarted += _potions.OnTurnStarted;
		if (UnitDetails != null)
		{
			UnitDetails.BrewRequested += RequestPotionBrew;
			UnitDetails.PotionThrowRequested += BeginPotionThrow;
		}
		if (OnlineEnabled && !IsMatchAuthority)
			_online = GetNode<OnlineSession>("/root/OnlineSession");
		if (EndTurnButton != null) EndTurnButton.Pressed += RequestEndTurn;
		if (MenuButton != null) MenuButton.Pressed += ReturnToMenu;
		TurnManager.TurnChanged += RefreshTurnButton;
		TurnManager.PaidPurchaseCompleted += PlayPurchaseSound;
		RefreshTurnButton();

		if (MainBuilding != null)
		{
			_mainBuildingsPlaced = Buildings.PlaceMainBuildings(MainBuilding);
			if (!_mainBuildingsPlaced)
				GD.PushError("Не удалось разместить главные здания по углам поля.");
			Buildings.MainBuildingDestroyed += OnMainBuildingDestroyed;
		}

		if (IsMatchAuthority)
		{
			SetProcess(false);
			SetProcessUnhandledInput(false);
		}
		else
		{
			GameAudio.PlayMusic(GameAudio.Music.Battle);
			if (OnlineEnabled) Callable.From(AttachOnline).CallDeferred();
		}
	}

	private void AttachOnline()
	{
		if (!IsInsideTree()) return;
		BattleResult?.UseReturnToMenu(ReturnToMenu);
		_online.Attach(this);
	}

	internal void OnlineStarted(UnitData.Faction team)
	{
		RefreshOnlineControls();
		MessageUI.ShowMessage($"Ваша сторона · {FactionStyle.GetName(team)}", FactionStyle.GetColor(team));
	}

	public override void _ExitTree()
	{
		if (IsInstanceValid(TurnManager))
		{
			TurnManager.TurnChanged -= RefreshTurnButton;
			TurnManager.PaidPurchaseCompleted -= PlayPurchaseSound;
			if (_potions != null) TurnManager.TurnStarted -= _potions.OnTurnStarted;
		}
		if (IsInstanceValid(UnitDetails))
		{
			UnitDetails.BrewRequested -= RequestPotionBrew;
			UnitDetails.PotionThrowRequested -= BeginPotionThrow;
		}
		_online?.Detach(this);
	}

	private void PlayPurchaseSound(UnitData.Faction buyer)
	{
		if (!IsMatchAuthority && CanTakeLocalTurn && buyer == TurnManager.CurrentTeam)
			GameAudio.Play(GameAudio.Effect.Purchase);
	}

	private void RefreshTurnButton()
	{
		RefreshPotionControls();
		if (EndTurnButton == null) return;
		EndTurnButton.Disabled = !CanIssueOrders;
		EndTurnButton.Text = IsBotTurn ? "Ход бота…"
			: OnlineEnabled && _battleEnded ? "Матч завершён"
			: OnlineEnabled && _online?.Started != true ? "Подключение…"
			: OnlineEnabled && _online.LocalTeam != TurnManager.CurrentTeam ? "Ход соперника…"
			: "Завершить ход  [Space]";
	}

	private void RequestEndTurn()
	{
		if (!CanIssueOrders) return;
		if (!_turn.ConfirmEndTurn())
		{
			MessageUI.ShowMessage($"Осталось AP: {TurnManager.CurrentAP}. Подтвердите завершение хода.", Colors.Yellow);
			return;
		}

		SubmitAction(new MatchAction(ActionKind.EndTurn));
	}

	private void ReturnToMenu()
	{
		_online?.Disconnect();
		if (GetTree().ChangeSceneToFile(GameSetup.MainMenu) != Error.Ok)
			MessageUI.ShowMessage("Не удалось открыть главное меню.", Colors.Red);
	}

	public override void _UnhandledInput(InputEvent @event)
	{
		if (_busy || _battleEnded || IsBotTurn || _online?.IsBusy == true) return;

		if (@event.IsActionPressed("end_turn"))
		{
			RequestEndTurn();
			GetViewport().SetInputAsHandled();
			return;
		}

		if (@event is InputEventKey keyEvent && keyEvent.Pressed && !keyEvent.Echo)
		{
			if (keyEvent.PhysicalKeycode == Key.Escape)
			{
				if (_deployment.IsActive)
					_deployment.Cancel();
				else
					_selection.Deselect();
				GetViewport().SetInputAsHandled();
				return;
			}

			int index = keyEvent.PhysicalKeycode switch
			{
				Key.Key1 => 0,
				Key.Key2 => 1,
				Key.Key3 => 2,
				_ => -1
			};
			if (index >= 0)
			{
				_deployment.Cancel();
				SelectAbilityByIndex(index);
				GetViewport().SetInputAsHandled();
				return;
			}
		}

		if (@event is not InputEventMouseButton mouseEvent || !mouseEvent.Pressed) return;

		_turn.CancelPending();

		if (mouseEvent.ButtonIndex == MouseButton.Right)
		{
			if (_deployment.IsActive)
				_deployment.Cancel();
			else if (_potionThrowStation != null)
			{
				_potionThrowStation = null;
				ClearPreview();
			}
			else if (ControllableUnit != null)
				_selection.SetMode(_selection.Mode == InteractionMode.Move
					? InteractionMode.Attack : InteractionMode.Move);
			GetViewport().SetInputAsHandled();
			return;
		}

		if (mouseEvent.ButtonIndex != MouseButton.Left) return;

		var localEvent = (InputEventMouseButton)MakeInputLocal(mouseEvent);
		if (_deployment.IsActive)
		{
			PlacePurchase(localEvent.Position);
			GetViewport().SetInputAsHandled();
			return;
		}

		Vector2I cell = LocalToMap(localEvent.Position);
		if (CanIssueOrders && _potionThrowStation == null)
		{
			var worldPosition = ToGlobal(localEvent.Position);
			var station = Buildings.GetPlacedBuildings().FirstOrDefault(building =>
				building.Team == TurnManager.CurrentTeam && building.IsPotionBadgeAt(worldPosition));
			if (station != null)
			{
				BeginPotionThrow(station);
				GetViewport().SetInputAsHandled();
				return;
			}
		}
		if (!IsInsideBoard(cell)) return;
		if (_potionThrowStation != null && CanIssueOrders)
		{
			var origin = _potionThrowStation.Footprint.Position;
			SubmitAction(new MatchAction(ActionKind.ThrowPotion, cell.X, cell.Y, origin.X, origin.Y));
			GetViewport().SetInputAsHandled();
			return;
		}

		if (!CanTakeLocalTurn)
		{
			HandleMoveClick(cell, GetCombatTargetAt(cell));
			return;
		}

		switch (_selection.Mode)
		{
			case InteractionMode.Move: HandleMoveClick(cell, GetCombatTargetAt(cell)); break;
			case InteractionMode.Attack: HandleAttackClick(cell); break;
			case InteractionMode.Ability: HandleAbilityClick(cell); break;
		}
	}

	public override void _Process(double delta)
	{
		if (_deployment.IsActive)
		{
			_deployment.UpdatePreview(GetLocalMousePosition());
			return;
		}
		if (_potionThrowStation != null)
		{
			var target = CellUnderMouse();
			if (!CanIssueOrders || !IsInsideBoard(target) || !_potionThrowStation.PotionReady)
				ClearPreview();
			else if (_previewCell != target)
			{
				_previewCell = target;
				_highlight.ShowPreviewCells(_potions.GetArea(_potionThrowStation.CurrentPotion, target));
			}
			return;
		}

		var caster = ControllableUnit;
		var ability = _selection.SelectedAbility;
		if (_busy || _battleEnded || caster == null || ability == null)
		{
			ClearPreview();
			return;
		}

		var hoveredCell = CellUnderMouse();
		if (_previewCell == hoveredCell) return;
		if (!_ability.IsInTargetingPattern(hoveredCell, caster, ability)
			|| !_ability.HasClearTargetPath(caster, ability, hoveredCell))
		{
			ClearPreview();
			return;
		}

		_previewCell = hoveredCell;
		_highlight.ShowPreviewCells(_ability.GetPreviewCells(hoveredCell, ability));
	}

	private void ClearPreview()
	{
		if (_previewCell == null) return;
		_previewCell = null;
		_highlight.ClearPreview();
	}

	public void BeginRecruitment(UnitData unit)
	{
		if (!PrepareDeployment()) return;
		_deployment.Select(unit);
		MessageUI.ShowMessage($"Размещение: {unit.RecruitDisplayName}", Colors.Gold);
	}

	public void BeginConstruction(BuildingData building)
	{
		if (!PrepareDeployment()) return;
		_deployment.Select(building);
		MessageUI.ShowMessage($"Размещение: {building.BuildingName}", Colors.Gold);
	}

	private bool PrepareDeployment()
	{
		if (_deployment == null || !CanTakeLocalTurn) return false;
		if (!CanIssueOrders)
		{
			MessageUI.ShowMessage("Дождитесь окончания действия", Colors.Yellow);
			return false;
		}

		_turn.CancelPending();
		_selection.Deselect();
		return true;
	}

	private void PlacePurchase(Vector2 mouseLocal) => SubmitAction(_deployment.GetPlacementAction(mouseLocal));

	private bool CanUsePotionStation(Building station) => CanIssueOrders
		&& IsInstanceValid(station) && station.CurrentHealth > 0 && station.Team == TurnManager.CurrentTeam;

	private void RefreshPotionControls()
	{
		if (_selection?.SelectedTarget is Building station)
			UnitDetails?.SetPotionAccess(CanUsePotionStation(station), TurnManager.GetGold(station.Team));
	}

	private void RequestPotionBrew(Building station, int slot)
	{
		if (!CanUsePotionStation(station)) return;
		var origin = station.Footprint.Position;
		_turn.CancelPending();
		SubmitAction(new MatchAction(ActionKind.BrewPotion, FromX: origin.X, FromY: origin.Y, Slot: slot));
	}

	private void BeginPotionThrow(Building station)
	{
		if (!CanUsePotionStation(station) || !station.PotionReady) return;
		_deployment.Cancel();
		_turn.CancelPending();
		_selection.Select(station);
		_potionThrowStation = station;
		MessageUI.ShowMessage($"{station.CurrentPotion.PotionName} · выберите клетку броска", Colors.Gold);
	}

	private void HandleMoveClick(Vector2I cell, ICombatTarget target)
	{
		if (target != null)
		{
			if (_selection.SelectedTarget == target)
				_selection.Deselect();
			else
				_selection.Select(target);
			return;
		}

		var unit = ControllableUnit;
		if (unit == null)
		{
			_selection.Deselect();
			return;
		}

		SubmitUnitAction(ActionKind.Move, unit, cell);
	}

	private void HandleAttackClick(Vector2I cell) => SubmitUnitAction(ActionKind.Attack, ControllableUnit, cell);

	private void HandleAbilityClick(Vector2I cell)
	{
		var unit = ControllableUnit;
		if (unit == null || _selection.SelectedAbility == null) return;
		SubmitUnitAction(ActionKind.Ability, unit, cell, unit.Data.Abilities.IndexOf(_selection.SelectedAbility));
	}

	private void SubmitUnitAction(ActionKind kind, Unit unit, Vector2I cell, int slot = 0)
	{
		if (unit == null)
		{
			ReportAction("Сначала выберите юнита");
			return;
		}

		var origin = unit.GridPosition;
		SubmitAction(new MatchAction(kind, cell.X, cell.Y, origin.X, origin.Y, slot));
	}

	internal async void SubmitAction(MatchAction action)
	{
		if (!CanIssueOrders) return;
		if (OnlineEnabled)
		{
			_online.Submit(action);
			return;
		}

		try
		{
			var error = await ExecuteAction(action, TurnManager.CurrentTeam);
			if (!IsInstanceValid(this) || !IsInsideTree()) return;
			ReportAction(error, action);
			if (error == null && IsBotTurn && !_battleEnded) RunBotTurn();
		}
		catch (Exception exception)
		{
			GD.PushError(exception.ToString());
		}
	}

	internal async Task<string> ExecuteAction(MatchAction action, UnitData.Faction team)
	{
		if (_busy || _battleEnded || TurnManager.CurrentTeam != team) return "Сейчас ход другого игрока.";
		_busy = true;
		RefreshTurnButton();

		try
		{
			if (action.Kind == ActionKind.EndTurn)
			{
				_deployment.Cancel();
				_selection.Deselect();
				_turn.EndTurn();
				return null;
			}

			var cell = new Vector2I(action.X, action.Y);
			if (!IsInsideBoard(cell)) return "Целиком разместите покупку на поле";
			if (action.Kind is ActionKind.Recruit or ActionKind.Construct)
				return ExecutePurchase(action, cell);
			if (action.Kind is ActionKind.BrewPotion or ActionKind.ThrowPotion)
				return await _potions.Execute(action, team, cell);

			var unit = UnitManager.GetUnitAt(new Vector2I(action.FromX, action.FromY));
			if (!IsInstanceValid(unit) || unit.Team != team || unit.CurrentHealth <= 0)
				return "Выберите своего юнита.";
			if (unit.IsStunned()) return "Юнит оглушён";

			return action.Kind switch
			{
				ActionKind.Move => ExecuteMove(unit, cell),
				ActionKind.Attack => AttackMessage(await _attack.TryAttack(unit, GetCombatTargetAt(cell), cell)),
				ActionKind.Ability => await ExecuteAbility(unit, cell, action.Slot),
				_ => "Неизвестное действие."
			};
		}
		finally
		{
			_busy = false;
			if (IsInstanceValid(this) && IsInsideTree())
			{
				CheckBattleOutcome();
				RefreshTurnButton();
				Shop?.RefreshOffers();
			}
		}
	}

	internal void RefreshOnlineControls()
	{
		RefreshTurnButton();
		Shop?.RefreshOffers();
	}

	internal void ReportAction(string error, MatchAction action = null)
	{
		if (_battleEnded) return;
		if (error != null)
		{
			MessageUI.ShowMessage(error, Colors.OrangeRed);
			return;
		}

		if (action?.Kind is ActionKind.Recruit or ActionKind.Construct)
		{
			_deployment.Cancel();
			MessageUI.ShowMessage("Размещено", Colors.Gold);
		}
		else if (action?.Kind == ActionKind.BrewPotion)
			MessageUI.ShowMessage("Варка началась", Colors.Gold);
		else
			_selection.Deselect();
	}

	private string ExecutePurchase(MatchAction action, Vector2I cell)
	{
		var result = action.Kind switch
		{
			ActionKind.Recruit when (uint)action.Slot < (uint)Shop.Recruits.Count
				=> _deployment.TryRecruit(Shop.Recruits[action.Slot], cell),
			ActionKind.Construct when (uint)action.Slot < (uint)Shop.Buildings.Count
				=> _deployment.TryConstruct(Shop.Buildings[action.Slot], cell),
			_ => DeploymentController.Result.Failed
		};

		return result switch
		{
			DeploymentController.Result.Success => null,
			DeploymentController.Result.OutsideBoard => "Целиком разместите покупку на поле",
			DeploymentController.Result.OutsideZone => "Размещение только в своей зоне",
			DeploymentController.Result.Occupied => "Клетки должны быть свободны",
			DeploymentController.Result.TeamLimitReached => "Достигнут лимит найма для этого юнита",
			DeploymentController.Result.NotEnoughGold => "Недостаточно золота",
			_ => "Не удалось разместить покупку"
		};
	}

	private string ExecuteMove(Unit unit, Vector2I cell)
	{
		return _movement.TryMove(unit, cell, _movement.GetReachableCosts(unit)) switch
		{
			MovementController.MoveResult.Success => null,
			MovementController.MoveResult.NotEnoughAP => "Недостаточно AP",
			MovementController.MoveResult.Unreachable => "Клетка недоступна",
			MovementController.MoveResult.CellOccupied => "Клетка занята",
			MovementController.MoveResult.Stunned => "Юнит оглушён",
			_ => "Не удалось переместить юнита"
		};
	}

	private static string AttackMessage(AttackController.AttackResult result) => result switch
	{
		AttackController.AttackResult.Success or AttackController.AttackResult.Interrupted => null,
		AttackController.AttackResult.NoAttacker => "Сначала выберите юнита",
		AttackController.AttackResult.Stunned => "Юнит оглушён",
		AttackController.AttackResult.NoTarget => "Нет цели",
		AttackController.AttackResult.AllyTarget => "Нельзя атаковать союзника",
		AttackController.AttackResult.OutOfRange => "Цель вне паттерна атаки",
		AttackController.AttackResult.LineBlocked => "Линия атаки перекрыта",
		AttackController.AttackResult.NotEnoughAP => "Недостаточно AP",
		_ => "Не удалось атаковать"
	};

	private async Task<string> ExecuteAbility(Unit unit, Vector2I cell, int slot)
	{
		if ((uint)slot >= (uint)unit.Data.Abilities.Count) return "У этого юнита нет такой способности";
		var ability = unit.Data.Abilities[slot];

		return (await _ability.TryUseAbility(unit, ability, cell)) switch
		{
			AbilityController.AbilityResult.Success or AbilityController.AbilityResult.Interrupted => null,
			AbilityController.AbilityResult.NoAbility => "Способность не выбрана",
			AbilityController.AbilityResult.OnCooldown => "Способность ещё перезаряжается",
			AbilityController.AbilityResult.Stunned => "Юнит оглушён",
			AbilityController.AbilityResult.NotEnoughAP => "Недостаточно AP",
			AbilityController.AbilityResult.NotEnoughGold => "Недостаточно золота",
			AbilityController.AbilityResult.BuildingLimitReached => "Достигнут лимит стен",
			AbilityController.AbilityResult.CellOccupied => "Клетка занята",
			AbilityController.AbilityResult.OutOfRange => "Цель вне зоны способности",
			AbilityController.AbilityResult.LineBlocked => "Линия до цели перекрыта",
			AbilityController.AbilityResult.PathBlocked => "Стена перекрывает путь",
			AbilityController.AbilityResult.TargetImmune => "Сферу можно повредить только обычной атакой",
			AbilityController.AbilityResult.InvalidTarget => ability.Target switch
			{
				AbilityTargetType.Enemy => "Нужна вражеская цель",
				AbilityTargetType.Ally => "Нужна союзная цель",
				AbilityTargetType.EmptyCell => "Нужна пустая клетка",
				_ => "Недопустимая цель"
			},
			_ => "Не удалось применить способность"
		};
	}

	private async void RunBotTurn()
	{
		_busy = true;
		try
		{
			var bot = new BotPlayer(this, _movement, _attack, _ability, _deployment, Shop.Recruits, GameSetup.Difficulty);
			await bot.PlayTurn();
		}
		catch (Exception exception)
		{
			GD.PushError($"Ошибка хода бота: {exception}");
		}
		finally
		{
			_busy = false;
			if (IsInstanceValid(this) && IsInsideTree())
			{
				CheckBattleOutcome();
				if (!_battleEnded) _turn.EndTurn();
				CheckBattleOutcome();
				RefreshTurnButton();
				Shop?.RefreshOffers();
			}
		}
	}

	internal bool BotCanAct => IsInsideTree() && IsBotTurn && !_battleEnded
		&& Buildings.GetMainBuilding(UnitData.Faction.Player) != null;

	private void OnMainBuildingDestroyed()
	{
		if (!_busy) CheckBattleOutcome();
	}

	private void CheckBattleOutcome()
	{
		if (_battleEnded || !_mainBuildingsPlaced) return;

		bool blueAlive = Buildings.GetMainBuilding(UnitData.Faction.Player) != null;
		bool redAlive = Buildings.GetMainBuilding(UnitData.Faction.Enemy) != null;
		if (blueAlive && redAlive) return;

		_battleEnded = true;
		RefreshTurnButton();
		_deployment.Cancel();
		_selection.Deselect();

		UnitData.Faction? winner = blueAlive ? UnitData.Faction.Player
			: redAlive ? UnitData.Faction.Enemy : null;
		BattleResult?.ShowResult(winner);
		if (!IsMatchAuthority)
		{
			GameAudio.PlayMusic(GameAudio.Music.None);
			var localSide = _online?.LocalTeam ?? (BotEnabled ? UnitData.Faction.Player : winner);
			if (winner.HasValue)
				GameAudio.Play(winner == localSide ? GameAudio.Effect.Victory : GameAudio.Effect.Defeat);
		}
	}

	private void OnSelectionChanged()
	{
		_potionThrowStation = null;
		_highlight.ClearAll();
		_previewCell = null;
		_reachableCosts = null;

		var unit = _selection.SelectedUnit;
		bool canControl = CanTakeLocalTurn && CanControl(unit);
		UnitDetails?.Inspect(_selection.SelectedTarget, canControl);
		RefreshPotionControls();
		if (!canControl) return;

		switch (_selection.Mode)
		{
			case InteractionMode.Move:
				_reachableCosts = _movement.GetReachableCosts(unit);
				_highlight.ShowMoveCells(_reachableCosts
					.Where(entry => entry.Value <= TurnManager.CurrentAP)
					.Select(entry => entry.Key));
				break;
			case InteractionMode.Attack:
				_highlight.ShowAttackCells(_attack.GetReachableCells(unit));
				break;
			case InteractionMode.Ability:
				var ability = _selection.SelectedAbility;
				_highlight.ShowAbilityRange(_ability.GetReachableCells(unit, ability));
				break;
		}
	}

	private void SelectAbilityByIndex(int index)
	{
		if (_selection.SelectedTarget == null)
		{
			MessageUI.ShowMessage("Сначала выберите юнита", Colors.Red);
			return;
		}

		var unit = ControllableUnit;
		if (unit == null) return;

		var abilities = unit.Data.Abilities;
		if (index < 0 || index >= abilities.Count)
		{
			MessageUI.ShowMessage("У этого юнита нет такой способности", Colors.Red);
			return;
		}

		var ability = abilities[index];
		int remaining = unit.GetRemainingCooldown(ability);
		if (remaining > 0)
		{
			MessageUI.ShowMessage($"{ability.AbilityName} · перезарядка {remaining} х.", Colors.Yellow);
			return;
		}

		_selection.SelectAbility(ability);
		MessageUI.ShowMessage($"Выбрана способность: {ability.AbilityName}", Colors.Yellow);
	}
}
