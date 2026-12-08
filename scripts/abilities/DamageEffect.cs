using Godot;

[GlobalClass]
public partial class DamageEffect : AbilityEffect
{
    [Export] public int Damage { get; set; } = 10;

    public override int Apply(Unit target, Unit caster, UnitManager unitManager, Vector2I targetCell)
    {
        return target == null ? 0 : target.TakeDamage(caster.ModifyOutgoingDamage(Damage, target));
    }
}
