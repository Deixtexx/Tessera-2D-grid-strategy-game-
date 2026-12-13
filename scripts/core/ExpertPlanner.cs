using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

internal sealed class ExpertPlanner
{
    private const int BeamWidth = 7;
    private const int Depth = 4;
    private const int Finalists = 8;
    private const double SearchGoldWeight = 0.65;
    private const double GoldWeight = 1.2;
    private const double ReplyWeight = 0.92;
    private const int Red = (int)UnitData.Faction.Enemy;
    private const int Blue = (int)UnitData.Faction.Player;

    private sealed record Plan(ExpertPosition.State State, ExpertPosition.Order[] Orders, double Score);
    private readonly record struct ReplyRisk(double Penalty, int GoldLost, int CoreDamage);
    internal sealed record Decision(Unit Unit, Vector2I Cell, ExpertPosition.Action Action, AbilityData Ability);
    private readonly Grid _grid;
    private readonly MovementController _movement;
    private readonly HashSet<(Unit Unit, Vector2I Cell)> _visited = new();
    private ExpertPosition _board;
    private int[] _ours;
    private int[] _theirs;
    private Dictionary<int, int[]> _siegeRoutes;
    private bool _defending;

    public ExpertPlanner(Grid grid, MovementController movement)
    {
        _grid = grid;
        _movement = movement;
    }

    public void RecordAction(Unit unit, Vector2I from)
    {
        if (from != unit.GridPosition)
        {
            _visited.Add((unit, from));
            _visited.Add((unit, unit.GridPosition));
        }
        else
            _visited.RemoveWhere(entry => entry.Unit == unit);
    }

    public Decision[] Choose(IReadOnlySet<Decision> refused = null)
    {
        _board = new ExpertPosition(_grid, _movement);
        _ours = UnitIds(Red);
        _theirs = UnitIds(Blue);
        _siegeRoutes = _ours.ToDictionary(actor => actor, actor => _board.RoutesToCore(actor, _board.Cores[Blue]));
        var root = _board.Initial;
        _defending = CoreThreat(root, Red) > 0;
        var start = new Plan(root, Array.Empty<ExpertPosition.Order>(), Score(root));
        var frontier = new[] { start };
        var alternatives = new List<Plan>();
        var seen = new Dictionary<ulong, int> { [Fingerprint(root)] = root.AP };

        for (int depth = 0; depth < Depth && frontier.Length > 0; depth++)
        {
            var next = new List<Plan>();
            foreach (var plan in frontier)
            foreach (int actor in _ours)
            {
                var figure = plan.State.Figures[actor];
                if (figure.HP <= 0 || figure.Stun > 0) continue;
                foreach (var order in _board.CombatOrders(plan.State, actor).Concat(_board.Moves(plan.State, actor, plan.State.AP)))
                {
                    if (depth == 0)
                    {
                        var unit = _board.Pieces[actor].Unit;
                        if (order.Kind == ExpertPosition.Action.Move && _visited.Contains((unit, order.Cell))
                            || refused?.Contains(ToDecision(order)) == true) continue;
                    }
                    var state = _board.Apply(plan.State, order);
                    if (order.Kind == ExpertPosition.Action.Ability
                        && !HasEffect(plan.State, state, actor)) continue;
                    var orders = plan.Orders.Append(order).ToArray();
                    if (Won(state)) return orders.Select(ToDecision).ToArray();
                    Add(state, orders);

                    // A step into range has to compete with an immediate attack as a complete play.
                    if (order.Kind != ExpertPosition.Action.Move || state.AP <= 0) continue;
                    foreach (var followUp in _board.CombatOrders(state, actor))
                    {
                        var after = _board.Apply(state, followUp);
                        if (!HasEffect(state, after, actor)) continue;
                        var sequence = orders.Append(followUp).ToArray();
                        if (Won(after)) return sequence.Select(ToDecision).ToArray();
                        Add(after, sequence);
                    }
                }
            }

            var best = next.OrderByDescending(plan => plan.Score).ThenByDescending(plan => plan.State.AP)
                .DistinctBy(plan => Fingerprint(plan.State)).Take(BeamWidth).ToArray();
            alternatives.AddRange(best);
            frontier = best.Where(plan => plan.State.AP > 0).ToArray();

            void Add(ExpertPosition.State state, ExpertPosition.Order[] orders)
            {
                ulong key = Fingerprint(state);
                if (seen.TryGetValue(key, out int cheaper) && cheaper >= state.AP) return;
                seen[key] = state.AP;
                next.Add(new Plan(state, orders, Score(state) + GoldBalance(root, state) * SearchGoldWeight));
            }
        }

        var hold = Reply(root);
        Plan winner = null;
        double bestScore = start.Score - hold.Penalty - hold.GoldLost * GoldWeight;
        // Score actual reply lanes on the shortlist rather than treating every possible enemy shot as certain.
        var finalists = alternatives.OrderByDescending(plan => plan.Score)
            .DistinctBy(plan => Fingerprint(plan.State))
            .GroupBy(plan => plan.Orders[0]).Take(Finalists).SelectMany(group => group.Take(2))
            .Select(plan => (Plan: plan, Reply: Reply(plan.State), Gold: GoldBalance(root, plan.State))).ToArray();
        // Holding can already cost a unit. Compare the trade with that loss and with safer moves.
        int bestBalance = finalists.Where(entry => entry.Reply.CoreDamage <= hold.CoreDamage)
            .Select(entry => entry.Gold - entry.Reply.GoldLost).Append(-hold.GoldLost).Max();
        foreach (var (plan, reply, gold) in finalists)
        {
            int balance = gold - reply.GoldLost;
            if (gold > 0 && balance < Math.Min(0, bestBalance) && reply.CoreDamage >= hold.CoreDamage)
                continue;

            double value = plan.Score - gold * SearchGoldWeight - reply.Penalty + balance * GoldWeight;
            if (value <= bestScore + 0.05) continue;
            bestScore = value;
            winner = plan;
        }

        return winner == null ? Array.Empty<Decision>() : winner.Orders.Select(ToDecision).ToArray();
    }

