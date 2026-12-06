using Godot;
using System;
using System.Threading.Tasks;

public static class AbilityVfx
{
    public static async Task<bool> PlayAsync(Grid grid, AbilityData ability, Vector2 origin,
        Vector2 destination, Action onImpact)
    {
        var frames = ability.VfxFrames;
        bool hasFlight = HasFrames(frames, "fly") && ability.FlightDuration > 0
            && !origin.IsEqualApprox(destination);
        bool hasImpact = HasFrames(frames, "impact");

        if (!hasFlight && !hasImpact)
        {
            onImpact();
            return true;
        }

        var sprite = new AnimatedSprite2D
        {
            Name = "AbilityVfx",
            SpriteFrames = frames,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest,
            ZIndex = 10
        };
        var exited = new TaskCompletionSource();
        sprite.TreeExiting += () => exited.TrySetResult();
        grid.AddChild(sprite);

        try
        {
            if (hasFlight)
            {
                sprite.GlobalPosition = origin;
                sprite.Scale = Vector2.One * ability.FlightScale;
                sprite.Rotation = (grid.ToLocal(destination) - grid.ToLocal(origin)).Angle();
                sprite.Play("fly");

                var arrived = new TaskCompletionSource();
                var tween = sprite.CreateTween();
                tween.TweenProperty(sprite, "global_position", destination, ability.FlightDuration);
                tween.Finished += () => arrived.TrySetResult();
                if (await Task.WhenAny(arrived.Task, exited.Task) == exited.Task)
                    return false;
            }

            if (!hasImpact)
            {
                onImpact();
                return true;
            }

            var finished = new TaskCompletionSource();
            sprite.AnimationFinished += () => finished.TrySetResult();
            sprite.AnimationLooped += () => finished.TrySetResult();
            var rotations = ability.ImpactRotationsDegrees;
            float firstRotation = rotations.Count > 0 ? rotations[0] : 0;
            sprite.Position = grid.ToLocal(destination) + ability.ImpactOffset;
            sprite.RotationDegrees = firstRotation;
            sprite.Scale = Vector2.One * ability.ImpactScale;
            sprite.Play("impact");
            for (int i = 1; i < rotations.Count; i++)
            {
                var layer = new AnimatedSprite2D
                {
                    SpriteFrames = frames,
                    RotationDegrees = rotations[i] - firstRotation
                };
                sprite.AddChild(layer);
                layer.Play("impact");
            }
            onImpact();

            return await Task.WhenAny(finished.Task, exited.Task) == finished.Task;
        }
        finally
        {
            if (!exited.Task.IsCompleted)
                sprite.QueueFree();
        }
    }

    private static bool HasFrames(SpriteFrames frames, StringName animation) =>
        frames.HasAnimation(animation) && frames.GetFrameCount(animation) > 0
        && frames.GetAnimationSpeed(animation) > 0;
}
