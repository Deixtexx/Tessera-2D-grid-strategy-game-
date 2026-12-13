using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

// The search uses disposable copies of HP, AP and occupancy. The live controllers still execute every order.
internal sealed class ExpertPosition
{
    internal enum Action { Move, Attack, Ability }
    internal readonly record struct Order(int Actor, Vector2I Cell, Action Kind, int Cost, int Slot = 0);
    internal record struct Figure(Vector2I Cell, int HP, int Guard, int Stun, int Poison, int Used);
    internal sealed record State(Figure[] Figures, int[] Occupancy, int AP);
    internal sealed record Piece(ICombatTarget Target, Unit Unit, Building Building, Vector2I Size,
        int Side, int[] TerrainCosts, int[,] AttackDistance, int[,] CombatDistance, Ability[] Abilities);
    internal sealed record Ability(AbilityData Data, bool Available, bool AvailableNext, bool Area, bool Dash);

    private readonly Rect2I _bounds;
    private readonly int _width;
    private readonly int _height;
    public Piece[] Pieces { get; }
    public int[] Cores { get; } = { -1, -1 };
    public State Initial { get; }

    public ExpertPosition(Grid grid, MovementController movement)
    {
        _bounds = grid.BoardBounds;
        _width = _bounds.Size.X;
        _height = _bounds.Size.Y;
        var tiles = Grid.GetCellsInArea(_bounds).ToArray();
        Pieces = grid.UnitManager.GetAllUnits().Cast<ICombatTarget>()
            .Concat(grid.Buildings.GetPlacedBuildings()).Select(CreatePiece).ToArray();

        var figures = new Figure[Pieces.Length];
        var occupancy = new int[_width * _height];
        Array.Fill(occupancy, -1);
        for (int id = 0; id < Pieces.Length; id++)
        {
            var piece = Pieces[id];
            if (piece.Building?.IsMainBuilding == true) Cores[piece.Side] = id;
            var cell = piece.Unit?.GridPosition ?? piece.Building.Footprint.Position;
            figures[id] = new Figure(cell, piece.Target.CurrentHealth,
                piece.Unit?.StatusPower(StatusEffect.StatusType.Guard) ?? 0,
                piece.Unit?.StatusTurns(StatusEffect.StatusType.Stun) ?? 0,
                piece.Unit?.StatusPower(StatusEffect.StatusType.Poison) ?? 0, 0);
            foreach (var tile in Grid.GetCellsInArea(new Rect2I(cell, piece.Size)))
                occupancy[Index(tile)] = id;
        }
        Initial = new State(figures, occupancy, grid.TurnManager.CurrentAP);

        Piece CreatePiece(ICombatTarget target)
        {
            var unit = target as Unit;
            var building = target as Building;
            var attack = unit?.Data.AttackPattern.ToArray();
            var combat = attack?.Concat(AbilityOffsets(unit)).Distinct().ToArray();
            return new Piece(target, unit, building, building?.Footprint.Size ?? Vector2I.One, (int)target.Team,
                unit == null ? null : tiles.Select(cell => movement.GetStepCost(unit.Data, cell)).ToArray(),
                unit == null ? null : BuildAttackDistances(attack),
                unit == null ? null : BuildAttackDistances(combat),
                unit?.Data.Abilities.Select(ability => new Ability(ability, unit.GetRemainingCooldown(ability) == 0,
                    unit.GetRemainingCooldown(ability) <= 1,
                    AbilityController.HasAreaEffect(ability), ability.Effects.Any(effect => effect is DashEffect))).ToArray());
        }
    }

    private static IEnumerable<Vector2I> AbilityOffsets(Unit unit)
    {
        foreach (var ability in unit.Data.Abilities)
        {
            if (unit.GetRemainingCooldown(ability) > 1) continue;
            foreach (var cell in ability.TargetingPattern)
            foreach (var effect in ability.Effects)
            {
                if (effect is DamageEffect) yield return cell;
                if (effect is SplashDamageEffect splash)
                    foreach (var offset in splash.SplashOffsets) yield return cell + offset;
            }
        }
    }

