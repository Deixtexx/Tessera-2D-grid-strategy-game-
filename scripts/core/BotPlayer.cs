using Godot;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

public class BotPlayer
{
    private readonly Grid _grid;
    private readonly MovementController _movement;
    private readonly AttackController _attack;
    private readonly AbilityController _abilities;
    private readonly DeploymentController _deployment;
    private readonly IEnumerable<UnitData> _recruits;
    private readonly BotDifficulty _difficulty;
    private readonly AIBrain _brain;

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
        _brain = new AIBrain(grid, movement, abilities, difficulty);
    }

    private bool CanAct => GodotObject.IsInstanceValid(_grid) && _grid.BotCanAct;

    public async Task PlayTurn()
    {
        await Pause(0.35);
        if (!CanAct) return;

        bool expert = _difficulty == BotDifficulty.Expert;
        int enemies = _grid.UnitManager.GetAllUnits().Count(unit => unit.Team != AIBrain.Team);
        int rosterLimit = expert ? System.Math.Clamp(enemies + 2, 6, 9) : _difficulty == BotDifficulty.Easy ? 2 : 3;
        int recruitCount = expert ? 3 : 1;
        for (int i = 0; i < recruitCount && CountAllies() < rosterLimit; i++)
        {
            if (!TryRecruit()) break;
            await Pause(0.27);
            if (!CanAct) return;
        }

        if (expert)
        {
            await PlayExpertTurn();
            return;
        }

        int steps = _difficulty == BotDifficulty.Easy ? 2 : 5;
        while (steps > 0 && CanAct && _grid.TurnManager.CurrentAP > 0)
        {
            var decision = _brain.Choose(steps);
            if (decision == null || !await Execute(decision)) break;
            steps--;
            if (!CanAct) break;
            await Pause(0.20);
            if (!CanAct) break;

            // A movement plan can leave AP for its chosen strike. The controller checks it again.
            if (steps > 0 && decision.Costs != null && decision.Attack is { } followUp)
            {
                if (await TryAttack(decision.Unit, followUp))
                {
                    _brain.RecordAction(decision.Unit, decision.Cell, moved: false);
                    steps--;
                    if (CanAct) await Pause(0.20);
                }
            }
        }
    }

    private async Task PlayExpertTurn()
    {
        var planner = new ExpertPlanner(_grid, _movement);
        var refused = new HashSet<ExpertPlanner.Decision>();
        int attempts = _grid.TurnManager.CurrentAP * 3 + 3;
        while (attempts > 0 && CanAct && _grid.TurnManager.CurrentAP > 0)
        {
            var plan = planner.Choose(refused);
            if (plan.Length == 0) break;

            foreach (var order in plan)
            {
                if (attempts-- <= 0 || !CanAct) return;
                var origin = order.Unit.GridPosition;
                bool applied = order.Action switch
                {
                    ExpertPosition.Action.Attack => await _attack.TryAttack(order.Unit,
                        _grid.GetCombatTargetAt(order.Cell), order.Cell) == AttackController.AttackResult.Success,
                    ExpertPosition.Action.Ability => await _abilities.TryUseAbility(order.Unit,
                        order.Ability, order.Cell) == AbilityController.AbilityResult.Success,
                    _ => _movement.TryMove(order.Unit, order.Cell, _movement.GetReachableCosts(order.Unit))
                        == MovementController.MoveResult.Success
                };
                if (!CanAct) return;
                if (!applied)
                {
                    refused.Add(order);
                    break;
                }

                planner.RecordAction(order.Unit, origin);
                refused.Clear();
                await Pause(0.13);
            }
        }
    }

    private int CountAllies() =>
        _grid.UnitManager.GetAllUnits().Count(unit => unit.Team == AIBrain.Team);

    private bool TryRecruit()
    {
        foreach (var recruit in _brain.RecruitmentOptions(_recruits))
            if (_deployment.TryRecruit(recruit.Unit, recruit.Cell) == DeploymentController.Result.Success)
                return true;
        return false;
    }

    private async Task<bool> Execute(AIBrain.Decision decision)
    {
        var unit = decision.Unit;
        var origin = unit.GridPosition;
        bool success = decision.Intent switch
        {
            AIBrain.Intent.Strike => await TryAttack(unit, decision.Attack),
            AIBrain.Intent.Cast => await _abilities.TryUseAbility(unit, decision.Ability, decision.Cell)
                == AbilityController.AbilityResult.Success,
            _ => _movement.TryMove(unit, decision.Cell, decision.Costs) == MovementController.MoveResult.Success
        };

        if (success && CanAct && GodotObject.IsInstanceValid(unit))
            _brain.RecordAction(unit, origin, origin != unit.GridPosition);
        return success;
    }

    private async Task<bool> TryAttack(Unit unit, AIBrain.Strike strike) =>
        await _attack.TryAttack(unit, strike.Target, strike.Cell) == AttackController.AttackResult.Success;

    private async Task Pause(double seconds) =>
        await _grid.ToSignal(_grid.GetTree().CreateTimer(seconds), SceneTreeTimer.SignalName.Timeout);
}
