using Godot;
using System.Collections.Generic;
using System.Linq;

public class MovementController
{
    public enum MoveResult { Success, NotEnoughAP, Unreachable, CellOccupied, Stunned }

    internal static readonly Vector2I[] NeighborOffsets =
    {
        Vector2I.Up, Vector2I.Down, Vector2I.Left, Vector2I.Right
    };

    private readonly TurnManager _turnManager;
    private readonly Grid _grid;

    public MovementController(TurnManager turnManager, Grid grid)
    {
        _turnManager = turnManager;
        _grid = grid;
    }

    public Dictionary<Vector2I, int> GetReachableCosts(Unit unit)
    {
        Vector2I start = unit.GridPosition;
        var costs = new Dictionary<Vector2I, int> { [start] = 0 };
        var queue = new PriorityQueue<Vector2I, int>();
        queue.Enqueue(start, 0);

        while (queue.TryDequeue(out var current, out int currentCost))
        {
            if (currentCost != costs[current]) continue;

            foreach (var direction in NeighborOffsets)
            {
                var next = current + direction;
                if (!CanTraverse(unit, next)) continue;

                int stepCost = GetStepCost(unit.Data, next);
                if (stepCost < 0) continue;

                int newCost = currentCost + stepCost;
                if (costs.TryGetValue(next, out int knownCost) && knownCost <= newCost) continue;

                costs[next] = newCost;
                queue.Enqueue(next, newCost);
            }
        }

        costs.Remove(start);
        if (unit.Data.Movement == UnitData.MovementType.Flying)
        {
            foreach (var barrier in costs.Keys.Where(_grid.IsFlyoverBarrier).ToArray())
                costs.Remove(barrier);
        }
        return costs;
    }

    internal bool CanTraverse(Unit unit, Vector2I cell) =>
        _grid.IsInsideBoard(cell) && (!_grid.IsCellOccupied(cell)
            || unit.Data.Movement == UnitData.MovementType.Flying && _grid.IsFlyoverBarrier(cell));

    public MoveResult TryMove(Unit unit, Vector2I targetCell, IReadOnlyDictionary<Vector2I, int> costs)
    {
        if (unit == null || costs == null) return MoveResult.Unreachable;
        if (unit.IsStunned()) return MoveResult.Stunned;
        if (_grid.IsCellOccupied(targetCell)) return MoveResult.CellOccupied;
        if (!costs.TryGetValue(targetCell, out int apCost)) return MoveResult.Unreachable;
        if (!_turnManager.TrySpendAP(apCost)) return MoveResult.NotEnoughAP;

        unit.MoveTo(targetCell, _grid.CellCenterGlobal(targetCell));
        if (!_grid.IsMatchAuthority)
            GameAudio.Play(unit.Data.Movement == UnitData.MovementType.Flying
                ? GameAudio.Effect.Glide : GameAudio.Effect.Move);
        return MoveResult.Success;
    }

    internal int GetStepCost(UnitData unit, Vector2I cell) => GetTileCost(cell, unit.Movement) * unit.MoveAPCostPerCell;

    private int GetTileCost(Vector2I cell, UnitData.MovementType movement)
    {
        if (movement == UnitData.MovementType.Flying) return 1;
        var tileData = _grid.GetCellTileData(cell);
        if (tileData == null) return 1;
        int cost = (int)tileData.GetCustomData("move_cost");
        return cost <= 0 ? 1 : cost;
    }
}
