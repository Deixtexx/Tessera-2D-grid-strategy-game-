using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class UnitManager : Node
{
	[Export] public PackedScene UnitScene { get; set; }
	[Export] public Grid Grid { get; set; }
	[Export] public TurnManager TurnManager { get; set; }

	private readonly Dictionary<Vector2I, Unit> _unitsOnGrid = new();

	public event Action RosterChanged;

	public override void _Ready() => TurnManager.TurnStarted += TickAbilityCooldowns;

	public override void _ExitTree()
	{
		if (IsInstanceValid(TurnManager))
			TurnManager.TurnStarted -= TickAbilityCooldowns;
	}

	private void TickAbilityCooldowns(UnitData.Faction startingTeam)
	{
		foreach (var unit in _unitsOnGrid.Values)
		{
			if (unit.Team == startingTeam)
				unit.TickAbilityCooldowns();
		}
	}

	public void UpdateTeamFrames(UnitData.Faction currentTeam)
	{
		foreach (var unit in _unitsOnGrid.Values)
			UpdateTeamFrame(unit, currentTeam);
	}

	public List<Unit> GetAllUnits() => new List<Unit>(_unitsOnGrid.Values);

	public bool IsTeamLimitReached(UnitData data, UnitData.Faction team) =>
		data.MaxPerTeam > 0 && _unitsOnGrid.Values.Count(unit =>
			unit.Team == team && unit.Data.UnitName == data.UnitName) >= data.MaxPerTeam;

	public Unit SpawnUnit(UnitData data, Vector2I cell, UnitData.Faction? team = null)
	{
		if (IsTeamLimitReached(data, team ?? data.Team)) return null;

		if (!Grid.IsInsideBoard(cell) || Grid.IsCellOccupied(cell))
		{
			GD.PrintErr($"Нельзя создать юнита на клетке {cell}.");
			return null;
		}

		var unit = UnitScene.Instantiate<Unit>();
		unit.Data = data;
		unit.SpawnTeam = team;
		unit.GridPosition = cell;
		AddChild(unit);
		unit.GlobalPosition = Grid.CellCenterGlobal(cell);

		_unitsOnGrid.Add(cell, unit);
		unit.UnitMoved += OnUnitMoved;
		unit.UnitDied += OnUnitDied;
		unit.GuardMitigatedDamage += OnGuardMitigatedDamage;

		UpdateTeamFrame(unit, TurnManager.CurrentTeam);
		RosterChanged?.Invoke();
		return unit;
	}

	private static void UpdateTeamFrame(Unit unit, UnitData.Faction currentTeam)
	{
		var color = FactionStyle.GetColor(unit.Team);
		color.A = unit.Team == currentTeam ? 0.9f : 0.5f;
		unit.SetTeamFrameVisible(true, color);
	}

	private void OnGuardMitigatedDamage(int damageBefore, int damageAfter) =>
		Grid.MessageUI?.ShowMessage($"Щит: {damageBefore} → {damageAfter} урона", Colors.LightSkyBlue);

	public Unit GetUnitAt(Vector2I cell) => _unitsOnGrid.GetValueOrDefault(cell);

	private void OnUnitMoved(Unit unit, Vector2I oldCell, Vector2I newCell)
	{
		_unitsOnGrid.Remove(oldCell);
		_unitsOnGrid[newCell] = unit;
	}

	private void OnUnitDied(Unit unit)
	{
		if (_unitsOnGrid.Remove(unit.GridPosition))
			RosterChanged?.Invoke();
		GD.Print($"Юнит на {unit.GridPosition} умер...");
	}
}
