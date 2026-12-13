using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

internal sealed class AIBrain
{
    internal const UnitData.Faction Team = UnitData.Faction.Enemy;

    internal enum Intent { Strike, Cast, Advance, Retreat }
    internal sealed record Strike(ICombatTarget Target, Vector2I Cell, int Damage, double Utility);
    internal sealed record Decision(Unit Unit, Vector2I Cell, Intent Intent, double Utility,
        Strike Attack = null, AbilityData Ability = null, IReadOnlyDictionary<Vector2I, int> Costs = null);
    internal sealed record Recruit(UnitData Unit, Vector2I Cell, double Utility);

    private readonly Grid _grid;
    private readonly MovementController _movement;
    private readonly AbilityController _abilities;
    private readonly BotDifficulty _difficulty;
    private readonly Dictionary<Unit, HashSet<Vector2I>> _visited = new();
    private Unit[] _allies;
    private Unit[] _enemies;
    private Building _ownCore;
    private Building _enemyCore;
    private BotThreatMap _threats;
    private int _ap;

    public AIBrain(Grid grid, MovementController movement, AbilityController abilities, BotDifficulty difficulty)
    {
        _grid = grid;
        _movement = movement;
        _abilities = abilities;
        _difficulty = difficulty;
    }

    private bool Expert => _difficulty == BotDifficulty.Expert;
    private bool Easy => _difficulty == BotDifficulty.Easy;
    private double RiskWeight => Easy ? 0.62 : Expert ? 1.06 : 0.86;
    private double Noise => Easy ? GD.Randf() * 2.4 - 1.2 : 0;

    private void ReadBoard()
    {
        var units = _grid.UnitManager.GetAllUnits();
        _allies = units.Where(unit => unit.Team == Team).ToArray();
        _enemies = units.Where(unit => unit.Team != Team).ToArray();
        _ownCore = _grid.Buildings.GetMainBuilding(Team);
        _enemyCore = _grid.Buildings.GetMainBuilding(UnitData.Faction.Player);
        _ap = _grid.TurnManager.CurrentAP;
        _threats = new BotThreatMap(_grid, _movement, _enemies, _difficulty);
    }

    public IEnumerable<Recruit> RecruitmentOptions(IEnumerable<UnitData> roster)
    {
        ReadBoard();
        int gold = _grid.TurnManager.GetGold(Team);
        var cells = Grid.GetCellsInArea(_grid.BoardBounds)
            .Where(cell => _grid.IsInDeploymentZone(cell, Team) && !_grid.IsCellOccupied(cell))
            .Select(cell => (Cell: cell, Damage: _threats.DamageAt(cell))).ToArray();
        var defender = _enemies.Where(ThreatensCore).OrderBy(enemy => Distance(enemy.GridPosition, _ownCore.Footprint)).FirstOrDefault();
        var goal = defender?.GridPosition ?? _enemyCore.Footprint.Position;
        var eligible = roster.Where(data => data.GoldCost <= gold && !_grid.UnitManager.IsTeamLimitReached(data, Team))
            .Select(data => (Data: data, Value: RecruitValue(data) + Noise * 2));

        return eligible.SelectMany(entry => cells.Select(candidate =>
        {
            double danger = candidate.Damage / Math.Max(1, entry.Data.MaxHealth);
            int isolation = _allies.Select(ally => Distance(ally.GridPosition, candidate.Cell)).DefaultIfEmpty(3).Min();
            double position = -Distance(candidate.Cell, goal) * 1.8
                - (candidate.Damage * 0.35 + Math.Max(0, danger - 0.55) * 29) * RiskWeight
                - Math.Max(0, isolation - 3) * 1.6;
            if (Expert && defender != null)
            {
                bool intercept = entry.Data.AttackPattern.Contains(defender.GridPosition - candidate.Cell);
                if (intercept)
                    position += entry.Data.AttackDamage * 0.42
                        + (entry.Data.AttackDamage >= defender.CurrentHealth ? 16 : 0);
            }
            return new Recruit(entry.Data, candidate.Cell, entry.Value + position);
        })).OrderByDescending(recruit => recruit.Utility);
    }

