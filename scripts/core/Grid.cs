using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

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

	public BuildingManager Buildings { get; private set; }

	private Dictionary<Vector2I, int> _reachableCosts;
	private Vector2I? _previewCell;

	private bool _busy;
	private bool _battleEnded;
	private bool _mainBuildingsPlaced;

	private Unit ControllableUnit => CanControl(_selection.SelectedUnit) ? _selection.SelectedUnit : null;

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

	internal bool HasClearTargetLine(Unit caster, Vector2I targetCell)
	{
		var target = GetCombatTargetAt(targetCell);
		return TraceClearLine(caster.GridPosition, targetCell, IsBlocked);

		bool IsBlocked(Vector2I position)
		{
			var occupant = GetCombatTargetAt(position);
			return occupant != null && occupant != target
				&& (occupant is Building || occupant.Team != caster.Team);
		}
	}

	internal bool CanCrossWalls(Unit unit, Vector2I targetCell) =>
		unit.Data.Movement == UnitData.MovementType.Flying
		|| TraceClearLine(unit.GridPosition, targetCell, IsFlyoverBarrier);

	private static bool TraceClearLine(Vector2I cell, Vector2I targetCell, Func<Vector2I, bool> isBlocked)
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

		if (MainBuilding != null)
		{
			_mainBuildingsPlaced = Buildings.PlaceMainBuildings(MainBuilding);
			if (!_mainBuildingsPlaced)
				GD.PushError("Не удалось разместить главные здания по углам поля.");
			Buildings.MainBuildingDestroyed += OnMainBuildingDestroyed;
		}
	}

	public override void _UnhandledInput(InputEvent @event)
	{
		if (_busy || _battleEnded) return;

		if (@event.IsActionPressed("end_turn"))
		{
			if (_turn.TryEndTurn())
			{
				_deployment.Cancel();
				_selection.Deselect();
				CheckBattleOutcome();
			}
			else
				MessageUI.ShowMessage($"У вас ещё есть AP ({TurnManager.CurrentAP}). Нажмите Space ещё раз.", Colors.Yellow);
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
		if (!IsInsideBoard(cell)) return;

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
		if (_deployment == null || _battleEnded) return false;
		if (_busy)
		{
			MessageUI.ShowMessage("Дождитесь окончания действия", Colors.Yellow);
			return false;
		}

		_turn.CancelPending();
		_selection.Deselect();
		return true;
	}

	private void PlacePurchase(Vector2 mouseLocal)
	{
		var result = _deployment.TryPlace(mouseLocal);
		if (result == DeploymentController.Result.Success)
		{
			_deployment.Cancel();
			MessageUI.ShowMessage("Размещено", Colors.Gold);
			return;
		}

		var message = result switch
		{
			DeploymentController.Result.OutsideBoard => "Целиком разместите покупку на поле",
			DeploymentController.Result.OutsideZone => "Размещение только в своей зоне",
			DeploymentController.Result.Occupied => "Клетки должны быть свободны",
			DeploymentController.Result.TeamLimitReached => "Достигнут лимит найма для этого юнита",
			DeploymentController.Result.NotEnoughGold => "Недостаточно золота",
			_ => "Не удалось разместить покупку"
		};
		MessageUI.ShowMessage(message, Colors.OrangeRed);
	}

	private void HandleMoveClick(Vector2I cell, ICombatTarget target)
	{
		if (target != null)
		{
			if (_selection.SelectedTarget == target)
			{
				_selection.Deselect();
				return;
			}
			_selection.Select(target);
			return;
		}

		var unit = ControllableUnit;
		if (unit == null)
		{
			_selection.Deselect();
			return;
		}

		var result = _movement.TryMove(unit, cell, _reachableCosts);

		switch (result)
		{
			case MovementController.MoveResult.Success:
				_selection.Deselect();
				break;
			case MovementController.MoveResult.NotEnoughAP:
				MessageUI.ShowMessage("Недостаточно AP", Colors.Red);
				break;
			case MovementController.MoveResult.Unreachable:
				MessageUI.ShowMessage("Клетка недоступна", Colors.Red);
				break;
			case MovementController.MoveResult.CellOccupied:
				MessageUI.ShowMessage("Клетка занята", Colors.Red);
				break;
			case MovementController.MoveResult.Stunned:
				MessageUI.ShowMessage("Юнит оглушён", Colors.Yellow);
				break;
		}
	}

	private async void HandleAttackClick(Vector2I cell)
	{
		AttackController.AttackResult result;
		_busy = true;
		try { result = await _attack.TryAttack(ControllableUnit, GetCombatTargetAt(cell), cell); }
		catch (Exception exception) { GD.PushError($"Attack failed: {exception}"); return; }
		finally
		{
			_busy = false;
			if (IsInsideTree()) CheckBattleOutcome();
		}

		if (!IsInsideTree() || _battleEnded) return;

		if (result is AttackController.AttackResult.Success or AttackController.AttackResult.Interrupted)
		{
			_selection.Deselect();
			return;
		}

		string message = result switch
		{
			AttackController.AttackResult.NoAttacker => "Сначала выберите юнита",
			AttackController.AttackResult.Stunned => "Юнит оглушён",
			AttackController.AttackResult.NoTarget => "Нет цели",
			AttackController.AttackResult.AllyTarget => "Нельзя атаковать союзника",
			AttackController.AttackResult.OutOfRange => "Цель вне паттерна атаки",
			AttackController.AttackResult.LineBlocked => "Линия атаки перекрыта",
			AttackController.AttackResult.NotEnoughAP => "Недостаточно AP",
			_ => null
		};
		if (message != null)
			MessageUI.ShowMessage(message, Colors.Red);
	}

	private async void HandleAbilityClick(Vector2I cell)
	{
		var ability = _selection.SelectedAbility;
		AbilityController.AbilityResult result;
		_busy = true;
		try { result = await _ability.TryUseAbility(ControllableUnit, ability, cell); }
		catch (Exception exception) { GD.PushError($"Ability failed: {exception}"); return; }
		finally
		{
			_busy = false;
			if (IsInsideTree()) CheckBattleOutcome();
		}

		if (!IsInsideTree() || _battleEnded) return;

		if (result is AbilityController.AbilityResult.Success or AbilityController.AbilityResult.Interrupted)
		{
			_selection.Deselect();
			return;
		}

		string message = result switch
		{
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
			_ => null
		};
		if (message != null)
			MessageUI.ShowMessage(message, Colors.Red);
	}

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
		_deployment.Cancel();
		_selection.Deselect();

		UnitData.Faction? winner = blueAlive ? UnitData.Faction.Player
			: redAlive ? UnitData.Faction.Enemy : null;
		BattleResult?.ShowResult(winner);
	}

	private void OnSelectionChanged()
	{
		_highlight.ClearAll();
		_previewCell = null;
		_reachableCosts = null;

		var unit = _selection.SelectedUnit;
		bool canControl = CanControl(unit);
		UnitDetails?.Inspect(_selection.SelectedTarget, canControl);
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
