using System;
using Godot;

public partial class TurnManager : Node
{
    [Export] public int APPerTurn { get; set; } = 10;

    [Export(PropertyHint.Range, "0,1000,1,or_greater")]
    public int StartingGold { get; set; } = 100;
    [Export(PropertyHint.Range, "0,1000,1,or_greater")]
    public int GoldPerTurn { get; set; } = 25;

    private readonly int[] _gold = new int[2];

    public UnitData.Faction CurrentTeam { get; private set; } = UnitData.Faction.Player;
    public UnitData.Faction NextTeam => CurrentTeam == UnitData.Faction.Player
        ? UnitData.Faction.Enemy
        : UnitData.Faction.Player;

    public int CurrentAP { get; private set; }

    public event Action TurnChanged;
    public event Action<UnitData.Faction> TurnStarted;
    internal event Action<UnitData.Faction> PaidPurchaseCompleted;

    public override void _Ready()
    {
        Array.Fill(_gold, StartingGold);
        StartTurn();
    }

    public int GetGold(UnitData.Faction team) => _gold[(int)team];

    public bool TryPurchase(int price, Func<bool> deploy)
    {
        int teamIndex = (int)CurrentTeam;
        if (price < 0 || _gold[teamIndex] < price) return false;

        _gold[teamIndex] -= price;
        bool placed = false;
        try
        {
            placed = deploy();
        }
        finally
        {
            if (!placed) _gold[teamIndex] += price;
        }

        if (placed)
        {
            if (price > 0) PaidPurchaseCompleted?.Invoke((UnitData.Faction)teamIndex);
            TurnChanged?.Invoke();
        }
        return placed;
    }

    public bool TrySpendAP(int cost)
    {
        if (cost < 0 || CurrentAP < cost) return false;

        CurrentAP -= cost;
        GD.Print($"AP ({CurrentTeam}): {CurrentAP}/{APPerTurn}");
        TurnChanged?.Invoke();
        return true;
    }

    public void EndTurn()
    {
        CurrentTeam = NextTeam;
        StartTurn();
        GD.Print($"Ход команды: {CurrentTeam}, AP: {CurrentAP}");
        TurnChanged?.Invoke();
    }

    private void StartTurn()
    {
        CurrentAP = APPerTurn;
        _gold[(int)CurrentTeam] += GoldPerTurn;
        TurnStarted?.Invoke(CurrentTeam);
    }
}
