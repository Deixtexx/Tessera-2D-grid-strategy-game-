using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

// Estimates a reply with the opponent's next AP budget and the current board's paths.
internal sealed class BotThreatMap
{
    private readonly record struct AttackLine(Unit Unit, Vector2I From, Vector2I Aim,
        int Damage, int Hits, double Weight, bool Area);

    private readonly Grid _grid;
    private readonly Dictionary<Vector2I, List<AttackLine>> _attacks = new();

    public BotThreatMap(Grid grid, MovementController movement, IEnumerable<Unit> enemies, BotDifficulty difficulty)
    {
        _grid = grid;
        foreach (var enemy in enemies.Where(unit => unit.StatusTurns(StatusEffect.StatusType.Stun) <= 1))
        {
            AddAttacks(enemy, enemy.GridPosition, grid.TurnManager.APPerTurn, 1, difficulty);
            if (difficulty == BotDifficulty.Easy) continue;

            foreach (var (cell, cost) in movement.GetReachableCosts(enemy))
                if (cost < grid.TurnManager.APPerTurn)
                    AddAttacks(enemy, cell, grid.TurnManager.APPerTurn - cost,
                        difficulty == BotDifficulty.Expert ? 0.9 : 0.7, difficulty);
        }
    }

    private void AddAttacks(Unit enemy, Vector2I from, int ap, double weight, BotDifficulty difficulty)
    {
        int hits = Math.Min(3, ap / Math.Max(1, enemy.Data.AttackAPCost));
        if (hits > 0)
        {
            foreach (var cell in _grid.GetCellsInPattern(from, enemy.Data.AttackPattern))
                Add(cell, new AttackLine(enemy, from, cell, enemy.Data.AttackDamage, hits, weight, false));
        }

        if (difficulty != BotDifficulty.Expert) return;
        foreach (var ability in enemy.Data.Abilities)
        {
            if (ability.APCost > ap || enemy.GetRemainingCooldown(ability) > 1
                || ability.Target is not (AbilityTargetType.Enemy or AbilityTargetType.AnyCell)) continue;

            foreach (var aim in _grid.GetCellsInPattern(from, ability.TargetingPattern))
            foreach (var effect in ability.Effects)
            {
                if (effect is DamageEffect damage)
                    Add(aim, new AttackLine(enemy, from, aim, damage.Damage, 1, weight, false));
                else if (effect is SplashDamageEffect splash)
                {
                    bool area = splash.SplashOffsets.Distinct().Skip(1).Any();
                    foreach (var cell in _grid.GetCellsInPattern(aim, splash.SplashOffsets))
                        Add(cell, new AttackLine(enemy, from, aim, splash.Damage, 1, weight, area));
                }
            }
        }
    }

    private void Add(Vector2I cell, AttackLine attack)
    {
        if (!_attacks.TryGetValue(cell, out var attacks))
            _attacks.Add(cell, attacks = new List<AttackLine>());
        attacks.Add(attack);
    }

    public double DamageAt(Unit victim, Vector2I cell, Unit defeated = null) =>
        ThreatAt(cell, victim, defeated).Damage;

    public double DamageAt(Vector2I cell) => ThreatAt(cell, null, null).Damage;

    public (double Damage, bool Lethal) ThreatAt(Vector2I cell, Unit victim, Unit defeated)
    {
        if (!_attacks.TryGetValue(cell, out var attacks)) return (0, false);
        var strongest = new Dictionary<Unit, double>();
        bool lethal = false;

        foreach (var attack in attacks)
        {
            if (attack.Unit == defeated || attack.From == cell) continue;
            int damage = victim?.EstimateIncomingDamage(attack.Damage) ?? attack.Damage;
            int total = damage * attack.Hits;
            double threat = total * attack.Weight;
            double previous = strongest.GetValueOrDefault(attack.Unit);
            bool kills = victim != null && total >= victim.CurrentHealth;
            if (threat <= previous && (!kills || lethal)) continue;
            if (!attack.Area && !_grid.HasClearTargetLine(attack.Unit, attack.From, attack.Aim, OccupantAt))
                continue;
            lethal |= kills;
            strongest[attack.Unit] = Math.Max(previous, threat);
        }

        // Several enemies share one AP pool. Give the best reply most of the weight.
        double peak = strongest.Values.DefaultIfEmpty().Max();
        return (peak + Math.Min(peak, strongest.Values.Sum() - peak) * 0.35, lethal);

        ICombatTarget OccupantAt(Vector2I position)
        {
            if (position == cell && victim != null) return victim;
            var occupant = _grid.GetCombatTargetAt(position);
            return occupant == victim || occupant == defeated ? null : occupant;
        }
    }
}
