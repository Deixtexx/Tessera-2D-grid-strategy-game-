using Godot;

[GlobalClass]
public partial class BuildingData : Resource
{
    [Export] public string BuildingName { get; set; } = "Строение";
    [Export(PropertyHint.Range, "0,500,1,or_greater")]
    public int GoldCost { get; set; } = 75;
    [Export(PropertyHint.Range, "0,50,1,or_greater")]
    public int MaxPerTeam { get; set; }
    [Export(PropertyHint.Range, "1,1000,1,or_greater")]
    public int MaxHealth { get; set; } = 100;
    [Export(PropertyHint.Range, "0,100,1")]
    public int DamageReductionPercent { get; set; }
    [Export] public bool CanFlyOver { get; set; }
    [Export(PropertyHint.MultilineText)]
    public string Description { get; set; } = "";
    [Export] public Texture2D Portrait { get; set; }
    [Export] public SpriteFrames HitFrames { get; set; }
    [Export] public Vector2 HitOffset { get; set; }
    [Export(PropertyHint.Range, "0.1,3,0.05,or_greater")]
    public float HitScale { get; set; } = 1f;
    [Export] public Vector2I FootprintSize { get; set; } = Vector2I.One;
    [Export] public PackedScene VisualScene { get; set; }
    [Export(PropertyHint.Range, "1,10,1,or_greater")] public int PotionBrewTurns { get; set; } = 1;
    [Export] public Godot.Collections.Array<PotionData> Potions { get; set; } = new();

    public Vector2I GetFootprintSize() =>
        new(Mathf.Clamp(FootprintSize.X, 1, 2), Mathf.Clamp(FootprintSize.Y, 1, 2));
}
