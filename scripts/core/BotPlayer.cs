using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

public class BotPlayer
{
    private const UnitData.Faction Team = UnitData.Faction.Enemy;

    private readonly Grid _grid;
    private readonly MovementController _movement;
    private readonly AttackController _attack;
    private readonly AbilityController _abilities;
    private readonly DeploymentController _deployment;
    private readonly IEnumerable<UnitData> _recruits;
    private readonly BotDifficulty _difficulty;

    private enum ActionKind { Move, Attack, Ability }

    private record Choice(Unit Unit, Vector2I Cell, ActionKind Kind, double Score,
        ICombatTarget Target = null, AbilityData Ability = null, IReadOnlyDictionary<Vector2I, int> Costs = null);

    public BotPlayer(Grid grid, MovementController movement, AttackController attack, AbilityController abilities,
        DeploymentController deployment, IEnumerable<UnitData> recruits, BotDifficulty difficulty)
    {
        _grid = grid;
        _movement = movement;
        _attack = attack;
        _abilities = abilities;
        _deployment = deployment;
        _recruits = recruits;
        _difficulty = difficulty;
    }

    private bool CanAct => GodotObject.IsInstanceValid(_grid) && _grid.BotCanAct;
    private bool Expert => _difficulty == BotDifficulty.Expert;

    public async Task PlayTurn()
    {
        await Pause(0.35);
        if (!CanAct) return;

        int rosterLimit = _difficulty switch { BotDifficulty.Easy => 2, BotDifficulty.Expert => 5, _ => 3 };
        int recruitCount = Expert ? 2 : 1;
        for (int i = 0; i < recruitCount && Allies().Count < rosterLimit; i++)
        {
            if (!TryRecruit()) break;
            await Pause(0.27);
            if (!CanAct) return;
        }

        int actions = _difficulty switch { BotDifficulty.Easy => 2, BotDifficulty.Expert => 10, _ => 5 };
        for (int i = 0; i < actions && CanAct && _grid.TurnManager.CurrentAP > 0; i++)
        {
            var choice = PickAction();
            if (choice == null || !await Execute(choice)) break;
            if (!CanAct) break;
            await Pause(0.20);
        }
    }

    private List<Unit> Allies() => _grid.UnitManager.GetAllUnits().Where(unit => unit.Team == Team).ToList();

    private bool TryRecruit()
    {
        var allies = Allies();
        var goal = _grid.Buildings.GetMainBuilding(UnitData.Faction.Player).Footprint.Position;
        int gold = _grid.TurnManager.GetGold(Team);
        var cells = Grid.GetCellsInArea(_grid.BoardBounds)
            .Where(cell => _grid.IsInDeploymentZone(cell, Team) && !_grid.IsCellOccupied(cell))
            .OrderBy(cell => Distance(cell, goal))
            .ThenBy(cell => Math.Abs(cell.X - cell.Y))
            .ToArray();

        foreach (var recruit in _recruits.Where(data => data.GoldCost <= gold)
            .OrderByDescending(data => RecruitValue(data, allies)))
        {
            foreach (var cell in cells)
            {
                if (_deployment.TryRecruit(recruit, cell) == DeploymentController.Result.Success)
                    return true;
            }
        }

        return false;
    }

    private double RecruitValue(UnitData recruit, List<Unit> allies)
    {
        if (_difficulty == BotDifficulty.Easy) return GD.Randf();
        double score = recruit.AttackDamage + recruit.MaxHealth * 0.35 - recruit.GoldCost * 0.35;
        if (allies.Any(unit => unit.Data == recruit)) score -= Expert ? 32 : 12;
        if (Expert && recruit.Movement == UnitData.MovementType.Flying) score += 12;
        if (Expert && allies.Count >= 2 && recruit.Abilities.Any(ability => ability.Effects.Any(effect => effect is HealEffect)))
            score += 22;
        return score;
    }

    private Choice PickAction()
    {
        var core = _grid.Buildings.GetMainBuilding(UnitData.Faction.Player);
        var enemies = _grid.UnitManager.GetAllUnits().Where(unit => unit.Team != Team).ToList();
        var ownCore = _grid.Buildings.GetMainBuilding(Team);
        int ap = _grid.TurnManager.CurrentAP;
        Choice best = null;

        foreach (var unit in Allies().Where(unit => !unit.IsStunned()))
        {
            if (unit.Data.AttackAPCost <= ap)
            {
                foreach (var cell in _attack.GetReachableCells(unit))
                {
                    var target = _grid.GetCombatTargetAt(cell);
                    if (target == null || target.Team == Team) continue;
                    double score = RateDamage(target, unit.Data.AttackDamage, ownCore);
                    Consider(new Choice(unit, cell, ActionKind.Attack, score, Target: target));
                }
            }

            if (_difficulty != BotDifficulty.Easy)
            {
                foreach (var ability in unit.Data.Abilities)
                foreach (var cell in _abilities.GetReachableCells(unit, ability))
                {
                    if (!_abilities.CanUse(unit, ability, cell)) continue;
                    double score = RateAbility(unit, ability, cell, ownCore, enemies);
                    if (score > 0)
                        Consider(new Choice(unit, cell, ActionKind.Ability, score, Ability: ability));
                }
            }

            var goal = core.Footprint;
            if (Expert && ownCore != null)
            {
                var threat = enemies.Where(enemy => Distance(enemy.GridPosition, ownCore.Footprint) <= 3)
                    .OrderBy(enemy => Distance(unit.GridPosition, enemy.GridPosition)).FirstOrDefault();
                if (threat != null && Distance(unit.GridPosition, threat.GridPosition) <= 6)
                    goal = new Rect2I(threat.GridPosition, Vector2I.One);
            }

            var costs = _movement.GetReachableCosts(unit);
            var route = DistancesToAttack(unit, goal);
            double DistanceToGoal(Vector2I cell) => route.TryGetValue(cell, out var value)
                ? value : 50 + Distance(cell, goal);
            double before = DistanceToGoal(unit.GridPosition);

            foreach (var (cell, cost) in costs)
            {
                if (cost > ap) continue;
                double approach = before - DistanceToGoal(cell);
                if (approach <= 0) continue;
                double score = 7 + approach * 4 - cost * 0.6;
                if (Expert)
                {
                    if (DistanceToGoal(cell) == 0 && ap - cost >= unit.Data.AttackAPCost) score += 8;
                    score -= enemies.Count(enemy => enemy.Data.AttackPattern.Contains(cell - enemy.GridPosition)) * 2;
                }
                Consider(new Choice(unit, cell, ActionKind.Move, score, Costs: costs));
            }
        }

        return best;

        void Consider(Choice choice)
        {
            double noise = _difficulty == BotDifficulty.Easy ? GD.Randf() * 9 : 0;
            choice = choice with { Score = choice.Score + noise };
            if (best == null || choice.Score > best.Score)
                best = choice;
        }
    }