    private double RecruitValue(UnitData data)
    {
        int duplicates = _allies.Count(unit => unit.Data == data);
        int range = data.AttackPattern.Select(offset => Distance(Vector2I.Zero, offset)).DefaultIfEmpty().Max();
        double value = data.AttackDamage * 0.52 + data.MaxHealth * 0.3 + range * 4
            - data.GoldCost * 0.24 - duplicates * (Easy ? 12 : 20);
        if (range == 1 && !_allies.Any(unit => unit.MaxHealth >= 60)) value += 13;
        if (IsHealer(data))
        {
            int missing = _allies.Sum(ally => ally.MaxHealth - ally.CurrentHealth);
            value += Easy ? -16 : _allies.Length < 2 ? -17 : 19 + Math.Min(missing, 60) * 0.4;
        }
        if (Expert)
        {
            bool ranged = data.AttackPattern.Any(offset => Distance(Vector2I.Zero, offset) >= 2);
            if (ranged) value += 14 + (double)data.AttackDamage / Math.Max(1, data.AttackAPCost);
            if (data.Movement == UnitData.MovementType.Flying) value += duplicates == 0 ? 8 : 2;
            if (data.MaxHealth >= 60 && _enemies.Any(ThreatensCore)) value += 17;
        }
        return value;
    }

    public Decision Choose(int stepsLeft)
    {
        ReadBoard();
        Decision best = null;

        foreach (var unit in _allies.Where(unit => !unit.IsStunned()))
        {
            var origin = unit.GridPosition;
            double currentRisk = Risk(unit, origin);
            var strike = BestStrike(unit, origin, _ap, Easy ? 1 : stepsLeft);
            if (strike != null)
            {
                double remainingRisk = Risk(unit, origin, DefeatedBy(strike));
                Consider(new Decision(unit, strike.Cell, Intent.Strike,
                    strike.Utility + (currentRisk - remainingRisk) * 0.55 - remainingRisk * 0.18, strike));
            }

            if (!Easy)
            {
                foreach (var ability in unit.Data.Abilities)
                foreach (var cell in _abilities.GetReachableCells(unit, ability))
                {
                    if (!_abilities.CanUse(unit, ability, cell)) continue;
                    double value = RateAbility(unit, ability, cell, currentRisk);
                    if (value > 0) Consider(new Decision(unit, cell, Intent.Cast, value, Ability: ability));
                }
            }

            var target = Goal(unit);
            var pattern = target is Unit ally && ally.Team == Team
                ? unit.Data.Abilities.First(ability => ability.Effects.Any(effect => effect is HealEffect)).TargetingPattern
                : unit.Data.AttackPattern;
            var footprint = Footprint(target);
            var route = DistancesToPattern(unit, footprint, pattern);
            var costs = _movement.GetReachableCosts(unit);
            int routeBefore = RouteDistance(origin);
            double positionBefore = PositionValue(unit, origin);
            _visited.TryGetValue(unit, out var seen);
            foreach (var (cell, cost) in costs)
            {
                if (cost > _ap || seen?.Contains(cell) == true) continue;
                int advance = routeBefore - RouteDistance(cell);
                var followUp = stepsLeft > 1 && !Easy ? BestStrike(unit, cell, _ap - cost) : null;
                double risk = Risk(unit, cell, DefeatedBy(followUp));
                double safer = currentRisk - risk;
                if (advance <= 0 && safer < 3 && followUp == null) continue;
                if (advance <= 0 && safer < 3 && strike?.Target == followUp?.Target
                    && (strike?.Utility ?? 0) >= (followUp?.Utility ?? 0)) continue;

                double utility = Math.Clamp(advance, -3, 5) * 4.1 + (advance > 0 ? 2 : 0) - cost * 0.75
                    + safer * 0.82 - risk * 0.25 + PositionValue(unit, cell) - positionBefore;
                if (followUp != null) utility += Math.Max(0, followUp.Utility) * (Expert ? 0.77 : 0.62);
                Consider(new Decision(unit, cell, advance > 0 ? Intent.Advance : Intent.Retreat,
                    utility, followUp, Costs: costs));
            }

            int RouteDistance(Vector2I cell) => route.TryGetValue(cell, out var distance)
                ? distance : 40 + Distance(cell, footprint);
        }

        return best;

        void Consider(Decision candidate)
        {
            double value = candidate.Utility + Noise;
            if (value > (best?.Utility ?? 1.0))
                best = candidate with { Utility = value };
        }
    }

    public void RecordAction(Unit unit, Vector2I from, bool moved)
    {
        if (!moved)
        {
            _visited.Remove(unit);
            return;
        }
        if (!_visited.TryGetValue(unit, out var seen))
            _visited.Add(unit, seen = new HashSet<Vector2I>());
        seen.Add(from);
        seen.Add(unit.GridPosition);
    }