    private bool Won(ExpertPosition.State state) => state.Figures[_board.Cores[Blue]].HP == 0;

    private int GoldBalance(ExpertPosition.State before, ExpertPosition.State after) =>
        GoldLost(before, after, _theirs) - GoldLost(before, after, _ours);

    private int GoldLost(ExpertPosition.State before, ExpertPosition.State after, int[] units)
    {
        int gold = 0;
        foreach (int id in units)
            if (before.Figures[id].HP > 0 && after.Figures[id].HP <= 0)
                gold += _board.Pieces[id].Unit.Data.GoldCost;
        return gold;
    }

    private static bool HasEffect(ExpertPosition.State previous, ExpertPosition.State next, int actor)
    {
        for (int id = 0; id < previous.Figures.Length; id++)
        {
            var before = previous.Figures[id];
            var after = next.Figures[id];
            if (id == actor) after.Used = before.Used;
            if (before != after) return true;
        }
        return false;
    }

    private Decision ToDecision(ExpertPosition.Order order)
    {
        var piece = _board.Pieces[order.Actor];
        return new Decision(piece.Unit, order.Cell, order.Kind,
            order.Kind == ExpertPosition.Action.Ability ? piece.Abilities[order.Slot].Data : null);
    }

    private int[] UnitIds(int side) => Enumerable.Range(0, _board.Pieces.Length)
        .Where(id => _board.Pieces[id].Unit != null && _board.Pieces[id].Side == side).ToArray();

