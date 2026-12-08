using Godot;
using System.Collections.Generic;
using System.Linq;

public class BuildingManager
{
    private readonly Grid _grid;
    private readonly Dictionary<Vector2I, Building> _buildingsByCell = new();

    public BuildingManager(Grid grid)
    {
        _grid = grid;
    }

    public Building GetBuildingAt(Vector2I cell) => _buildingsByCell.GetValueOrDefault(cell);

    internal bool TryPlace(BuildingData data, UnitData.Faction team, Vector2I origin)
    {
        var footprint = new Rect2I(origin, data.GetFootprintSize());
        if (!_grid.BoardBounds.Encloses(footprint)) return false;
        var cells = Grid.GetCellsInArea(footprint).ToArray();
        if (cells.Any(_grid.IsCellOccupied)) return false;

        var bounds = _grid.GetCellBounds(footprint);
        var building = new Building
        {
            Name = "Building",
            Data = data,
            Team = team,
            Footprint = footprint,
            FootprintPixels = bounds.Size,
            Position = bounds.GetCenter()
        };
        _grid.AddChild(building);

        foreach (var cell in cells)
            _buildingsByCell.Add(cell, building);

        building.TreeExited += () =>
        {
            foreach (var cell in cells)
                _buildingsByCell.Remove(cell);
        };

        return true;
    }
}
