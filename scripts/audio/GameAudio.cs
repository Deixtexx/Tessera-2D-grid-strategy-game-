using Godot;
using System;
using System.Collections.Generic;

public partial class GameAudio : Node
{
    public enum Music { None, Menu, Battle }
    public enum Effect { Hit, Hurt, ShieldBlock, Move, Glide, UnitPlace, BuildingPlace, Purchase, GlassHit, SphereBreak, Victory, Defeat }

    public const string MasterBus = "Master";
    public const string MusicBus = "Music";
    public const string EffectsBus = "Effects";
    public const double DefaultMaster = 0.8;
    public const double DefaultMusic = 0.65;
    public const double DefaultEffects = 0.9;

    [Export] public AudioStreamOggVorbis MenuTrack { get; set; }
    [Export] public AudioStreamOggVorbis BattleTrack { get; set; }
    [Export] public AudioStream Hit { get; set; }
    [Export] public AudioStream Hurt { get; set; }
    [Export] public AudioStream ShieldBlock { get; set; }
    [Export] public AudioStream Move { get; set; }
    [Export] public AudioStream Glide { get; set; }
    [Export] public AudioStream UnitPlace { get; set; }
    [Export] public AudioStream BuildingPlace { get; set; }
    [Export] public AudioStream Purchase { get; set; }
    [Export] public AudioStream GlassHit { get; set; }
    [Export] public AudioStream SphereBreak { get; set; }
    [Export] public AudioStream Victory { get; set; }
    [Export] public AudioStream Defeat { get; set; }
    [Export] public AudioStream ButtonClick { get; set; }
    [Export] public AudioStream ButtonHover { get; set; }

    private const int Voices = 16;
    private static GameAudio _instance;
    private readonly AudioStreamPlayer[] _effects = new AudioStreamPlayer[Voices];
    private readonly Dictionary<BaseButton, Action> _hoverHandlers = new();
    private AudioStreamPlayer _music;
    private AudioStreamPlayer _buttons;
    private AudioStreamPlayer _hover;
    private Music _track;
    private int _nextVoice;
    private ulong? _lastHurt;
    private bool _silent;

    public override void _Ready()
    {
        _instance = this;
        _music = new AudioStreamPlayer { Name = "MusicPlayer", Bus = MusicBus, VolumeDb = -6 };
        AddChild(_music);
        _buttons = new AudioStreamPlayer
        {
            Name = "ButtonPlayer", Bus = EffectsBus, Stream = ButtonClick, VolumeDb = -10, MaxPolyphony = 3
        };
        AddChild(_buttons);
        _hover = new AudioStreamPlayer
        {
            Name = "HoverPlayer", Bus = EffectsBus, Stream = ButtonHover, VolumeDb = -20
        };
        AddChild(_hover);
        for (int i = 0; i < _effects.Length; i++)
        {
            var voice = new AudioStreamPlayer { Name = $"Voice{i}", Bus = EffectsBus };
            _effects[i] = voice;
            AddChild(voice);
        }

        SetVolume(MasterBus, DefaultMaster);
        SetVolume(MusicBus, DefaultMusic);
        SetVolume(EffectsBus, DefaultEffects);
        GetTree().NodeAdded += ConnectButton;
        GetTree().NodeRemoved += DisconnectButton;
        if (DisplayServer.GetName() != "headless")
            GetTree().AutoAcceptQuit = false;
    }

    public override void _ExitTree()
    {
        GetTree().NodeAdded -= ConnectButton;
        GetTree().NodeRemoved -= DisconnectButton;
        foreach (var button in new List<BaseButton>(_hoverHandlers.Keys))
            DisconnectButton(button);
        SilencePlayback();
        if (_instance == this) _instance = null;
    }

    private void ConnectButton(Node node)
    {
        if (node is not BaseButton button) return;
        button.Pressed += PlayButtonClick;
        Action hover = () =>
        {
            if (!_silent && !button.Disabled && _hover.Stream != null)
                _hover.Play();
        };
        _hoverHandlers.Add(button, hover);
        button.MouseEntered += hover;
    }