    private ICombatTarget Goal(Unit unit)
    {
        var origin = unit.GridPosition;
        if (IsHealer(unit.Data) && !Easy)
        {
            var patient = _allies.Where(ally => ally != unit && ally.MaxHealth - ally.CurrentHealth >= 10)
                .OrderByDescending(ally => (ally.MaxHealth - ally.CurrentHealth) - Distance(origin, ally.GridPosition) * 5)
                .FirstOrDefault();
            if (patient != null) return patient;
        }

        var defender = _enemies.Where(ThreatensCore)
            .OrderBy(enemy => Distance(origin, enemy.GridPosition)).FirstOrDefault();
        if (defender != null && Distance(origin, defender.GridPosition) <= 7) return defender;

        int sphereDistance = Distance(origin, _enemyCore.Footprint);
        var opponent = _enemies.OrderBy(enemy => Distance(origin, enemy.GridPosition)
            - (Expert ? 1 - (double)enemy.CurrentHealth / enemy.MaxHealth : 0) * 3).FirstOrDefault();
        return opponent != null && Distance(origin, opponent.GridPosition) <= Math.Min(6, sphereDistance + 1)
            ? opponent : _enemyCore;
    }

    private Strike BestStrike(Unit unit, Vector2I from, int ap, int steps = 1)
    {
        if (unit.Data.AttackAPCost > ap) return null;
        int hits = Math.Min(steps, ap / Math.Max(1, unit.Data.AttackAPCost));
        Strike best = null;
        foreach (var cell in _grid.GetCellsInPattern(from, unit.Data.AttackPattern))
        {
            var target = _grid.GetCombatTargetAt(cell);
            if (target == null || target.Team == Team || !target.CanReceiveDamage(DamageSource.BasicAttack)
                || !_grid.HasClearTargetLine(unit, from, cell)) continue;
            int damage = EstimateDamage(target, unit.Data.AttackDamage);
            double utility = DamageValue(target, damage) - unit.Data.AttackAPCost * 1.6;
            if (damage > 0 && damage < target.CurrentHealth && damage * hits >= target.CurrentHealth)
            {
                int finishingHits = (target.CurrentHealth + damage - 1) / damage;
                int total = damage * finishingHits;
                utility += (DamageValue(target, total) - DamageValue(target, damage)) * 0.66
                    - unit.Data.AttackAPCost * (finishingHits - 1) * 1.6;
                damage = total;
            }
            if (best == null || utility > best.Utility)
                best = new Strike(target, cell, damage, utility);
        }
        return best;
    }

    private double RateAbility(Unit caster, AbilityData ability, Vector2I cell, double currentRisk)
    {
        var target = _grid.GetCombatTargetAt(cell);
        var damage = new Dictionary<ICombatTarget, int>();
        double utility = 0;
        bool dash = false;
        foreach (var effect in ability.Effects)
        {
            switch (effect)
            {
                case DamageEffect hit:
                    AddDamage(target, hit.Damage);
                    break;
                case SplashDamageEffect splash:
                    foreach (var victim in splash.SplashOffsets.Select(offset => _grid.GetCombatTargetAt(cell + offset)).Distinct())
                        AddDamage(victim, splash.Damage);
                    break;
                case HealEffect healing when target is Unit ally:
                    int hp = Math.Min(ally.MaxHealth - ally.CurrentHealth, healing.HealAmount);
                    if (hp > 0)
                    {
                        double predicted = _threats.DamageAt(ally, ally.GridPosition);
                        bool savesAlly = predicted >= ally.CurrentHealth && predicted < ally.CurrentHealth + hp;
                        utility += hp * (Expert ? 1.25 : 1.1) + (savesAlly ? 22 : 0);
                    }
                    break;
                case StatusEffect { Status: StatusEffect.StatusType.Guard } guard when target is Unit guarded:
                    if (guarded.StatusTurns(guard.Status) == 0)
                        utility += Math.Min(guarded.MaxHealth, _threats.DamageAt(guarded, guarded.GridPosition))
                            * Math.Clamp(guard.Power, 0, 100) / 100 * 0.88;
                    break;
                case StatusEffect status when target is Unit victim && victim.Team != Team:
                    if (victim.StatusTurns(status.Status) == 0) utility += status.Status == StatusEffect.StatusType.Stun ? 9 : 5;
                    break;
                case DashEffect:
                    dash = true;
                    break;
                case BuildWallEffect when Expert:
                    if (_enemies.Any(enemy => ThreatensCore(enemy) && Distance(enemy.GridPosition, cell) <= 2
                        && Distance(cell, _ownCore.Footprint) < Distance(enemy.GridPosition, _ownCore.Footprint)))
                        utility += 14;
                    break;
            }
        }

        foreach (var (victim, dealt) in damage)
            utility += DamageValue(victim, dealt);
        var defeated = damage.Where(entry => entry.Value >= entry.Key.CurrentHealth)
            .Select(entry => entry.Key).OfType<Unit>().OrderByDescending(unit => unit.Data.AttackDamage).FirstOrDefault();
        double risk = Risk(caster, dash ? cell : caster.GridPosition, defeated);
        return utility + (currentRisk - risk) * (dash ? 0.85 : 0.45) - risk * 0.18 - ability.APCost * 1.6;

        void AddDamage(ICombatTarget victim, int raw)
        {
            if (victim == null || victim.Team == Team || !victim.CanReceiveDamage(DamageSource.Ability)) return;
            int dealt = EstimateDamage(victim, caster.ModifyOutgoingDamage(raw, victim));
            damage[victim] = damage.GetValueOrDefault(victim) + dealt;
        }
    }

