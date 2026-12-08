using Godot;

public partial class TurnUI : Label
{
    [Export] public TurnManager TurnManager { get; set; }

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
        Text = $"Ход: {FactionStyle.GetName(TurnManager.CurrentTeam)} | AP: {TurnManager.CurrentAP}/{TurnManager.APPerTurn}";
    }
}