    private int[,] BuildAttackDistances(IEnumerable<Vector2I> pattern)
    {
        var ranges = new int[_width * 2 - 1, _height * 2 - 1];
        for (int x = 1 - _width; x < _width; x++)
        for (int y = 1 - _height; y < _height; y++)
        {
            int best = 128;
            foreach (var offset in pattern)
                best = Math.Min(best, Math.Abs(x - offset.X) + Math.Abs(y - offset.Y));
            ranges[x + _width - 1, y + _height - 1] = best;
        }
        return ranges;
    }

    public int DistanceToAttack(int attacker, Vector2I from, int target, State state, bool includeAbilities = false)
    {
        var ranges = includeAbilities ? Pieces[attacker].CombatDistance : Pieces[attacker].AttackDistance;
        var offset = state.Figures[target].Cell - from;
        var size = Pieces[target].Size;
        int distance = 128;
        for (int y = 0; y < size.Y; y++)
        for (int x = 0; x < size.X; x++)
            distance = Math.Min(distance, ranges[offset.X + x + _width - 1, offset.Y + y + _height - 1]);
        return distance;
    }

    public int[] RoutesToCore(int actor, int core)
    {
        var target = Initial.Figures[core].Cell;
        var size = Pieces[core].Size;
        var piece = Pieces[actor];
        bool flies = piece.Unit.Data.Movement == UnitData.MovementType.Flying;
        var distances = new int[_width * _height];
        Array.Fill(distances, int.MaxValue);
        var queue = new PriorityQueue<Vector2I, int>();
        foreach (var tile in Grid.GetCellsInArea(new Rect2I(target, size)))
        foreach (var offset in piece.Unit.Data.AttackPattern)
        {
            var origin = tile - offset;
            if (!_bounds.HasPoint(origin) || IsBuilding(origin) || distances[Index(origin)] == 0) continue;
            if (!Grid.TraceClearLine(origin, tile, cell => IsBuilding(cell) && At(Initial, cell) != core)) continue;
            distances[Index(origin)] = 0;
            queue.Enqueue(origin, 0);
        }

        while (queue.TryDequeue(out var cell, out int cost))
        {
            int step = piece.TerrainCosts[Index(cell)];
            if (cost != distances[Index(cell)] || step < 0) continue;
            foreach (var offset in MovementController.NeighborOffsets)
            {
                var previous = cell + offset;
                if (!_bounds.HasPoint(previous) || IsBuilding(previous) && !(flies && Flyover(Initial, previous))) continue;
                int index = Index(previous);
                if (distances[index] <= cost + step) continue;
                distances[index] = cost + step;
                queue.Enqueue(previous, cost + step);
            }
        }
        return distances;

        bool IsBuilding(Vector2I cell)
        {
            int id = At(Initial, cell);
            return id >= 0 && Pieces[id].Building != null;
        }
    }

    public int RouteCost(int[] route, Vector2I from) => route[Index(from)];

    private int Index(Vector2I cell) => cell.Y * _width + cell.X;
    private int At(State state, Vector2I cell) => _bounds.HasPoint(cell) ? state.Occupancy[Index(cell)] : -1;
    private bool Flyover(State state, Vector2I cell)
    {
        int id = At(state, cell);
        return id >= 0 && Pieces[id].Building?.Data.CanFlyOver == true;
    }

    public bool CanShoot(State state, int actor, Vector2I from, int target)
    {
        var footprint = new Rect2I(state.Figures[target].Cell, Pieces[target].Size);
        foreach (var offset in Pieces[actor].Unit.Data.AttackPattern)
        {
            var cell = from + offset;
            if (footprint.HasPoint(cell) && ClearLine(state, actor, from, cell))
                return true;
        }
        return false;
    }

    private bool ClearLine(State state, int actor, Vector2I from, Vector2I cell)
    {
        int target = At(state, cell);
        return Grid.TraceClearLine(from, cell, position =>
        {
            int occupant = At(state, position);
            return occupant >= 0 && occupant != target && occupant != actor
                && (Pieces[occupant].Building != null || Pieces[occupant].Side != Pieces[actor].Side);
        });
    }