    private double Score(ExpertPosition.State state)
    {
        double value = Material(state);
        int targetCore = _board.Cores[Blue];
        int ownCore = _board.Cores[Red];
        foreach (int actor in _ours)
        {
            var piece = _board.Pieces[actor];
            var figure = state.Figures[actor];
            if (figure.HP <= 0) continue;
            double health = Math.Sqrt((double)figure.HP / piece.Target.MaxHealth);
            int movePrice = Math.Max(1, piece.Unit.Data.MoveAPCostPerCell);
            int distance = _board.DistanceToAttack(actor, figure.Cell, targetCore, state);
            int route = _board.RouteCost(_siegeRoutes[actor], figure.Cell);
            if (route == int.MaxValue) route = distance * movePrice + 6;
            double siege = 23.0 / (1 + route * 0.13) - route * 0.22;
            double engagement = double.NegativeInfinity;
            double exposed = 0;
            foreach (int enemy in _theirs)
            {
                if (state.Figures[enemy].HP <= 0) continue;
                bool dangerous = ThreatensCore(state, enemy, ownCore);
                int reach = _board.DistanceToAttack(actor, figure.Cell, enemy, state, includeAbilities: true);
                double interest = (dangerous ? 29 : 14) - Math.Min(29, reach * (2 + movePrice * 0.55));
                if (reach == 0 && _board.CanShoot(state, actor, figure.Cell, enemy)) interest += 4;
                engagement = Math.Max(engagement, interest);
                exposed = Math.Max(exposed, Exposure(state, actor, enemy));
            }

            double support = 0;
            if (piece.Abilities.Any(ability => ability.Data.Effects.Any(effect => effect is HealEffect)))
            {
                support = _ours.Where(id => id != actor && state.Figures[id].HP > 0)
                    .Select(id => Math.Max(0, 7 - Taxicab(figure.Cell, state.Figures[id].Cell))
                        * (state.Figures[id].HP < _board.Pieces[id].Target.MaxHealth ? 2.4 : 1.2))
                    .DefaultIfEmpty().Max();
                siege *= 0.3;
                engagement *= 0.35;
            }

            double objective = siege * (_defending ? 0.62 : 1);
            value += (Math.Max(objective, engagement) + objective * 0.30) * health + support - exposed;
        }

        return value - CoreThreat(state, Red) * 0.55;
    }

    private double Exposure(ExpertPosition.State state, int target, int enemy)
    {
        var attacker = _board.Pieces[enemy].Unit.Data;
        var from = state.Figures[enemy].Cell;
        int distance = _board.DistanceToAttack(enemy, from, target, state);
        if (state.Figures[enemy].Stun > 1 || attacker.AttackAPCost <= 0) return 0;
        int attacks = (_grid.TurnManager.APPerTurn - distance * attacker.MoveAPCostPerCell) / attacker.AttackAPCost;
        if (attacks <= 0) return 0;
        int hp = state.Figures[target].HP;
        int potential = _board.Damage(state, target, attacker.AttackDamage) * attacks;
        bool straightShot = distance == 0 && _board.CanShoot(state, enemy, from, target);
        return (Math.Min(hp, potential) * 0.29 + (potential >= hp ? 15 : 0)) * (straightShot ? 1 : 0.55);
    }

    private double Material(ExpertPosition.State state)
    {
        double value = 0;
        for (int id = 0; id < _board.Pieces.Length; id++)
        {
            var piece = _board.Pieces[id];
            var figure = state.Figures[id];
            double strength = piece.Building?.IsMainBuilding == true ? figure.HP * (piece.Side == Red ? 2.2 : 1.8)
                : piece.Unit == null ? figure.HP * 0.38
                : figure.HP > 0
                    ? 18 + figure.HP * 0.68 + piece.Unit.Data.AttackDamage * 0.38
                        - (figure.Stun > 1 ? 18 : 0) - figure.Poison * 0.9
                    : 0;
            value += piece.Side == Red ? strength : -strength;
        }
        return value;
    }

    private double CoreThreat(ExpertPosition.State state, int side)
    {
        int core = _board.Cores[side];
        double biggest = 0;
        double total = 0;
        foreach (int actor in side == Red ? _theirs : _ours)
        {
            if (state.Figures[actor].HP <= 0 || !ThreatensCore(state, actor, core)) continue;
            var unit = _board.Pieces[actor].Unit.Data;
            int distance = _board.DistanceToAttack(actor, state.Figures[actor].Cell, core, state);
            int hits = (_grid.TurnManager.APPerTurn - distance * unit.MoveAPCostPerCell) / Math.Max(1, unit.AttackAPCost);
            double potential = unit.AttackDamage * Math.Min(2, hits);
            biggest = Math.Max(biggest, potential);
            total += potential;
        }
        return biggest + (total - biggest) * 0.47;
    }

    private bool ThreatensCore(ExpertPosition.State state, int attacker, int core)
    {
        var unit = _board.Pieces[attacker].Unit;
        var figure = state.Figures[attacker];
        if (figure.Stun > 1) return false;
        int distance = _board.DistanceToAttack(attacker, figure.Cell, core, state);
        return (long)distance * unit.Data.MoveAPCostPerCell + unit.Data.AttackAPCost <= _grid.TurnManager.APPerTurn;
    }

