using Godot;
using System.Threading.Tasks;

public class AttackController
{
    public enum AttackResult
    {
        Success,
        NoAttacker,
        Stunned,
        NoTarget,
        AllyTarget,
        OutOfRange,
        NotEnoughAP,
        Interrupted
    }

    private readonly TurnManager _turnManager;

    public AttackController(TurnManager turnManager)
    {
        _turnManager = turnManager;
    }

    public async Task<AttackResult> TryAttack(Unit attacker, Unit target)
    {
        if (attacker == null) return AttackResult.NoAttacker;
        if (attacker.IsStunned()) return AttackResult.Stunned;
        if (target == null) return AttackResult.NoTarget;
        if (target.Team == attacker.Team) return AttackResult.AllyTarget;
        if (!attacker.Data.AttackPattern.Contains(target.GridPosition - attacker.GridPosition))
            return AttackResult.OutOfRange;
        if (!_turnManager.TrySpendAP(attacker.Data.AttackAPCost))
            return AttackResult.NotEnoughAP;

        attacker.FaceCell(target.GridPosition);
        bool hasImpactFrame = attacker.Data.AttackImpactFrame >= 0;
        if (!await attacker.PlayAttackAnimationAsync(hasImpactFrame ? ApplyHit : null))
            return AttackResult.Interrupted;

        if (!hasImpactFrame) ApplyHit();
        return AttackResult.Success;

        void ApplyHit()
        {
            int damageDealt = target.TakeDamage(attacker.Data.AttackDamage);
            attacker.NotifyDamageDealt(target, damageDealt);
        }
    }
}
