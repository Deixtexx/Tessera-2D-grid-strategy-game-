using Godot;
using System.Linq;

public partial class AbilitySlotUI : Panel
{
    private ColorRect _shade;
    private Label _counter;
    private string _tooltipTitle;

    public AbilityData Ability { get; private set; }

    public override void _Ready()
    {
        _shade = GetNode<ColorRect>("CooldownShade");
        _counter = GetNode<Label>("CooldownCounter");
    }

    public void SetAbility(AbilityData ability)
    {
        Ability = ability;
        GetNode<TextureRect>("Icon").Texture = ability.Icon;
        GetNode<Label>("Placeholder").Visible = ability.Icon == null;
        _tooltipTitle = $"{ability.AbilityName}\n{ability.APCost} AP";
        var wall = ability.Effects.OfType<BuildWallEffect>().FirstOrDefault()?.Wall;
        if (wall != null && wall.GoldCost > 0)
            _tooltipTitle += $" · {wall.GoldCost} зол.";
    }

    public void SetCooldown(int remaining)
    {
        bool onCooldown = remaining > 0;
        _shade.Visible = onCooldown;
        _counter.Visible = onCooldown;
        _counter.Text = onCooldown ? remaining.ToString() : "";
        TooltipText = onCooldown ? $"{_tooltipTitle}\nПерезарядка · {remaining} х." : _tooltipTitle;
    }
}
