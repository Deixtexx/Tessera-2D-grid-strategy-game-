using Godot;

public partial class CauldronBubbles : Node2D
{
    private const int FramesPerSecond = 16;
    private const int CycleFrames = 28;
    private const int RiseFrames = 15;

    private float _elapsed;
    private int _frame;

    public override void _Process(double delta)
    {
        _elapsed = (_elapsed + (float)delta) % (CycleFrames / (float)FramesPerSecond);
        int frame = (int)(_elapsed * FramesPerSecond);
        if (_frame == frame) return;

        _frame = frame;
        QueueRedraw();
    }

    public override void _Draw()
    {
        DrawBubble(_frame, -2, -2, 1);
        DrawBubble((_frame + 8) % CycleFrames, 3, 2, 2);
        DrawBubble((_frame + 19) % CycleFrames, 0, -1, 1);
    }

    private void DrawBubble(int age, int startX, int drift, int radius)
    {
        if (age >= RiseFrames + 2) return;

        float progress = age / (float)RiseFrames;
        var center = new Vector2(Mathf.Round(startX + drift * progress), -Mathf.Round(13f * progress));
        Color rim = new("#738296");
        Color light = new("#e6e1d2");

        if (age >= RiseFrames)
        {
            DrawRect(new Rect2(center + new Vector2(-radius - 1, 0), Vector2.One), rim);
            DrawRect(new Rect2(center + new Vector2(radius + 1, -1), Vector2.One), light);
            return;
        }

        DrawRect(new Rect2(center + new Vector2(-radius + 1, -radius), new Vector2(2 * radius - 1, 1)), light);
        DrawRect(new Rect2(center + new Vector2(-radius, -radius + 1), new Vector2(1, 2 * radius - 1)), rim);
        DrawRect(new Rect2(center + new Vector2(radius, -radius + 1), new Vector2(1, 2 * radius - 1)), rim);
        DrawRect(new Rect2(center + new Vector2(-radius + 1, radius), new Vector2(2 * radius - 1, 1)), rim);
    }
}
