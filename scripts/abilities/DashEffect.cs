using Godot;
using System.Threading.Tasks;

[GlobalClass]
public partial class DashEffect : AbilityEffect
{
    [Export(PropertyHint.Range, "0.05,1,0.01,or_greater,suffix:s")]
    public float TravelDuration { get; set; } = 0.16f;

    public override Godot.Collections.Array<Vector2I> GetEffectOffsets() => new();

    public async Task<bool> MoveCasterAsync(Unit caster, Vector2I targetCell, Vector2 destination)
    {
        var arrived = new TaskCompletionSource<bool>();
        void OnCasterExiting() => arrived.TrySetResult(false);

        caster.TreeExiting += OnCasterExiting;
        try
        {
            var tween = caster.CreateTween();
            tween.TweenProperty(caster, "global_position", destination, TravelDuration)
                .SetTrans(Tween.TransitionType.Quad).SetEase(Tween.EaseType.Out);
            tween.Finished += () => arrived.TrySetResult(true);

            if (!await arrived.Task) return false;
            caster.MoveTo(targetCell, destination);
            return true;
        }
        finally
        {
            caster.TreeExiting -= OnCasterExiting;
        }
    }
}
