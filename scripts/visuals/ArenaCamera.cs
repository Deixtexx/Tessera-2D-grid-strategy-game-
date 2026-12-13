using Godot;

public partial class ArenaCamera : Camera2D
{
    private Vector2 _restOffset;
    private Tween _shake;

    public override void _Ready() => _restOffset = Offset;

    public override void _ExitTree()
    {
        _shake?.Kill();
        Offset = _restOffset;
    }

    internal void Shake(float strength, float duration)
    {
        if (strength <= 0f || duration <= 0f) return;

        _shake?.Kill();
        ApplyOffset(0f);
        _shake = CreateTween();
        _shake.TweenMethod(Callable.From<float>(ApplyOffset), 0f, 1f, duration);

        void ApplyOffset(float progress)
        {
            float remaining = 1f - progress;
            float phase = progress * Mathf.Tau;
            var motion = new Vector2(Mathf.Cos(phase * 3f), 0.6f * Mathf.Sin(phase * 2.5f));
            Offset = _restOffset + motion * (strength * remaining * remaining);
        }
    }
}
