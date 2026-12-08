using Godot;
using System.Collections.Generic;

public partial class UnitManager : Node
{
	[Export] public PackedScene UnitScene { get; set; }
	[Export] public Grid Grid { get; set; }
	[Export] public TurnManager TurnManager { get; set; }

	private readonly Dictionary<Vector2I, Unit> _unitsOnGrid = new();

	private readonly HashSet<UnitData.Faction> _deployedFactions = new();

	public bool BothTeamsDeployed => _deployedFactions.Count == 2;

	public void UpdateTeamFrames(UnitData.Faction currentTeam)
	{
		foreach (var unit in _unitsOnGrid.Values)
			UpdateTeamFrame(unit, currentTeam);
	}

	public List<Unit> GetAllUnits() => new List<Unit>(_unitsOnGrid.Values);

	public Unit SpawnUnit(UnitData data, Vector2I cell, UnitData.Faction? team = null)
	{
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
		_deployedFactions.Add(unit.Team);
		unit.UnitMoved += OnUnitMoved;
		unit.UnitDied += OnUnitDied;
		unit.GuardMitigatedDamage += OnGuardMitigatedDamage;

		UpdateTeamFrame(unit, TurnManager.CurrentTeam);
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

	public bool IsCellOccupied(Vector2I cell) => _unitsOnGrid.ContainsKey(cell);
	public Unit GetUnitAt(Vector2I cell) => _unitsOnGrid.GetValueOrDefault(cell);

	private void OnUnitMoved(Unit unit, Vector2I oldCell, Vector2I newCell)
	{
		_unitsOnGrid.Remove(oldCell);
		_unitsOnGrid[newCell] = unit;
	}

	private void OnUnitDied(Unit unit)
	{
		_unitsOnGrid.Remove(unit.GridPosition);
		GD.Print($"Юнит на {unit.GridPosition} умер...");
	}
}
