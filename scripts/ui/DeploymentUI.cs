using Godot;
using System;
using System.Collections.Generic;

public partial class DeploymentUI : PanelContainer
{
    [Export] public Grid Grid { get; set; }
    [Export] public Godot.Collections.Array<UnitData> Recruits { get; set; } = new();
    [Export] public Godot.Collections.Array<BuildingData> Buildings { get; set; } = new();

    private readonly List<(Button Button, int Price)> _offers = new();
    private TurnManager _turns;
    private Label _blueGold;
    private Label _redGold;

    public override void _Ready()
    {
        _turns = Grid.TurnManager;
        var content = GetNode<VBoxContainer>("Margin/Content");
        _blueGold = content.GetNode<Label>("Gold/Blue");
        _redGold = content.GetNode<Label>("Gold/Red");
        content.GetNode<Label>("Income").Text = $"+{_turns.GoldPerTurn} зол. в начале хода";

        _blueGold.AddThemeColorOverride("font_color", FactionStyle.GetColor(UnitData.Faction.Player));
        _redGold.AddThemeColorOverride("font_color", FactionStyle.GetColor(UnitData.Faction.Enemy));

        var units = content.GetNode<VBoxContainer>("Units");
        foreach (var recruit in Recruits)
            AddOffer(units, recruit.RecruitDisplayName, recruit.GoldCost, () => Grid.BeginRecruitment(recruit));

        var structures = content.GetNode<VBoxContainer>("Buildings");
        foreach (var building in Buildings)
        {
            var size = building.GetFootprintSize();
            string footprint = $"Область размещения {size.X}×{size.Y} кл.";
            AddOffer(structures, building.BuildingName, building.GoldCost,
                () => Grid.BeginConstruction(building), footprint);
        }

        _turns.TurnChanged += RefreshGold;
        RefreshGold();
    }

    public override void _ExitTree()
    {
        if (IsInstanceValid(_turns))
            _turns.TurnChanged -= RefreshGold;
    }

    private void AddOffer(VBoxContainer container, string name, int price, Action select, string tooltip = "")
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
        button.Pressed += select;
        container.AddChild(button);
        _offers.Add((button, price));
    }

    private void RefreshGold()
    {
        int blue = _turns.GetGold(UnitData.Faction.Player);
        int red = _turns.GetGold(UnitData.Faction.Enemy);
        _blueGold.Text = $"Синие  {blue}";
        _redGold.Text = $"Красные  {red}";

        int available = _turns.GetGold(_turns.CurrentTeam);
        foreach (var (button, price) in _offers)
            button.Disabled = price > available;
    }
}
