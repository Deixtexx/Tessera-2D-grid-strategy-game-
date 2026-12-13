using Godot;

[GlobalClass]
public partial class PotionData : Resource
{
    public enum PotionEffect { Healing, Poison, Freeze }

    [Export] public string PotionName { get; set; } = "Зелье";
    [Export(PropertyHint.MultilineText)] public string Description { get; set; } = "";
    [Export] public Texture2D Icon { get; set; }
    [Export] public Color GlowColor { get; set; } = Colors.White;
    [Export] public PotionEffect Effect { get; set; }
    [Export(PropertyHint.Range, "0,500,1,or_greater")] public int GoldCost { get; set; }
    [Export(PropertyHint.Range, "0,100,1,or_greater")] public int Power { get; set; }
    [Export(PropertyHint.Range, "1,10,1,or_greater")] public int Duration { get; set; } = 1;
    [Export] public Vector2I AreaSize { get; set; } = new(3, 3);

    internal Rect2I AreaAt(Vector2I center)
    {
        var size = new Vector2I(Mathf.Max(1, AreaSize.X), Mathf.Max(1, AreaSize.Y));
        return new Rect2I(center - size / 2, size);
    }

    internal void Apply(Unit unit, UnitData.Faction owner)
    {
        if (unit == null || unit.CurrentHealth <= 0 || (unit.Team == owner) != (Effect == PotionEffect.Healing)) return;

        switch (Effect)
        {
            case PotionEffect.Healing: unit.Heal(Power); break;
            case PotionEffect.Poison:
                unit.ApplyStatus(new StatusInstance(StatusEffect.StatusType.Poison, Duration, Power));
                break;
            case PotionEffect.Freeze:
                // Status timers tick at each side change, including the start of the target's turn.
                unit.ApplyFreeze(Duration * 2);
                break;
        }
    }
}
