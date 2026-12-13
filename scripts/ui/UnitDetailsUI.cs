using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class UnitDetailsUI : PanelContainer
{
    [Export] public PackedScene AbilitySlotScene { get; set; }

    private readonly List<AbilitySlotUI> _abilitySlots = new();
    private ICombatTarget _target;
    private Label _unitName;
    private Label _faction;
    private Label _access;
    private TextureRect _portrait;
    private Label _health;
    private ProgressBar _healthBar;
    private Label _attack;
    private Label _movement;
    private VBoxContainer _abilityBar;
    private HBoxContainer _abilityRow;
    private Label _passives;
    private Label _buildingInfo;
    private VBoxContainer _potionBar;
    private VBoxContainer _recipeButtons;
    private Label _potionStatus;
    private Button _throwPotion;
    private bool _canUsePotions;
    private int _potionGold;
    private Control[] _unitStats;

    internal event Action<Building, int> BrewRequested;
    internal event Action<Building> PotionThrowRequested;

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
        _abilityBar = content.GetNode<VBoxContainer>("AbilityBar");
        _abilityRow = _abilityBar.GetNode<HBoxContainer>("Scroll/Slots");
        _passives = content.GetNode<Label>("Passives");
        _buildingInfo = content.GetNode<Label>("BuildingInfo");
        _potionBar = content.GetNode<VBoxContainer>("PotionBar");
        _recipeButtons = _potionBar.GetNode<VBoxContainer>("Recipes");
        _potionStatus = _potionBar.GetNode<Label>("Status");
        _throwPotion = _potionBar.GetNode<Button>("ThrowPotion");
        _throwPotion.Pressed += () =>
        {
            if (_target is Building building) PotionThrowRequested?.Invoke(building);
        };
        _unitStats = new[]
        {
            content.GetNode<Control>("Attack"),
            content.GetNode<Control>("Movement")
        };
        Hide();
    }

    public override void _ExitTree() => StopInspecting();

    public void Inspect(ICombatTarget target, bool canControl)
    {
        StopInspecting();
        _target = target;
        RebuildAbilitySlots(target as Unit);
        _potionBar.Hide();
        if (target == null)
        {
            Hide();
            return;
        }

        _faction.Text = FactionStyle.GetName(target.Team);
        _faction.AddThemeColorOverride("font_color", FactionStyle.GetColor(target.Team));

        bool isUnit = target is Unit;
        foreach (var stat in _unitStats)
            stat.Visible = isUnit;
        _buildingInfo.Visible = !isUnit;
        _passives.Hide();

        if (target is Unit unit) ShowUnit(unit, canControl);
        else if (target is Building building) ShowBuilding(building);

        target.HealthChanged += RefreshHealth;
        RefreshHealth();
        Show();
    }

    private void ShowUnit(Unit unit, bool canControl)
    {
        var data = unit.Data;
        _unitName.Text = data.RecruitDisplayName;
        _portrait.Texture = GetPortrait(data.Visuals);

        _access.Visible = !canControl;
        _access.Text = unit.IsStunned() ? "Оглушён" : "Осмотр противника";
        _attack.Text = $"{data.AttackDamage} урона / {data.AttackAPCost} AP";
        var movement = data.Movement == UnitData.MovementType.Flying ? "Полёт · " : "";
        _movement.Text = $"{movement}{data.MoveAPCostPerCell} AP за клетку";
        unit.AbilityCooldownsChanged += RefreshAbilities;
        RefreshAbilities();
        _passives.Visible = data.Passives.Count > 0;
        _passives.Text = string.Join("\n", data.Passives.Select(passive => $"Пассивно · {passive.PassiveName}"));
    }

    private void StopInspecting()
    {
        if (!IsInstanceValid(_target as GodotObject)) return;

        _target.HealthChanged -= RefreshHealth;
        if (_target is Unit unit)
            unit.AbilityCooldownsChanged -= RefreshAbilities;
        if (_target is Building building)
            building.PotionChanged -= RefreshPotions;
    }

    private void RebuildAbilitySlots(Unit unit)
    {
        foreach (var slot in _abilitySlots)
        {
            _abilityRow.RemoveChild(slot);
            slot.QueueFree();
        }
        _abilitySlots.Clear();

        _abilityBar.Visible = unit != null && unit.Data.Abilities.Count > 0;
        if (!_abilityBar.Visible) return;

        foreach (var ability in unit.Data.Abilities)
        {
            var slot = AbilitySlotScene.Instantiate<AbilitySlotUI>();
            _abilityRow.AddChild(slot);
            slot.SetAbility(ability);
            _abilitySlots.Add(slot);
        }
    }

    private void RefreshAbilities()
    {
        if (_target is not Unit unit) return;

        foreach (var slot in _abilitySlots)
            slot.SetCooldown(unit.GetRemainingCooldown(slot.Ability));
    }

    private void ShowBuilding(Building building)
    {
        var size = building.Footprint.Size;
        string role = building.IsMainBuilding ? "Главное здание" : "Строение";
        _unitName.Text = building.Data.BuildingName;
        _portrait.Texture = building.Portrait;
        _access.Visible = true;
        _access.Text = $"{role}  ·  {size.X}×{size.Y} кл.";
        _buildingInfo.Text = building.Data.Description;
        _buildingInfo.Visible = !string.IsNullOrEmpty(_buildingInfo.Text);
        if (building.Data.Potions.Count == 0) return;

        foreach (var child in _recipeButtons.GetChildren())
        {
            _recipeButtons.RemoveChild(child);
            child.QueueFree();
        }

        for (int i = 0; i < building.Data.Potions.Count; i++)
        {
            int slot = i;
            var potion = building.Data.Potions[slot];
            var button = new Button
            {
                Text = $"{potion.PotionName} · {potion.GoldCost} зол.",
                TooltipText = $"{potion.Description}\nОбласть {potion.AreaSize.X}×{potion.AreaSize.Y}",
                Icon = potion.Icon,
                ExpandIcon = true,
                FocusMode = FocusModeEnum.None,
                CustomMinimumSize = new Vector2(0, 34),
                Alignment = HorizontalAlignment.Left
            };
            button.AddThemeConstantOverride("icon_max_width", 24);
            button.Pressed += () => BrewRequested?.Invoke(building, slot);
            _recipeButtons.AddChild(button);
        }

        building.PotionChanged += RefreshPotions;
        _potionBar.Show();
        RefreshPotions();
    }

    internal void SetPotionAccess(bool canUse, int gold)
    {
        _canUsePotions = canUse;
        _potionGold = gold;
        RefreshPotions();
    }

    private void RefreshPotions()
    {
        if (_target is not Building building || building.Data.Potions.Count == 0) return;

        var potion = building.CurrentPotion;
        _potionStatus.Text = potion == null ? $"Котёл пуст · варка {building.Data.PotionBrewTurns} х." : building.PotionReady
            ? $"Готово · {potion.PotionName}"
            : $"Варится · {potion.PotionName} ({building.PotionBrewTurnsRemaining} х.)";
        _throwPotion.Visible = building.PotionReady && _canUsePotions;
        _recipeButtons.Visible = potion == null && _canUsePotions;
        if (!_recipeButtons.Visible) return;

        for (int i = 0; i < building.Data.Potions.Count; i++)
            _recipeButtons.GetChild<Button>(i).Disabled = building.Data.Potions[i].GoldCost > _potionGold;
    }

    private void RefreshHealth()
    {
        if (_target == null) return;

        int health = Mathf.Max(_target.CurrentHealth, 0);
        _health.Text = $"{health} / {_target.MaxHealth}";
        _healthBar.MaxValue = _target.MaxHealth;
        _healthBar.Value = health;
        _healthBar.SelfModulate = FactionStyle.HealthColor(_target);
    }

    private static Texture2D GetPortrait(SpriteFrames frames) =>
        frames != null && frames.HasAnimation("idle") && frames.GetFrameCount("idle") > 0
            ? frames.GetFrameTexture("idle", 0)
            : null;
}
