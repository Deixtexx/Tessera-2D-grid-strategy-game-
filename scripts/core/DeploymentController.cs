using Godot;
using System.Linq;
using Tessera.Online;

public class DeploymentController
{
    public enum Result { Success, OutsideBoard, OutsideZone, Occupied, TeamLimitReached, NotEnoughGold, Failed }

    private readonly Grid _grid;
    private readonly DeploymentPreview _preview;
    private UnitData _unit;
    private BuildingData _building;

    public DeploymentController(Grid grid)
    {
        _grid = grid;
        _preview = new DeploymentPreview { Board = grid, ZIndex = 5, Visible = false };
        _grid.AddChild(_preview);
    }

    public bool IsActive => _unit != null || _building != null;

    public void Select(UnitData unit)
    {
        _unit = unit;
        _building = null;
    }

    public void Select(BuildingData building)
    {
        _unit = null;
        _building = building;
    }

    public void Cancel()
    {
        _unit = null;
        _building = null;
        _preview.Hide();
    }

    public void UpdatePreview(Vector2 mouseLocal)
    {
        var footprint = GetFootprint(mouseLocal);
        var team = _grid.TurnManager.CurrentTeam;
        _preview.ShowPlacement(footprint, team, Evaluate(footprint, team, _unit, _building) == Result.Success);
    }

    internal MatchAction GetPlacementAction(Vector2 mouseLocal)
    {
        var cell = GetFootprint(mouseLocal).Position;
        return _building != null
            ? new MatchAction(ActionKind.Construct, cell.X, cell.Y, Slot: _grid.Shop.Buildings.IndexOf(_building))
            : new MatchAction(ActionKind.Recruit, cell.X, cell.Y, Slot: _grid.Shop.Recruits.IndexOf(_unit));
    }

    public Result TryRecruit(UnitData unit, Vector2I cell) => TryPlace(new Rect2I(cell, Vector2I.One), unit, null);

    internal Result TryConstruct(BuildingData building, Vector2I cell) =>
        TryPlace(new Rect2I(cell, building.GetFootprintSize()), null, building);

    private Result TryPlace(Rect2I footprint, UnitData unit, BuildingData building)
    {
        var team = _grid.TurnManager.CurrentTeam;
        var result = Evaluate(footprint, team, unit, building);
        if (result != Result.Success) return result;

        bool placed = _grid.TurnManager.TryPurchase(building?.GoldCost ?? unit.GoldCost, () => building != null
            ? _grid.Buildings.TryPlace(building, team, footprint.Position)
            : DeployUnit(unit, footprint.Position, team));
        return placed ? Result.Success : Result.Failed;
    }

    private bool DeployUnit(UnitData data, Vector2I cell, UnitData.Faction team)
    {
        var unit = _grid.UnitManager.SpawnUnit(data, cell, team);
        if (unit == null) return false;

        unit.PlayDeploymentAnimation();
        return true;
    }

    private Rect2I GetFootprint(Vector2 mouseLocal)
    {
        var size = _building?.GetFootprintSize() ?? Vector2I.One;
        // An even dimension snaps to the nearest tile boundary instead of a tile center.
        var offset = (Vector2)(size - Vector2I.One) * (Vector2)_grid.TileSet.TileSize / 2f;
        return new Rect2I(_grid.LocalToMap(mouseLocal - offset), size);
    }

    private Result Evaluate(Rect2I footprint, UnitData.Faction team, UnitData unit, BuildingData building)
    {
        if (!_grid.BoardBounds.Encloses(footprint)) return Result.OutsideBoard;

        var cells = Grid.GetCellsInArea(footprint);
        if (cells.Any(cell => !_grid.IsInDeploymentZone(cell, team))) return Result.OutsideZone;
        if (cells.Any(_grid.IsCellOccupied)) return Result.Occupied;
        if (unit != null && _grid.UnitManager.IsTeamLimitReached(unit, team)) return Result.TeamLimitReached;

        return _grid.TurnManager.GetGold(team) >= (building?.GoldCost ?? unit.GoldCost) ? Result.Success : Result.NotEnoughGold;
    }
}
