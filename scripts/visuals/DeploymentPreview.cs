using Godot;

public partial class DeploymentPreview : Node2D
{
    internal Grid Board { get; set; }
    private Rect2I _footprint;
    private UnitData.Faction _team;
    private bool _canPlace;

    internal void ShowPlacement(Rect2I footprint, UnitData.Faction team, bool canPlace)
    {
        if (Visible && footprint == _footprint && team == _team && canPlace == _canPlace) return;

        _footprint = footprint;
        _team = team;
        _canPlace = canPlace;
        Show();
        QueueRedraw();
    }

    public override void _Draw()
    {
        DrawZone(UnitData.Faction.Player);
        DrawZone(UnitData.Faction.Enemy);

        var visibleFootprint = Board.BoardBounds.Intersection(_footprint);
        if (!visibleFootprint.HasArea()) return;

        Color color = _canPlace ? new Color("#94f0b2") : new Color("#ff675d");
        var bounds = Board.GetCellBounds(visibleFootprint).Grow(-2f);
        DrawRect(bounds, new Color(color, 0.30f));
        DrawRect(bounds, color, false, 3f);
    }

    private void DrawZone(UnitData.Faction team)
    {
        var zone = Board.GetDeploymentZone(team);
        if (!zone.HasArea()) return;

        var color = FactionStyle.GetColor(team);
        var bounds = Board.GetCellBounds(zone).Grow(-1f);
        DrawRect(bounds, new Color(color, team == _team ? 0.13f : 0.06f));
        DrawRect(bounds, new Color(color, team == _team ? 0.64f : 0.30f), false, 2f);
    }
}
