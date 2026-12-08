using Godot;

[GlobalClass]
public partial class BuildingData : Resource
{
    [Export] public string BuildingName { get; set; } = "Строение";
    [Export(PropertyHint.Range, "0,500,1,or_greater")]
    public int GoldCost { get; set; } = 75;
    [Export] public Vector2I FootprintSize { get; set; } = Vector2I.One;
    [Export] public PackedScene VisualScene { get; set; }

    public Vector2I GetFootprintSize() =>
        new(Mathf.Clamp(FootprintSize.X, 1, 2), Mathf.Clamp(FootprintSize.Y, 1, 2));
}
