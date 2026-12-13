using Godot;

public partial class PotionStationVisual : Node2D
{
    private AnimatedSprite2D _brew;
    private Node2D _idle;
    private Sprite2D _badge;
    private Sprite2D _halo;
    private Tween _pulse;

    public override void _Ready()
    {
        _idle = GetNode<Node2D>("Bubbles");
        _brew = GetNode<AnimatedSprite2D>("Brew");
        _badge = GetNode<Sprite2D>("ReadyPotion");
        _halo = _badge.GetNode<Sprite2D>("Halo");
    }

    internal void ShowPotion(PotionData potion, bool ready)
    {
        bool brewing = potion != null && !ready;
        _idle.Visible = !brewing;
        _idle.SetProcess(!brewing);
        _brew.Visible = brewing;
        if (brewing)
        {
            _brew.Modulate = potion.GlowColor;
            _brew.Play("brew");
        }
        else _brew.Stop();

        _pulse?.Kill();
        _badge.Texture = ready ? potion?.Icon : null;
        _badge.Visible = _badge.Texture != null;
        if (!_badge.Visible) return;

        var color = potion.GlowColor;
        _halo.Modulate = new Color(color, 0.6f);
        _pulse = CreateTween().SetLoops().SetTrans(Tween.TransitionType.Sine);
        _pulse.TweenProperty(_halo, "modulate:a", 0.95f, 0.60);
        _pulse.TweenProperty(_halo, "modulate:a", 0.60f, 0.60);
    }

    internal bool IsBadgeAt(Vector2 worldPosition) =>
        _badge.IsVisibleInTree() && _badge.GetRect().Grow(2f).HasPoint(_badge.ToLocal(worldPosition));
}
