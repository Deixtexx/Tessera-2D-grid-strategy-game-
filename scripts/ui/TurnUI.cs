using Godot;

public partial class TurnUI : Label
{
    [Export] public TurnManager TurnManager { get; set; }
    [Export] public Grid Grid { get; set; }
    [Export] public ProgressBar APMeter { get; set; }

    public override void _Ready()
    {
        if (TurnManager == null) return;
        TurnManager.TurnChanged += UpdateText;
        UpdateText();
    }

    public override void _ExitTree()
    {
        if (IsInstanceValid(TurnManager))
            TurnManager.TurnChanged -= UpdateText;
    }

    private void UpdateText()
    {
        AddThemeColorOverride("font_color", FactionStyle.GetColor(TurnManager.CurrentTeam));
        var side = Grid?.IsBotTurn == true ? "Бот" : FactionStyle.GetName(TurnManager.CurrentTeam);
        Text = $"{side}   ·   AP {TurnManager.CurrentAP}/{TurnManager.APPerTurn}";
        if (APMeter != null)
        {
            APMeter.MaxValue = TurnManager.APPerTurn;
            APMeter.Value = TurnManager.CurrentAP;
            APMeter.Modulate = FactionStyle.GetColor(TurnManager.CurrentTeam);
        }
    }
}
