using Godot;

public class TurnController
{
    private const ulong EndTurnConfirmWindowMs = 2000;

    private readonly UnitManager _unitManager;
    private readonly TurnManager _turnManager;
    private ulong? _endTurnRequestedAt;

    public TurnController(UnitManager unitManager, TurnManager turnManager)
    {
        _unitManager = unitManager;
        _turnManager = turnManager;
    }

    public bool ConfirmEndTurn()
    {
        ulong now = Time.GetTicksMsec();
        bool confirmed = _endTurnRequestedAt.HasValue
            && now - _endTurnRequestedAt.Value <= EndTurnConfirmWindowMs;

        if (_turnManager.CurrentAP > 0 && !confirmed)
        {
            _endTurnRequestedAt = now;
            return false;
        }

        CancelPending();
        return true;
    }

    internal void EndTurn()
    {
        CancelPending();
        var startingTeam = _turnManager.NextTeam;
        foreach (var unit in _unitManager.GetAllUnits())
        {
            unit.OnTurnStart();
            unit.TickStatuses(startingTeam);
        }

        _turnManager.EndTurn();
        _unitManager.UpdateTeamFrames(startingTeam);
    }

    public void CancelPending() => _endTurnRequestedAt = null;
}
