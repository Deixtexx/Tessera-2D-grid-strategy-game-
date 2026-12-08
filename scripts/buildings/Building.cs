using Godot;

public partial class Building : Node2D
{
    public BuildingData Data { get; internal set; }
    public UnitData.Faction Team { get; internal set; }
    public Rect2I Footprint { get; internal set; }
    internal Vector2 FootprintPixels { get; set; }

    public override void _Ready()
    {
        if (Data.VisualScene == null) return;

        var visual = Data.VisualScene.Instantiate<Node2D>();
        visual.Scale = Vector2.One * Mathf.Min(FootprintPixels.X, FootprintPixels.Y) / 64f;
        AddChild(visual);
    }

    public override void _Draw()
    {
        var bounds = new Rect2(-FootprintPixels / 2f, FootprintPixels).Grow(-4f);
        var teamColor = FactionStyle.GetColor(Team);
        DrawRect(bounds, new Color("#191923a8"));
        DrawRect(bounds, new Color(teamColor, 0.75f), false, 2f);
    }
}
