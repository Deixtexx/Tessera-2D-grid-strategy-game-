using Godot;

public partial class BattleResultUI : PanelContainer
{
    private Label _result;
    private Button _restart;

    public override void _Ready()
    {
        _result = GetNode<Label>("Margin/Content/Result");
        _restart = GetNode<Button>("Margin/Content/Restart");
        _restart.Pressed += RestartBattle;
    }

    public void ShowResult(UnitData.Faction? winner)
    {
        _result.Text = winner switch
        {
            UnitData.Faction.Player => "Победили синие",
            UnitData.Faction.Enemy => "Победили красные",
            _ => "Ничья"
        };
        Show();
        _restart.GrabFocus();
    }

    private void RestartBattle()
    {
        Error result = GetTree().ReloadCurrentScene();
        if (result != Error.Ok)
            GD.PushError($"Не удалось перезапустить бой: {result}");
    }
}
