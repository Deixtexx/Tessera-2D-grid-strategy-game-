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
        var color = FactionStyle.GetColor(team);
        var fill = new Color(color, team == _team ? 0.13f : 0.06f);
        var border = new Color(color, team == _team ? 0.64f : 0.30f);

        foreach (var cell in Grid.GetCellsInArea(Board.BoardBounds))
        {
            if (!Board.IsInDeploymentZone(cell, team)) continue;

            var bounds = Board.GetCellBounds(new Rect2I(cell, Vector2I.One));
            DrawRect(bounds, fill);
            var topLeft = bounds.Position;
            var bottomRight = bounds.End;
            var topRight = new Vector2(bottomRight.X, topLeft.Y);
            var bottomLeft = new Vector2(topLeft.X, bottomRight.Y);
            if (!Board.IsInDeploymentZone(cell + Vector2I.Up, team))
                DrawLine(topLeft, topRight, border, 2f);
            if (!Board.IsInDeploymentZone(cell + Vector2I.Right, team))
                DrawLine(topRight, bottomRight, border, 2f);
            if (!Board.IsInDeploymentZone(cell + Vector2I.Down, team))
                DrawLine(bottomRight, bottomLeft, border, 2f);
            if (!Board.IsInDeploymentZone(cell + Vector2I.Left, team))
                DrawLine(bottomLeft, topLeft, border, 2f);
        }
    }
}