    private Dictionary<Vector2I, int> DistancesToAttack(Unit unit, Rect2I target)
    {
        var distances = new Dictionary<Vector2I, int>();
        var queue = new Queue<Vector2I>();
        foreach (var tile in Grid.GetCellsInArea(target))
        foreach (var offset in unit.Data.AttackPattern)
        {
            var from = tile - offset;
            if (!_grid.IsInsideBoard(from) || target.HasPoint(from)) continue;
            if (!_grid.HasClearTargetLine(unit, from, tile)) continue;
            if (from != unit.GridPosition && _grid.IsCellOccupied(from)) continue;
            if (distances.TryAdd(from, 0)) queue.Enqueue(from);
        }

        while (queue.TryDequeue(out var cell))
        {
            foreach (var neighbor in _grid.GetCellsInPattern(cell, MovementController.NeighborOffsets))
            {
                if (neighbor != unit.GridPosition && !_movement.CanTraverse(unit, neighbor)) continue;
                if (distances.TryAdd(neighbor, distances[cell] + 1)) queue.Enqueue(neighbor);
            }
        }

        return distances;
    }

    private double RateDamage(ICombatTarget target, int damage, Building ownCore)
    {
        if (target is Building building)
            damage = Mathf.CeilToInt(damage * (100 - building.Data.DamageReductionPercent) / 100f);

        double score = 18 + Math.Min(damage, target.CurrentHealth) * 0.7;
        if (target is Building { IsMainBuilding: true }) return score + 36;
        if (damage >= target.CurrentHealth) score += Expert ? 22 : 12;
        if (Expert && target is Unit unit && ownCore != null && Distance(unit.GridPosition, ownCore.Footprint) <= 3)
            score += 20;
        return score;
    }

    private double RateAbility(Unit caster, AbilityData ability, Vector2I cell, Building ownCore, List<Unit> enemies)
    {
        var target = _grid.GetCombatTargetAt(cell);
        double score = 0;
        foreach (var effect in ability.Effects)
        {
            switch (effect)
            {
                case DamageEffect damage when target is not null && target.Team != Team && target.CanReceiveDamage(DamageSource.Ability):
                    score += RateDamage(target, caster.ModifyOutgoingDamage(damage.Damage, target), ownCore);
                    break;
                case SplashDamageEffect splash:
                    foreach (var hit in splash.SplashOffsets.Select(offset => _grid.GetCombatTargetAt(cell + offset)).Distinct())
                    {
                        if (hit != null && hit.Team != Team && hit.CanReceiveDamage(DamageSource.Ability))
                            score += RateDamage(hit, caster.ModifyOutgoingDamage(splash.Damage, hit), ownCore);
                    }
                    break;
                case HealEffect healing when target is Unit ally:
                    int hp = Math.Min(ally.MaxHealth - ally.CurrentHealth, healing.HealAmount);
                    if (hp > 0) score += 14 + hp * (Expert ? 1.15 : 0.75);
                    break;
                case StatusEffect status when target is Unit victim && victim.Team != Team:
                    score += status.Status == StatusEffect.StatusType.Stun && !victim.IsStunned() ? 9 : 3;
                    break;
                case StatusEffect { Status: StatusEffect.StatusType.Guard } when Expert:
                    if (enemies.Any(enemy => Distance(enemy.GridPosition, caster.GridPosition) <= 2))
                        score += 19;
                    break;
            }
        }

        return score > 0 ? score + (caster.Data.AttackAPCost - ability.APCost) * 2 : 0;
    }

    private async Task<bool> Execute(Choice choice) => choice.Kind switch
    {
        ActionKind.Move => _movement.TryMove(choice.Unit, choice.Cell, choice.Costs) == MovementController.MoveResult.Success,
        ActionKind.Attack => await _attack.TryAttack(choice.Unit, choice.Target, choice.Cell) == AttackController.AttackResult.Success,
        _ => await _abilities.TryUseAbility(choice.Unit, choice.Ability, choice.Cell) == AbilityController.AbilityResult.Success
    };

    private async Task Pause(double seconds) =>
        await _grid.ToSignal(_grid.GetTree().CreateTimer(seconds), SceneTreeTimer.SignalName.Timeout);

    private static int Distance(Vector2I a, Vector2I b) => Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y);

    private static int Distance(Vector2I cell, Rect2I area) => Distance(cell,
        new Vector2I(Math.Clamp(cell.X, area.Position.X, area.End.X - 1), Math.Clamp(cell.Y, area.Position.Y, area.End.Y - 1)));
}
