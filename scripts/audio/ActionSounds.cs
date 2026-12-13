using Godot;
using System;

[GlobalClass]
public partial class ActionSounds : Resource
{
    [Export] public AudioStream Preparation { get; set; }
    [Export(PropertyHint.Range, "0,30,1,or_greater")]
    public int PreparationFrame { get; set; }
    [Export] public AudioStream Launch { get; set; }
    // -1 uses the ability's effect start. A frame index gives attacks an earlier release cue.
    [Export(PropertyHint.Range, "-1,30,1,or_greater")]
    public int LaunchFrame { get; set; } = -1;
    [Export] public AudioStream Travel { get; set; }
    [Export] public AudioStream Impact { get; set; }
    [Export(PropertyHint.Range, "0,1,0.01,suffix:s")]
    public float ImpactStart { get; set; }

    internal Action<int> CreateFrameCues()
    {
        bool prepared = false;
        bool launched = false;
        return frame =>
        {
            if (!prepared && frame >= PreparationFrame)
            {
                prepared = true;
                GameAudio.Play(Preparation, -7);
            }
            if (!launched && LaunchFrame >= 0 && frame >= LaunchFrame)
            {
                launched = true;
                PlayLaunch();
            }
        };
    }

    internal void OnEffectStart()
    {
        if (LaunchFrame < 0) PlayLaunch();
    }

    internal void PlayImpact() => GameAudio.Play(Impact, startAt: ImpactStart);

    private void PlayLaunch()
    {
        GameAudio.Play(Launch, -5);
        GameAudio.Play(Travel, -10);
    }
}
