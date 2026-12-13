using Godot;
using System;
using System.Collections.Generic;

public partial class DeploymentUI : PanelContainer
{
    [Export] public Grid Grid { get; set; }
    [Export] public Godot.Collections.Array<UnitData> Recruits { get; set; } = new();
    [Export] public Godot.Collections.Array<BuildingData> Buildings { get; set; } = new();

    private readonly List<(Button Button, int Price, UnitData Recruit)> _offers = new();
    private TurnManager _turns;
    private UnitManager _units;
    private Label _blueGold;
    private Label _redGold;

    public override void _Ready()
    {
        _turns = Grid.TurnManager;
        _units = Grid.UnitManager;
        var content = GetNode<VBoxContainer>("Margin/Content");
        _blueGold = content.GetNode<Label>("Gold/Blue");
        _redGold = content.GetNode<Label>("Gold/Red");
        content.GetNode<Label>("Income").Text = $"+{_turns.GoldPerTurn} зол. в начале хода";

        _blueGold.AddThemeColorOverride("font_color", FactionStyle.GetColor(UnitData.Faction.Player));
        _redGold.AddThemeColorOverride("font_color", FactionStyle.GetColor(UnitData.Faction.Enemy));

        var units = content.GetNode<VBoxContainer>("Units");
        foreach (var recruit in Recruits)
            AddOffer(units, recruit.RecruitDisplayName, recruit.GoldCost,
                () => Grid.BeginRecruitment(recruit), recruit: recruit);

        var structures = content.GetNode<VBoxContainer>("Buildings");
        foreach (var building in Buildings)
        {
            var size = building.GetFootprintSize();
            string footprint = $"Область размещения {size.X}×{size.Y} кл.";
            AddOffer(structures, building.BuildingName, building.GoldCost,
                () => Grid.BeginConstruction(building), footprint);
        }

        _turns.TurnChanged += RefreshOffers;
        _units.RosterChanged += RefreshOffers;
        RefreshOffers();
    }

    public override void _ExitTree()
    {
        if (IsInstanceValid(_turns))
            _turns.TurnChanged -= RefreshOffers;
        if (IsInstanceValid(_units))
            _units.RosterChanged -= RefreshOffers;
    }

    private void AddOffer(VBoxContainer container, string name, int price, Action select,
        string tooltip = "", UnitData recruit = null)
    {
        var button = new Button
        {
            Text = $"{name}   ·   {price} зол.",
            Alignment = HorizontalAlignment.Left,
            CustomMinimumSize = new Vector2(0, 34),
            FocusMode = FocusModeEnum.None,
            MouseDefaultCursorShape = CursorShape.PointingHand,
            TooltipText = tooltip
        };
        button.AddThemeFontSizeOverride("font_size", 17);
        button.Pressed += select;
        container.AddChild(button);
        _offers.Add((button, price, recruit));
    }

    internal void RefreshOffers()
    {
        int blue = _turns.GetGold(UnitData.Faction.Player);
        int red = _turns.GetGold(UnitData.Faction.Enemy);
        _blueGold.Text = $"Синие  {blue}";
        _redGold.Text = $"Красные  {red}";

        var team = _turns.CurrentTeam;
        int available = _turns.GetGold(team);
        foreach (var (button, price, recruit) in _offers)
        {
            bool atLimit = recruit != null && _units.IsTeamLimitReached(recruit, team);
            button.Disabled = !Grid.CanIssueOrders || price > available || atLimit;
            if (recruit != null)
                button.TooltipText = atLimit ? $"Лимит на команду · {recruit.MaxPerTeam}" : "";
        }
    }
}
