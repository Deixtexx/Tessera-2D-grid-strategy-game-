using Godot;
using System.Collections.Generic;
using System.Linq;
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
        LineBlocked,
        NotEnoughAP,
        Interrupted
    }

    private readonly Grid _grid;
    private readonly TurnManager _turnManager;

    public AttackController(Grid grid, TurnManager turnManager)
    {
        _grid = grid;
        _turnManager = turnManager;
    }

    public IEnumerable<Vector2I> GetReachableCells(Unit attacker) =>
        _grid.GetCellsInPattern(attacker.GridPosition, attacker.Data.AttackPattern)
            .Where(cell => _grid.HasClearTargetLine(attacker, cell));

    public async Task<AttackResult> TryAttack(Unit attacker, ICombatTarget target, Vector2I targetCell)
    {
        if (attacker == null) return AttackResult.NoAttacker;
        if (attacker.IsStunned()) return AttackResult.Stunned;
        if (target == null || !target.CanReceiveDamage(DamageSource.BasicAttack)) return AttackResult.NoTarget;
        if (target.Team == attacker.Team) return AttackResult.AllyTarget;
        var cellsInRange = _grid.GetCellsInPattern(attacker.GridPosition, attacker.Data.AttackPattern)
            .Where(cell => target is Building building ? building.Footprint.HasPoint(cell) : cell == targetCell)
            .ToArray();
        if (cellsInRange.Length == 0) return AttackResult.OutOfRange;

        Vector2I? attackCell = null;
        foreach (var cell in cellsInRange)
        {
            if (!_grid.HasClearTargetLine(attacker, cell)) continue;
            attackCell ??= cell;
            if (cell == targetCell)
            {
                attackCell = cell;
                break;
            }
        }
        if (!attackCell.HasValue) return AttackResult.LineBlocked;
        if (!_turnManager.TrySpendAP(attacker.Data.AttackAPCost))
            return AttackResult.NotEnoughAP;

        if (_grid.IsMatchAuthority)
        {
            ApplyHit();
            return AttackResult.Success;
        }

        attacker.FaceCell(attackCell.Value);
        bool hasImpactFrame = attacker.Data.AttackImpactFrame >= 0;
        if (!await attacker.PlayAttackAnimationAsync(hasImpactFrame ? ApplyHit : null))
            return AttackResult.Interrupted;

        if (!hasImpactFrame) ApplyHit();
        return AttackResult.Success;

        void ApplyHit()
        {
            if (!_grid.IsMatchAuthority)
            {
                var sounds = attacker.Data.AttackSounds;
                sounds?.OnEffectStart();
                if (target is not Building { IsMainBuilding: true })
                {
                    if (sounds?.Impact != null) sounds.PlayImpact();
                    else GameAudio.Play(GameAudio.Effect.Hit);
                }
            }
            int damageDealt = target.TakeDamage(attacker.Data.AttackDamage, DamageSource.BasicAttack);
            attacker.NotifyDamageDealt(target, damageDealt);
        }
    }
}