    private ReplyRisk Reply(ExpertPosition.State state)
    {
        double worst = 0;
        int goldLost = 0;
        int coreDamage = 0;
        double material = Material(state);
        int ownCore = _board.Cores[Red];
        var visibleLosses = new double[state.Figures.Length];
        foreach (int actor in _theirs)
        {
            var figure = state.Figures[actor];
            if (figure.HP <= 0 || figure.Stun > 1) continue;
            var unit = _board.Pieces[actor].Unit;
            int ap = _grid.TurnManager.APPerTurn;
            var spells = _board.Pieces[actor].Abilities.Where(ability => ability.AvailableNext
                && ability.Data.Effects.Any(effect => effect is DamageEffect or SplashDamageEffect)).ToArray();
            int minimum = spells.Select(ability => ability.Data.APCost).Append(unit.Data.AttackAPCost).Min();
            var reply = state with { AP = ap };
            Examine(reply);
            foreach (var move in _board.Moves(state, actor, ap - Math.Max(1, minimum)))
                Examine(_board.Apply(reply, move));

            void Examine(ExpertPosition.State replyState)
            {
                var from = replyState.Figures[actor].Cell;
                int hits = replyState.AP / Math.Max(1, unit.Data.AttackAPCost);
                if (hits > 0)
                {
                    Consider(ownCore);
                    foreach (int victim in _ours) Consider(victim);
                }

                if (spells.Any(ability => ability.Data.APCost <= replyState.AP)
                    && _ours.Any(id => state.Figures[id].HP > 0 && Taxicab(from, state.Figures[id].Cell) <= 6))
                {
                    foreach (var cast in _board.CombatOrders(replyState, actor, nextTurn: true))
                    {
                        if (cast.Kind != ExpertPosition.Action.Ability
                            || !spells.Contains(_board.Pieces[actor].Abilities[cast.Slot])) continue;
                        var result = _board.Apply(replyState, cast);
                        ConsiderReply(material - Material(result), GoldLost(state, result, _ours));
                    }
                }

                void Consider(int target)
                {
                    int hp = state.Figures[target].HP;
                    if (hp <= 0 || _board.DistanceToAttack(actor, from, target, state) != 0
                        || !_board.CanShoot(state, actor, from, target)) return;
                    int damage = _board.Damage(state, target, unit.Data.AttackDamage) * hits;
                    bool hitsCore = target == ownCore;
                    if (hitsCore) coreDamage = Math.Max(coreDamage, Math.Min(damage, hp));
                    double loss = hitsCore ? Math.Min(damage, hp) * 1.85 + (damage >= hp ? 620 : 0)
                        : Math.Min(damage, hp) * 0.58 + (damage >= hp ? 22 : 0);
                    ConsiderReply(loss, !hitsCore && damage >= hp ? _board.Pieces[target].Unit.Data.GoldCost : 0);
                    visibleLosses[target] = Math.Max(visibleLosses[target], loss);
                }
            }
        }
        double exposure = Math.Min(90, visibleLosses.Sum() - visibleLosses.Max());
        return new ReplyRisk(worst * ReplyWeight + exposure * 0.26, goldLost, coreDamage);

        void ConsiderReply(double loss, int gold)
        {
            if (loss * ReplyWeight + gold * GoldWeight <= worst * ReplyWeight + goldLost * GoldWeight) return;
            worst = loss;
            goldLost = gold;
        }
    }

    private static int Taxicab(Vector2I first, Vector2I second) =>
        Math.Abs(first.X - second.X) + Math.Abs(first.Y - second.Y);

    private static ulong Fingerprint(ExpertPosition.State state)
    {
        ulong hash = 14695981039346656037UL;
        foreach (var figure in state.Figures)
        {
            Mix(figure.Cell.X);
            Mix(figure.Cell.Y);
            Mix(figure.HP);
            Mix(figure.Guard);
            Mix(figure.Stun);
            Mix(figure.Used);
        }
        return hash;

        void Mix(int value) => hash = unchecked((hash ^ (uint)value) * 1099511628211UL);
    }
}
