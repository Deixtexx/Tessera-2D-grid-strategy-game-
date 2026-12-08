using Godot;
using System.Linq;

public partial class UnitDetailsUI : PanelContainer
{
    private Unit _unit;
    private Label _unitName;
    private Label _faction;
    private Label _access;
    private TextureRect _portrait;
    private Label _health;
    private ProgressBar _healthBar;
    private Label _attack;
    private Label _movement;
    private Label _abilities;
    private Label _passives;

    public override void _Ready()
    {
        var content = GetNode<VBoxContainer>("Margin/Content");
        _unitName = content.GetNode<Label>("Header/Identity/UnitName");
        _faction = content.GetNode<Label>("Header/Identity/Faction");
        _portrait = content.GetNode<TextureRect>("Header/Portrait/Texture");
        _access = content.GetNode<Label>("Access");
        _health = content.GetNode<Label>("Health/Value");
        _healthBar = content.GetNode<ProgressBar>("HealthBar");
        _attack = content.GetNode<Label>("Attack/Value");
        _movement = content.GetNode<Label>("Movement/Value");
        _abilities = content.GetNode<Label>("Abilities");
        _passives = content.GetNode<Label>("Passives");
        Hide();
    }

    public override void _ExitTree()
    {
        if (IsInstanceValid(_unit))
            _unit.HealthChanged -= RefreshHealth;
    }

    public void Inspect(Unit unit, bool canControl)
    {
        if (IsInstanceValid(_unit))
            _unit.HealthChanged -= RefreshHealth;

        _unit = unit;
        if (unit == null)
        {
            Hide();
            return;
        }

        var data = unit.Data;
        _unitName.Text = data.RecruitDisplayName;
        _faction.Text = FactionStyle.GetName(unit.Team);
        _faction.AddThemeColorOverride("font_color", FactionStyle.GetColor(unit.Team));
        _portrait.Texture = GetPortrait(data.Visuals);

        _access.Visible = !canControl;
        _access.Text = unit.IsStunned() ? "Оглушён" : "Осмотр противника";
        _attack.Text = $"{data.AttackDamage} урона / {data.AttackAPCost} AP";
        _movement.Text = $"{data.MoveAPCostPerCell} AP за клетку";
        _abilities.Text = data.Abilities.Count == 0 ? "—" : string.Join("\n", data.Abilities
            .Select(ability => $"{ability.AbilityName}  ·  {ability.APCost} AP"));
        _passives.Visible = data.Passives.Count > 0;
        _passives.Text = string.Join("\n", data.Passives.Select(passive => $"Пассивно · {passive.PassiveName}"));

        _unit.HealthChanged += RefreshHealth;
        RefreshHealth();
        Show();
    }

    private void RefreshHealth()
    {
        int health = Mathf.Max(_unit.CurrentHealth, 0);
        _health.Text = $"{health} / {_unit.Data.MaxHealth}";
        _healthBar.MaxValue = _unit.Data.MaxHealth;
        _healthBar.Value = health;
    }

    private static Texture2D GetPortrait(SpriteFrames frames) =>
        frames != null && frames.HasAnimation("idle") && frames.GetFrameCount("idle") > 0
            ? frames.GetFrameTexture("idle", 0)
            : null;
}
