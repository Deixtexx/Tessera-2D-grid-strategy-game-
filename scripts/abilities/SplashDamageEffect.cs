using Godot;
using System.Collections.Generic;

[GlobalClass]
public partial class SplashDamageEffect : AbilityEffect
{
    [Export] public int Damage { get; set; } = 5;

    // Форма сплеша относительно цели (крест по умолчанию)
    [Export]
    public Godot.Collections.Array<Vector2I> SplashOffsets { get; set; } = new()
    {
        Vector2I.Zero, Vector2I.Right, Vector2I.Left, Vector2I.Up, Vector2I.Down
    };

    public override IEnumerable<Vector2I> GetEffectOffsets() => SplashOffsets;

    public override int Apply(ICombatTarget target, Unit caster, Grid grid, Vector2I targetCell)
    {
        int total = 0;
        var hit = new HashSet<ICombatTarget>();
        foreach (var offset in SplashOffsets)
        {
            var targetAtCell = grid.GetCombatTargetAt(targetCell + offset);
            if (targetAtCell == null || targetAtCell.Team == caster.Team
                || !targetAtCell.CanReceiveDamage(DamageSource.Ability) || !hit.Add(targetAtCell))
                continue;

            total += targetAtCell.TakeDamage(caster.ModifyOutgoingDamage(Damage, targetAtCell), DamageSource.Ability);
        }
        return total;
    }
}
