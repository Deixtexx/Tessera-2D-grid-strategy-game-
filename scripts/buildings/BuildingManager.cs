using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public class BuildingManager
{
    private readonly Grid _grid;
    private readonly Dictionary<Vector2I, Building> _buildingsByCell = new();
    private readonly Dictionary<UnitData.Faction, Building> _mainBuildings = new();

    public event Action MainBuildingDestroyed;

    public BuildingManager(Grid grid)
    {
        _grid = grid;
    }

    public Building GetBuildingAt(Vector2I cell) => _buildingsByCell.GetValueOrDefault(cell);
    public Building GetMainBuilding(UnitData.Faction team) => _mainBuildings.GetValueOrDefault(team);
    internal IEnumerable<Building> GetPlacedBuildings() => _buildingsByCell.Values.Distinct();

    internal bool IsTeamLimitReached(BuildingData data, UnitData.Faction team) =>
        data.MaxPerTeam > 0 && GetPlacedBuildings()
            .Count(building => building.Team == team && building.Data == data) >= data.MaxPerTeam;

    internal bool PlaceMainBuildings(BuildingData data)
    {
        var size = data.GetFootprintSize();
        if (_grid.MapWidth < size.X * 2 || _grid.MapHeight < size.Y) return false;

        var bottomRight = _grid.BoardBounds.End - size;
        return TryPlace(data, UnitData.Faction.Player, Vector2I.Zero, true)
            && TryPlace(data, UnitData.Faction.Enemy, bottomRight, true);
    }

    internal bool TryPlace(BuildingData data, UnitData.Faction team, Vector2I origin,
        bool isMainBuilding = false, bool playConstruction = false)
    {
        if (IsTeamLimitReached(data, team)) return false;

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
            IsMainBuilding = isMainBuilding,
            Footprint = footprint,
            FootprintPixels = bounds.Size,
            Position = bounds.GetCenter()
        };
        _grid.AddChild(building);

        foreach (var cell in cells)
            _buildingsByCell.Add(cell, building);
        if (isMainBuilding)
            _mainBuildings.Add(team, building);

        building.Destroyed += destroyed =>
        {
            ReleaseCells();
            if (isMainBuilding)
            {
                _mainBuildings.Remove(destroyed.Team);
                MainBuildingDestroyed?.Invoke();
            }
        };
        building.TreeExited += ReleaseCells;
        if (playConstruction) building.PlayConstruction();
        else if (!isMainBuilding) GameAudio.Play(GameAudio.Effect.BuildingPlace);
        return true;

        void ReleaseCells()
        {
            foreach (var cell in cells)
            {
                if (GetBuildingAt(cell) == building)
                    _buildingsByCell.Remove(cell);
            }
        }
    }
}