    public IEnumerable<Order> Moves(State state, int actor, int budget)
    {
        var unit = Pieces[actor];
        var origin = state.Figures[actor].Cell;
        var frontier = new PriorityQueue<Vector2I, int>();
        var distances = new int[state.Occupancy.Length];
        Array.Fill(distances, int.MaxValue);
        frontier.Enqueue(origin, 0);
        distances[Index(origin)] = 0;
        bool flies = unit.Unit.Data.Movement == UnitData.MovementType.Flying;

        while (frontier.TryDequeue(out var cell, out int cost))
        {
            if (cost != distances[Index(cell)]) continue;
            if (cell != origin && At(state, cell) < 0)
                yield return new Order(actor, cell, Action.Move, cost);

            foreach (var step in MovementController.NeighborOffsets)
            {
                var next = cell + step;
                if (!_bounds.HasPoint(next) || At(state, next) >= 0 && !(flies && Flyover(state, next)))
                    continue;
                int index = Index(next);
                int price = unit.TerrainCosts[index];
                int nextCost = cost + price;
                if (price < 0 || nextCost > budget || nextCost >= distances[index]) continue;
                distances[index] = nextCost;
                frontier.Enqueue(next, nextCost);
            }
        }
    }

    public IEnumerable<Order> CombatOrders(State state, int actor, bool nextTurn = false)
    {
        var piece = Pieces[actor];
        var figure = state.Figures[actor];
        var unit = piece.Unit;
        if (unit.Data.AttackAPCost <= state.AP)
        {
            var targets = new HashSet<int>();
            foreach (var offset in unit.Data.AttackPattern)
            {
                var cell = figure.Cell + offset;
                int target = At(state, cell);
                if (target >= 0 && Pieces[target].Side != piece.Side
                    && ClearLine(state, actor, figure.Cell, cell) && targets.Add(target))
                    yield return new Order(actor, cell, Action.Attack, unit.Data.AttackAPCost);
            }
        }

        for (int slot = 0; slot < piece.Abilities.Length && slot < 32; slot++)
        {
            var ability = piece.Abilities[slot];
            if (!(nextTurn ? ability.AvailableNext : ability.Available) || (figure.Used & 1 << slot) != 0 || ability.Data.APCost > state.AP
                || ability.Data.Effects.Any(effect => effect is BuildWallEffect)) continue;

            foreach (var offset in ability.Data.TargetingPattern)
            {
                var cell = figure.Cell + offset;
                if (!_bounds.HasPoint(cell)) continue;
                int target = At(state, cell);
                if (!ValidTarget(ability.Data.Target, actor, target)) continue;
                if (!ability.Area && !ClearLine(state, actor, figure.Cell, cell)) continue;
                if (ability.Dash && (target >= 0 || unit.Data.Movement != UnitData.MovementType.Flying
                    && !Grid.TraceClearLine(figure.Cell, cell, tile => Flyover(state, tile)))) continue;
                yield return new Order(actor, cell, Action.Ability, ability.Data.APCost, slot);
            }
        }
    }

    private bool ValidTarget(AbilityTargetType type, int actor, int target) => type switch
    {
        AbilityTargetType.Enemy => target >= 0 && Pieces[target].Side != Pieces[actor].Side
            && Pieces[target].Building?.IsMainBuilding != true,
        AbilityTargetType.Ally => target >= 0 && Pieces[target].Unit != null && Pieces[target].Side == Pieces[actor].Side,
        AbilityTargetType.Self => target == actor,
        AbilityTargetType.AnyUnit => target >= 0 && Pieces[target].Unit != null,
        AbilityTargetType.EmptyCell => target < 0,
        AbilityTargetType.AnyCell => true,
        _ => false
    };