    private double DamageValue(ICombatTarget target, int damage)
    {
        if (damage <= 0) return 0;
        bool lethal = damage >= target.CurrentHealth;
        double useful = Math.Min(damage, target.CurrentHealth);
        if (target is Building { IsMainBuilding: true }) return useful * 1.05 + (lethal ? 120 : 17);
        int destroyedValue = target is Unit defeated ? defeated.Data.GoldCost : 20;
        double value = useful * 0.73 + (lethal ? destroyedValue : 0);
        if (target is Unit unit && ThreatensCore(unit)) value += useful * 0.4 + (lethal ? 19 : 6);
        return value;
    }

    private static int EstimateDamage(ICombatTarget target, int raw) => target switch
    {
        Unit unit => unit.EstimateIncomingDamage(raw),
        Building building => Mathf.CeilToInt(raw * (100 - Mathf.Clamp(building.Data.DamageReductionPercent, 0, 100)) / 100f),
        _ => raw
    };

    private bool ThreatensCore(Unit enemy)
    {
        if (_ownCore == null) return false;
        if (!Expert) return Distance(enemy.GridPosition, _ownCore.Footprint) <= 4;

        var footprint = _ownCore.Footprint;
        return enemy.Data.AttackPattern.Any(offset =>
            (long)Distance(enemy.GridPosition + offset, footprint) * enemy.Data.MoveAPCostPerCell
            + enemy.Data.AttackAPCost <= _grid.TurnManager.APPerTurn);
    }

    private double Risk(Unit unit, Vector2I cell, Unit defeated = null)
    {
        var (damage, lethal) = _threats.ThreatAt(cell, unit, defeated);
        double exposure = Math.Min(1.7, damage / Math.Max(1, unit.CurrentHealth));
        return RiskWeight * (Math.Min(damage, unit.MaxHealth * 1.35) * 0.27 + Math.Max(0, exposure - 0.48) * 29)
            + (lethal ? unit.Data.GoldCost : 0);
    }

    private double PositionValue(Unit unit, Vector2I cell)
    {
        int neighbor = _allies.Where(ally => ally != unit)
            .Select(ally => Distance(cell, ally.GridPosition)).DefaultIfEmpty(3).Min();
        bool support = IsHealer(unit.Data);
        double formation = -Math.Max(0, neighbor - 3) * (support ? 3 : 1.4);
        if (support && neighbor == 1) formation -= 2;
        return formation;
    }

    private Dictionary<Vector2I, int> DistancesToPattern(Unit unit, Rect2I target, IEnumerable<Vector2I> pattern)
    {
        var distances = new Dictionary<Vector2I, int>();
        var queue = new Queue<Vector2I>();
        foreach (var tile in Grid.GetCellsInArea(target))
        foreach (var offset in pattern)
        {
            var from = tile - offset;
            if (!_grid.IsInsideBoard(from) || target.HasPoint(from)
                || from != unit.GridPosition && _grid.IsCellOccupied(from)
                || !_grid.HasClearTargetLine(unit, from, tile)) continue;
            if (distances.TryAdd(from, 0)) queue.Enqueue(from);
        }

        while (queue.TryDequeue(out var cell))
        foreach (var neighbor in _grid.GetCellsInPattern(cell, MovementController.NeighborOffsets))
        {
            if (neighbor != unit.GridPosition && !_movement.CanTraverse(unit, neighbor)) continue;
            if (distances.TryAdd(neighbor, distances[cell] + 1)) queue.Enqueue(neighbor);
        }
        return distances;
    }

    private static bool IsHealer(UnitData data) =>
        data.Abilities.Any(ability => ability.Effects.Any(effect => effect is HealEffect));

    private static Unit DefeatedBy(Strike strike) => strike != null && strike.Damage >= strike.Target.CurrentHealth
        ? strike.Target as Unit : null;

    private static Rect2I Footprint(ICombatTarget target) => target is Building building ? building.Footprint
        : new Rect2I(((Unit)target).GridPosition, Vector2I.One);

    private static int Distance(Vector2I a, Vector2I b) => Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y);

    private static int Distance(Vector2I cell, Rect2I area) => Distance(cell,
        new Vector2I(Math.Clamp(cell.X, area.Position.X, area.End.X - 1), Math.Clamp(cell.Y, area.Position.Y, area.End.Y - 1)));
}
