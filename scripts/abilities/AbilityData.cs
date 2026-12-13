using Godot;

public enum AbilityTargetType { Enemy, Ally, Self, AnyUnit, EmptyCell, AnyCell }

[GlobalClass]
public partial class AbilityData : Resource
{
    [Export] public string AbilityName { get; set; } = "Ability";
    [Export] public Texture2D Icon { get; set; }
    [Export] public int APCost { get; set; } = 2;
    [Export(PropertyHint.Range, "0,10,1,or_greater")]
    public int CooldownTurns { get; set; }
    [Export] public AbilityTargetType Target { get; set; } = AbilityTargetType.Enemy;

    [Export] public string CastAnimation { get; set; } = "";
    // Кадр, который запускает эффект, полёт снаряда или рывок.
    [Export(PropertyHint.Range, "0,30,1,or_greater")]
    public int ImpactFrame { get; set; }
    [Export] public ActionSounds Sounds { get; set; }

    // Где можно выбрать цель (ограничение дальности)
    [Export]
    public Godot.Collections.Array<Vector2I> TargetingPattern { get; set; } = new()
    {
        Vector2I.Right, Vector2I.Left, Vector2I.Up, Vector2I.Down
    };

    [Export] public Godot.Collections.Array<AbilityEffect> Effects { get; set; } = new();

    [ExportGroup("Ability VFX")]
    [Export] public SpriteFrames VfxFrames { get; set; }
    [Export(PropertyHint.Range, "0,5,0.01,or_greater,suffix:s")]
    public float FlightDuration { get; set; } = 0.35f;
    [Export(PropertyHint.Range, "0.1,5,0.05,or_greater")]
    public float FlightScale { get; set; } = 1f;
    [Export(PropertyHint.Range, "0.1,5,0.05,or_greater")]
    public float ImpactScale { get; set; } = 1f;
    [Export] public Vector2 ImpactOffset { get; set; } = Vector2.Zero;
    [Export] public Godot.Collections.Array<float> ImpactRotationsDegrees { get; set; } = new();
    [Export(PropertyHint.Range, "0,24,0.5,suffix:px")]
    public float ImpactShakeStrength { get; set; }
    [Export(PropertyHint.Range, "0,1,0.01,suffix:s")]
    public float ImpactShakeDuration { get; set; } = 0.25f;
}