    private void DisconnectButton(Node node)
    {
        if (node is not BaseButton button || !_hoverHandlers.Remove(button, out var hover)) return;
        button.Pressed -= PlayButtonClick;
        button.MouseEntered -= hover;
    }

    private void PlayButtonClick()
    {
        if (!_silent && _buttons.Stream != null) _buttons.Play();
    }

    public override void _Notification(int what)
    {
        if (what != NotificationWMCloseRequest || _silent) return;
        SilencePlayback();
        var tree = GetTree();
        // Let the mixer retire stopped streams before the engine shuts down.
        tree.CreateTimer(0.18).Timeout += () => tree.Quit();
    }

    public static void SetVolume(string bus, double value)
    {
        int index = AudioServer.GetBusIndex(bus);
        if (index < 0) return;
        value = Math.Clamp(value, 0, 1);
        AudioServer.SetBusMute(index, value <= 0);
        AudioServer.SetBusVolumeDb(index, Mathf.LinearToDb((float)Math.Max(0.001, value)));
    }

    internal static void SilenceMatchWorker() => _instance?.SilencePlayback();

    private void SilencePlayback()
    {
        _silent = true;
        StopMusic();
        StopEffects();
        _buttons.Stop();
        _buttons.Stream = null;
        _hover.Stop();
        _hover.Stream = null;
    }

    public static void PlayMusic(Music track) => _instance?.ChangeMusic(track);

    private void ChangeMusic(Music track)
    {
        if (_silent) return;
        if (_track == track && (track == Music.None || _music.Playing)) return;
        _track = track;
        StopMusic();
        if (track == Music.None) return;
        StopEffects();

        var stream = track == Music.Menu ? MenuTrack : BattleTrack;
        if (stream == null) return;
        stream.Loop = true;
        _music.Stream = stream;
        _music.Play();
    }

    private void StopEffects()
    {
        foreach (var voice in _effects)
        {
            voice.Stop();
            voice.Stream = null;
        }
        _lastHurt = null;
    }

    private void StopMusic()
    {
        _music.Stop();
        _music.Stream = null;
    }

    public static void Play(Effect effect)
    {
        if (_instance != null && !_instance._silent) _instance.PlayEffect(effect);
    }

    public static void Play(AudioStream stream, float volumeDb = -5, float startAt = 0)
    {
        if (stream != null && _instance != null && !_instance._silent)
            _instance.PlayVoice(stream, volumeDb, startAt);
    }

    private void PlayEffect(Effect effect)
    {
        if (effect == Effect.Hurt)
        {
            ulong now = Time.GetTicksMsec();
            if (_lastHurt.HasValue && now - _lastHurt.Value < 65) return;
            _lastHurt = now;
        }

        var (stream, volume) = effect switch
        {
            Effect.Hit => (Hit, -6),
            Effect.Hurt => (Hurt, -12),
            Effect.ShieldBlock => (ShieldBlock, -7),
            Effect.Move => (Move, -10),
            Effect.Glide => (Glide, -8),
            Effect.UnitPlace => (UnitPlace, -7),
            Effect.BuildingPlace => (BuildingPlace, -6),
            Effect.Purchase => (Purchase, -9),
            Effect.GlassHit => (GlassHit, -5),
            Effect.SphereBreak => (SphereBreak, -5),
            Effect.Victory => (Victory, -4),
            Effect.Defeat => (Defeat, -5),
            _ => throw new ArgumentOutOfRangeException(nameof(effect))
        };
        if (stream != null) PlayVoice(stream, volume, effect == Effect.BuildingPlace ? 0.26f : 0f);
    }

    private void PlayVoice(AudioStream stream, float volumeDb, float startAt)
    {
        int index = _nextVoice;
        for (int offset = 0; offset < Voices; offset++)
        {
            int candidate = (_nextVoice + offset) % Voices;
            if (_effects[candidate].Playing) continue;
            index = candidate;
            break;
        }

        _nextVoice = (index + 1) % Voices;
        var player = _effects[index];
        player.Stop();
        player.Stream = stream;
        player.VolumeDb = volumeDb;
        player.Play(startAt);
    }
}
