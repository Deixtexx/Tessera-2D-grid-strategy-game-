using Godot;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

public class AbilityController
{
    public enum AbilityResult
    {
        Success,
        NoAbility,
        Stunned,
        NotEnoughAP,
        CellOccupied,
        InvalidTarget,
        OutOfRange,
        Interrupted
    }

    private readonly Grid _grid;
    private readonly UnitManager _unitManager;
    private readonly TurnManager _turnManager;

    public AbilityController(Grid grid, UnitManager unitManager, TurnManager turnManager)
    {
        _grid = grid;
        _unitManager = unitManager;
        _turnManager = turnManager;
    }

    public bool IsInTargetingPattern(Vector2I targetCell, Unit caster, AbilityData ability) =>
        _grid.IsInsideBoard(targetCell) && ability.TargetingPattern.Contains(targetCell - caster.GridPosition);

    public IEnumerable<Vector2I> GetPreviewCells(Vector2I hoveredCell, AbilityData ability)
    {
        var offsets = ability.Effects.SelectMany(effect => effect.GetEffectOffsets());
        return _grid.GetCellsInPattern(hoveredCell, offsets).Distinct();
    }

    public async Task<AbilityResult> TryUseAbility(Unit caster, AbilityData ability, Vector2I targetCell)
    {
        if (caster == null || ability == null) return AbilityResult.NoAbility;
        if (caster.IsStunned()) return AbilityResult.Stunned;
        if (!IsInTargetingPattern(targetCell, caster, ability)) return AbilityResult.OutOfRange;

        var target = _unitManager.GetUnitAt(targetCell);
        if (!IsValidTarget(caster, target, ability.Target, targetCell))
            return AbilityResult.InvalidTarget;

        var dash = ability.Effects.OfType<DashEffect>().FirstOrDefault();
        if (dash != null && _grid.IsCellOccupied(targetCell))
            return AbilityResult.CellOccupied;

        if (!_turnManager.TrySpendAP(ability.APCost))
            return AbilityResult.NotEnoughAP;

        caster.FaceCell(targetCell);
        Task<bool> resolution = Task.FromResult(false);
        bool completed = await caster.PlayActionAnimationAsync(ability.CastAnimation, ability.ImpactFrame,
            () => resolution = ResolveAbilityAsync(caster, target, ability, targetCell, dash));

        bool resolved = await resolution;
        return completed && resolved ? AbilityResult.Success : AbilityResult.Interrupted;
    }

    private bool IsValidTarget(Unit caster, Unit target, AbilityTargetType targetType, Vector2I cell) => targetType switch
    {
        AbilityTargetType.Enemy => target != null && target.Team != caster.Team,
        AbilityTargetType.Ally => target != null && target.Team == caster.Team,
        AbilityTargetType.Self => target == caster,
        AbilityTargetType.AnyUnit => target != null,
        AbilityTargetType.EmptyCell => !_grid.IsCellOccupied(cell),
        AbilityTargetType.AnyCell => true,
        _ => false
    };

    private async Task<bool> ResolveAbilityAsync(Unit caster, Unit target, AbilityData ability,
        Vector2I targetCell, DashEffect dash)
    {
        Vector2 destination = _grid.CellCenterGlobal(targetCell);
        if (dash != null && !await dash.MoveCasterAsync(caster, targetCell, destination))
            return false;

        if (ability.VfxFrames != null)
            return await AbilityVfx.PlayAsync(_grid, ability, caster.GlobalPosition, destination,
                () => ApplyEffects(caster, target, ability, targetCell));

        ApplyEffects(caster, target, ability, targetCell);
        return true;
    }

    private void ApplyEffects(Unit caster, Unit target, AbilityData ability, Vector2I targetCell)
    {
        int totalDamage = 0;
        foreach (var effect in ability.Effects)
            totalDamage += effect.Apply(target, caster, _unitManager, targetCell);

        caster.NotifyDamageDealt(target, totalDamage);
    }
}
