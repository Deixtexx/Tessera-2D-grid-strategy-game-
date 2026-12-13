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
        OnCooldown,
        Stunned,
        NotEnoughAP,
        NotEnoughGold,
        BuildingLimitReached,
        CellOccupied,
        InvalidTarget,
        TargetImmune,
        OutOfRange,
        LineBlocked,
        PathBlocked,
        Interrupted
    }

    private readonly Grid _grid;
    private readonly TurnManager _turnManager;

    public AbilityController(Grid grid, TurnManager turnManager)
    {
        _grid = grid;
        _turnManager = turnManager;
    }

    public bool IsInTargetingPattern(Vector2I targetCell, Unit caster, AbilityData ability) =>
        _grid.IsInsideBoard(targetCell) && ability.TargetingPattern.Contains(targetCell - caster.GridPosition);

    public IEnumerable<Vector2I> GetReachableCells(Unit caster, AbilityData ability)
    {
        var cells = _grid.GetCellsInPattern(caster.GridPosition, ability.TargetingPattern);
        bool hasAreaEffect = HasAreaEffect(ability);
        bool movesCaster = ability.Effects.Any(effect => effect is DashEffect);
        return cells.Where(cell => CheckTargetPath(caster, cell, hasAreaEffect, movesCaster) == AbilityResult.Success);
    }

    public bool HasClearTargetPath(Unit caster, AbilityData ability, Vector2I targetCell) =>
        CheckTargetPath(caster, targetCell, HasAreaEffect(ability), ability.Effects.Any(effect => effect is DashEffect))
        == AbilityResult.Success;

    private AbilityResult CheckTargetPath(Unit caster, Vector2I targetCell, bool hasAreaEffect, bool movesCaster)
    {
        if (movesCaster && !_grid.CanCrossWalls(caster, targetCell)) return AbilityResult.PathBlocked;
        if (!hasAreaEffect && !_grid.HasClearTargetLine(caster, targetCell)) return AbilityResult.LineBlocked;
        return AbilityResult.Success;
    }

    public IEnumerable<Vector2I> GetPreviewCells(Vector2I hoveredCell, AbilityData ability) =>
        _grid.GetCellsInPattern(hoveredCell, GetEffectOffsets(ability));

    internal static bool HasAreaEffect(AbilityData ability) => GetEffectOffsets(ability).Skip(1).Any();

    private static IEnumerable<Vector2I> GetEffectOffsets(AbilityData ability) =>
        ability.Effects.SelectMany(effect => effect.GetEffectOffsets()).Distinct();

    public async Task<AbilityResult> TryUseAbility(Unit caster, AbilityData ability, Vector2I targetCell)
    {
        var check = CheckUse(caster, ability, targetCell, out var target, out var dash);
        if (check != AbilityResult.Success) return check;
        if (!_turnManager.TrySpendAP(ability.APCost))
            return AbilityResult.NotEnoughAP;

        caster.StartAbilityCooldown(ability);
        if (_grid.IsMatchAuthority)
        {
            if (dash != null) caster.MoveTo(targetCell, _grid.CellCenterGlobal(targetCell));
            ApplyEffects(caster, target, ability, targetCell);
            return AbilityResult.Success;
        }

        caster.FaceCell(targetCell);
        Task<bool> resolution = Task.FromResult(false);
        bool completed = await caster.PlayActionAnimationAsync(ability.CastAnimation, ability.ImpactFrame,
            () => resolution = ResolveAbilityAsync(caster, target, ability, targetCell, dash),
            ability.Sounds?.CreateFrameCues());

        bool resolved = await resolution;
        return completed && resolved ? AbilityResult.Success : AbilityResult.Interrupted;
    }

    public bool CanUse(Unit caster, AbilityData ability, Vector2I cell) =>
        CheckUse(caster, ability, cell, out _, out _) == AbilityResult.Success;

    private AbilityResult CheckUse(Unit caster, AbilityData ability, Vector2I targetCell,
        out ICombatTarget target, out DashEffect dash)
    {
        target = null;
        dash = null;
        if (caster == null || ability == null) return AbilityResult.NoAbility;
        if (caster.IsStunned()) return AbilityResult.Stunned;
        if (caster.GetRemainingCooldown(ability) > 0) return AbilityResult.OnCooldown;
        if (!IsInTargetingPattern(targetCell, caster, ability)) return AbilityResult.OutOfRange;

        target = _grid.GetCombatTargetAt(targetCell);
        if (!IsValidTarget(caster, target, ability.Target, targetCell))
            return AbilityResult.InvalidTarget;
        if (ability.Target == AbilityTargetType.Enemy && !target.CanReceiveDamage(DamageSource.Ability))
            return AbilityResult.TargetImmune;
        dash = ability.Effects.OfType<DashEffect>().FirstOrDefault();
        var path = CheckTargetPath(caster, targetCell, HasAreaEffect(ability), dash != null);
        if (path != AbilityResult.Success) return path;
        if (dash != null && _grid.IsCellOccupied(targetCell))
            return AbilityResult.CellOccupied;

        var construction = ability.Effects.OfType<BuildWallEffect>().FirstOrDefault();
        if (construction != null)
        {
            var wall = construction.Wall;
            if (wall == null || caster.Team != _turnManager.CurrentTeam) return AbilityResult.InvalidTarget;
            if (_grid.Buildings.IsTeamLimitReached(wall, caster.Team)) return AbilityResult.BuildingLimitReached;
            if (_turnManager.GetGold(caster.Team) < wall.GoldCost) return AbilityResult.NotEnoughGold;
        }

        return _turnManager.CurrentAP >= ability.APCost ? AbilityResult.Success : AbilityResult.NotEnoughAP;
    }

    private bool IsValidTarget(Unit caster, ICombatTarget target, AbilityTargetType targetType, Vector2I cell) => targetType switch
    {
        AbilityTargetType.Enemy => target != null && target.Team != caster.Team,
        AbilityTargetType.Ally => target is Unit && target.Team == caster.Team,
        AbilityTargetType.Self => target == caster,
        AbilityTargetType.AnyUnit => target is Unit,
        AbilityTargetType.EmptyCell => !_grid.IsCellOccupied(cell),
        AbilityTargetType.AnyCell => true,
        _ => false
    };

    private async Task<bool> ResolveAbilityAsync(Unit caster, ICombatTarget target, AbilityData ability,
        Vector2I targetCell, DashEffect dash)
    {
        ability.Sounds?.OnEffectStart();
        Vector2 destination = _grid.CellCenterGlobal(targetCell);
        if (dash != null && !await dash.MoveCasterAsync(caster, targetCell, destination))
            return false;

        if (ability.VfxFrames != null)
            return await AbilityVfx.PlayAsync(_grid, ability, caster.GlobalPosition, destination, ResolveImpact);

        ResolveImpact();
        return true;

        void ResolveImpact()
        {
            if (ability.ImpactShakeStrength > 0f && _grid.GetViewport().GetCamera2D() is ArenaCamera camera)
                camera.Shake(ability.ImpactShakeStrength, ability.ImpactShakeDuration);
            ability.Sounds?.PlayImpact();
            ApplyEffects(caster, target, ability, targetCell);
        }
    }

    private void ApplyEffects(Unit caster, ICombatTarget target, AbilityData ability, Vector2I targetCell)
    {
        int totalDamage = 0;
        foreach (var effect in ability.Effects)
            totalDamage += effect.Apply(target, caster, _grid, targetCell);

        caster.NotifyDamageDealt(target, totalDamage);
    }
}
