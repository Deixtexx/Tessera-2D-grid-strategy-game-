using Godot;

[GlobalClass]
public partial class DamageEffect : AbilityEffect
{
    [Export] public int Damage { get; set; } = 10;

    public override int Apply(ICombatTarget target, Unit caster, Grid grid, Vector2I targetCell)
    {
        if (target == null || !target.CanReceiveDamage(DamageSource.Ability)) return 0;
        return target.TakeDamage(caster.ModifyOutgoingDamage(Damage, target), DamageSource.Ability);
    }
}
