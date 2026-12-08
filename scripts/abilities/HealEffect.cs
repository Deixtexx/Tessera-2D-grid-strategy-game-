using Godot;

[GlobalClass]
public partial class HealEffect : AbilityEffect
{
    [Export] public int HealAmount { get; set; } = 10;

    public override int Apply(ICombatTarget target, Unit caster, Grid grid, Vector2I targetCell)
    {
        if (target is Unit unit)
            unit.Heal(HealAmount);
        return 0;
    }
}