    public State Apply(State previous, Order order)
    {
        var state = new State((Figure[])previous.Figures.Clone(), (int[])previous.Occupancy.Clone(), previous.AP - order.Cost);
        int target = At(state, order.Cell);
        var piece = Pieces[order.Actor];
        if (order.Kind == Action.Move)
        {
            Move(state, order.Actor, order.Cell);
            return state;
        }

        int dealt;
        if (order.Kind == Action.Attack)
            dealt = Hit(state, order.Actor, target, piece.Unit.Data.AttackDamage, ability: false);
        else
        {
            var ability = piece.Abilities[order.Slot];
            if (ability.Dash) Move(state, order.Actor, order.Cell);
            if (ability.Data.CooldownTurns > 0) state.Figures[order.Actor].Used |= 1 << order.Slot;
            dealt = ApplyEffects(state, order, target, ability.Data);
        }

        foreach (var passive in piece.Unit.Data.Passives.OfType<VampirismPassive>())
            Heal(state, order.Actor, Mathf.RoundToInt(dealt * passive.LifestealPercent));
        return state;
    }

    private int ApplyEffects(State state, Order order, int target, AbilityData ability)
    {
        int damage = 0;
        foreach (var effect in ability.Effects)
        {
            switch (effect)
            {
                case DamageEffect hit when target >= 0:
                    damage += Hit(state, order.Actor, target, hit.Damage, ability: true);
                    break;
                case SplashDamageEffect splash:
                    var affected = new HashSet<int>();
                    foreach (var offset in splash.SplashOffsets)
                    {
                        int victim = At(state, order.Cell + offset);
                        if (victim >= 0 && Pieces[victim].Side != Pieces[order.Actor].Side && affected.Add(victim))
                            damage += Hit(state, order.Actor, victim, splash.Damage, ability: true);
                    }
                    break;
                case HealEffect healing when target >= 0 && Pieces[target].Unit != null:
                    Heal(state, target, healing.HealAmount);
                    break;
                case StatusEffect status when target >= 0 && Pieces[target].Unit != null && state.Figures[target].HP > 0:
                    ref var figure = ref state.Figures[target];
                    if (status.Status == StatusEffect.StatusType.Guard) figure.Guard = Math.Max(figure.Guard, status.Power);
                    if (status.Status == StatusEffect.StatusType.Stun) figure.Stun = Math.Max(figure.Stun, status.Duration);
                    if (status.Status == StatusEffect.StatusType.Poison) figure.Poison = Math.Max(figure.Poison, status.Power);
                    break;
            }
        }
        return damage;
    }

    public int Damage(State state, int target, int raw)
    {
        var piece = Pieces[target];
        return piece.Unit?.EstimateIncomingDamage(raw, state.Figures[target].Guard)
            ?? Mathf.CeilToInt(raw * (100 - Mathf.Clamp(piece.Building.Data.DamageReductionPercent, 0, 100)) / 100f);
    }

    private int Hit(State state, int attacker, int target, int raw, bool ability)
    {
        ref var defender = ref state.Figures[target];
        if (defender.HP <= 0 || ability && Pieces[target].Building?.IsMainBuilding == true) return 0;
        if (ability) raw = Pieces[attacker].Unit.ModifyOutgoingDamage(raw, Pieces[target].Target);
        int damage = Math.Min(Damage(state, target, raw), defender.HP);
        defender.HP -= damage;
        if (defender.HP <= 0)
        {
            foreach (var cell in Grid.GetCellsInArea(new Rect2I(defender.Cell, Pieces[target].Size)))
                state.Occupancy[Index(cell)] = -1;
        }
        return damage;
    }

    private void Heal(State state, int target, int amount)
    {
        if (state.Figures[target].HP > 0)
            state.Figures[target].HP = Math.Min(Pieces[target].Target.MaxHealth, state.Figures[target].HP + amount);
    }

    private void Move(State state, int actor, Vector2I cell)
    {
        state.Occupancy[Index(state.Figures[actor].Cell)] = -1;
        state.Figures[actor].Cell = cell;
        state.Occupancy[Index(cell)] = actor;
    }
}
