using Godot;

public partial class WallVisual : Node2D
{
    private Building _wall;
    private AnimatedSprite2D _cracks;

    public override void _Ready()
    {
        _wall = GetParent<Building>();
        _cracks = GetNode<AnimatedSprite2D>("Cracks");
        var dust = GetNode<AnimatedSprite2D>("Dust");
        dust.AnimationFinished += dust.Hide;
        _wall.HealthChanged += UpdateCracks;
        UpdateCracks();
    }

    public override void _ExitTree()
    {
        if (IsInstanceValid(_wall))
            _wall.HealthChanged -= UpdateCracks;
    }

    private void UpdateCracks()
    {
        int lostHealth = _wall.MaxHealth - _wall.CurrentHealth;
        int stage = Mathf.CeilToInt(3f * lostHealth / _wall.MaxHealth);

        _cracks.Visible = stage > 0;
        _cracks.Frame = Mathf.Max(0, stage - 1);
    }
}
