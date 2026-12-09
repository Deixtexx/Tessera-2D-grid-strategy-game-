using Godot;
using System.Linq;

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

    private int GoldCost => _building?.GoldCost ?? _unit.GoldCost;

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
        _preview.ShowPlacement(footprint, team, Evaluate(footprint, team) == Result.Success);
    }

    public Result TryPlace(Vector2 mouseLocal)
    {
        var team = _grid.TurnManager.CurrentTeam;
        var footprint = GetFootprint(mouseLocal);
        var result = Evaluate(footprint, team);
        if (result != Result.Success) return result;

        bool placed = _grid.TurnManager.TryPurchase(GoldCost, () => _building != null
            ? _grid.Buildings.TryPlace(_building, team, footprint.Position)
            : DeployUnit(footprint.Position, team));
        return placed ? Result.Success : Result.Failed;
    }

    private bool DeployUnit(Vector2I cell, UnitData.Faction team)
    {
        var unit = _grid.UnitManager.SpawnUnit(_unit, cell, team);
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

    private Result Evaluate(Rect2I footprint, UnitData.Faction team)
    {
        if (!_grid.BoardBounds.Encloses(footprint)) return Result.OutsideBoard;

        var cells = Grid.GetCellsInArea(footprint);
        if (cells.Any(cell => !_grid.IsInDeploymentZone(cell, team))) return Result.OutsideZone;
        if (cells.Any(_grid.IsCellOccupied)) return Result.Occupied;
        if (_unit != null && _grid.UnitManager.IsTeamLimitReached(_unit, team)) return Result.TeamLimitReached;

        return _grid.TurnManager.GetGold(team) >= GoldCost ? Result.Success : Result.NotEnoughGold;
    }
}
