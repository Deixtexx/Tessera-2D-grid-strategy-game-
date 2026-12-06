using Godot;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

public class AbilityController
{
    public enum AbilityResult
    {
        Success,
        NotEnoughAP,
        CellOccupied,
        InvalidTarget,
        OutOfRange,
        Interrupted
    }

    private UnitManager _unitManager;
    private TurnManager _turnManager;

    public AbilityController(UnitManager unitManager, TurnManager turnManager)
    {
        _unitManager = unitManager;
        _turnManager = turnManager;
    }

    public bool IsInTargetingPattern(Vector2I targetCell, Unit caster, AbilityData ability)
    {
        Vector2I offset = targetCell - caster.GridPosition;
        foreach (var p in ability.TargetingPattern)
            if (p == offset) return true;
        return false;
    }

    public List<Vector2I> GetPreviewCells(Vector2I hoveredCell, AbilityData ability, int mapWidth, int mapHeight)
    {
        var result = new List<Vector2I>();
        foreach (var effect in ability.Effects)
            foreach (var offset in effect.GetEffectOffsets())
            {
                Vector2I cell = hoveredCell + offset;
                if (cell.X >= 0 && cell.X < mapWidth && cell.Y >= 0 && cell.Y < mapHeight)
                    result.Add(cell);
            }
        return result;
    }

    public bool CanUseAbility(Unit caster, Unit target, AbilityData ability, Vector2I targetCell)
    {
        foreach (var effect in ability.Effects)
        {
            if (effect is DashEffect && _unitManager.IsCellOccupied(targetCell))
                return false; // клетка для приземления занята
        }

        if (_turnManager.CurrentAP < ability.APCost)
            return false;

        return true;
    }

    public async Task<AbilityResult> TryUseAbility(Unit caster, Unit target, AbilityData ability, Vector2I targetCell, Grid grid)
    {
        var dash = ability.Effects.OfType<DashEffect>().FirstOrDefault();
        if (dash != null && _unitManager.IsCellOccupied(targetCell))
            return AbilityResult.CellOccupied;

        if (!_turnManager.TrySpendAP(ability.APCost))
            return AbilityResult.NotEnoughAP;

        caster.FaceCell(targetCell);
        Task<bool> resolution = Task.FromResult(false);
        bool completed = await caster.PlayActionAnimationAsync(ability.CastAnimation, ability.ImpactFrame,
            () => resolution = ResolveAbilityAsync(caster, target, ability, targetCell, grid, dash));

        bool resolved = await resolution;
        return completed && resolved ? AbilityResult.Success : AbilityResult.Interrupted;
    }

    private async Task<bool> ResolveAbilityAsync(Unit caster, Unit target, AbilityData ability,
        Vector2I targetCell, Grid grid, DashEffect dash)
    {
        Vector2 destination = grid.CellCenterGlobal(targetCell);
        if (dash != null && !await dash.MoveCasterAsync(caster, targetCell, destination))
            return false;

        if (ability.VfxFrames != null)
            return await AbilityVfx.PlayAsync(grid, ability, caster.GlobalPosition, destination,
                () => ApplyEffects(caster, target, ability, targetCell));

        ApplyEffects(caster, target, ability, targetCell);
        return true;
    }

    private void ApplyEffects(Unit caster, Unit target, AbilityData ability, Vector2I targetCell)
    {
        int totalDamage = 0;

        foreach (var effect in ability.Effects)
            totalDamage += effect.Apply(target, caster, _unitManager, targetCell);

        foreach (var passive in caster.Data.Passives)
            passive.OnDealDamage(caster, target, totalDamage);
    }
}
