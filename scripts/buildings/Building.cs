using Godot;
using System;

public partial class Building : Node2D, ICombatTarget
{
    public BuildingData Data { get; internal set; }
    public UnitData.Faction Team { get; internal set; }
    public Rect2I Footprint { get; internal set; }
    public bool IsMainBuilding { get; internal set; }
    public int CurrentHealth { get; private set; }
    public int MaxHealth => Data.MaxHealth;
    public Texture2D Portrait => _visual is AnimatedSprite2D sprite
        ? sprite.SpriteFrames.GetFrameTexture(sprite.Animation, 0)
        : Data.Portrait;
    internal Vector2 FootprintPixels { get; set; }
    internal int PotionSlot { get; private set; } = -1;
    internal int PotionBrewTurnsRemaining { get; private set; }
    internal bool PotionReady => PotionSlot >= 0 && PotionBrewTurnsRemaining == 0;
    internal PotionData CurrentPotion => PotionSlot >= 0 ? Data.Potions[PotionSlot] : null;

    public event Action HealthChanged;
    internal event Action PotionChanged;
    public event Action<Building> Destroyed;

    private Node2D _visual;
    private AnimatedSprite2D _hit;
    private Tween _flash;
    private bool _selected;

    public override void _Ready()
    {
        CurrentHealth = MaxHealth;

        if (Data.VisualScene != null)
        {
            _visual = Data.VisualScene.Instantiate<Node2D>();
            float footprintScale = Mathf.Min(FootprintPixels.X, FootprintPixels.Y) / 64f;
            _visual.Scale *= footprintScale;
            _visual.Position = new Vector2(0, -4);
            AddChild(_visual);
        }

        if (Data.HitFrames != null)
        {
            _hit = new AnimatedSprite2D
            {
                Name = "Hit",
                SpriteFrames = Data.HitFrames,
                Position = Data.HitOffset,
                Scale = Vector2.One * Data.HitScale,
                TextureFilter = TextureFilterEnum.Nearest,
                ZIndex = 11,
                Visible = false
            };
            _hit.AnimationFinished += OnHitFinished;
            AddChild(_hit);
        }
    }

    public bool CanReceiveDamage(DamageSource source) =>
        CurrentHealth > 0 && (!IsMainBuilding || source == DamageSource.BasicAttack);

    internal bool StartBrewing(int slot)
    {
        if (CurrentHealth <= 0 || PotionSlot >= 0 || (uint)slot >= (uint)Data.Potions.Count
            || Data.Potions[slot] == null) return false;
        SetPotion(slot, Mathf.Max(1, Data.PotionBrewTurns));
        return true;
    }

    internal void AdvanceBrewing()
    {
        if (CurrentHealth <= 0 || PotionBrewTurnsRemaining == 0) return;

        if (PotionBrewTurnsRemaining == 1)
            SetPotion(PotionSlot, 0);
        else
        {
            PotionBrewTurnsRemaining--;
            PotionChanged?.Invoke();
        }
    }

    internal PotionData TakePotion()
    {
        if (CurrentHealth <= 0 || !PotionReady) return null;
        var potion = CurrentPotion;
        SetPotion(-1, 0);
        return potion;
    }

    internal bool IsPotionBadgeAt(Vector2 worldPosition) =>
        CurrentHealth > 0 && PotionReady && _visual is PotionStationVisual station && station.IsBadgeAt(worldPosition);

    private void SetPotion(int slot, int turnsRemaining)
    {
        PotionSlot = slot;
        PotionBrewTurnsRemaining = turnsRemaining;
        if (_visual is PotionStationVisual station) station.ShowPotion(CurrentPotion, PotionReady);
        PotionChanged?.Invoke();
    }

    public int TakeDamage(int damage, DamageSource source)
    {
        if (!CanReceiveDamage(source) || damage <= 0) return 0;

        int reduction = Mathf.Clamp(Data.DamageReductionPercent, 0, 100);
        int reducedDamage = (int)((damage * (100L - reduction) + 99) / 100);
        if (reducedDamage == 0) return 0;

        int dealt = Mathf.Min(reducedDamage, CurrentHealth);
        CurrentHealth -= dealt;
        QueueRedraw();
        HealthChanged?.Invoke();
        if (IsMainBuilding)
            GameAudio.Play(CurrentHealth == 0 ? GameAudio.Effect.SphereBreak : GameAudio.Effect.GlassHit);

        if (_hit != null)
        {
            _hit.Stop();
            _hit.Show();
            _hit.Play(CurrentHealth == 0 && _hit.SpriteFrames.HasAnimation("destroy") ? "destroy" : "impact");
        }

        if (CurrentHealth == 0)
        {
            _flash?.Kill();
            _visual?.Hide();
            Destroyed?.Invoke(this);
            if (_hit == null) QueueFree();
        }
        else if (_visual != null)
        {
            _flash?.Kill();
            _visual.Modulate = new Color(1.35f, 1.35f, 1.35f);
            _flash = CreateTween();
            _flash.TweenProperty(_visual, "modulate", Colors.White, 0.18);
        }

        return dealt;
    }

    internal void PlayConstruction()
    {
        if (_visual == null)
        {
            GameAudio.Play(GameAudio.Effect.BuildingPlace);
            return;
        }

        var restingPosition = _visual.Position;
        var fullScale = _visual.Scale;
        _visual.Position += new Vector2(0, 12);
        _visual.Scale *= new Vector2(0.9f, 0.24f);

        var raise = CreateTween().SetParallel().SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
        raise.TweenProperty(_visual, "position", restingPosition, 0.21);
        raise.TweenProperty(_visual, "scale", fullScale, 0.21);
        raise.Finished += () => GameAudio.Play(GameAudio.Effect.BuildingPlace);
    }

    public void SetSelected(bool selected)
    {
        _selected = selected;
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (CurrentHealth <= 0) return;

        var bounds = new Rect2(-FootprintPixels / 2f, FootprintPixels).Grow(-4f);
        var teamColor = FactionStyle.GetColor(Team);
        DrawRect(bounds, new Color("#191923a8"));
        DrawRect(bounds, _selected ? Colors.Gold : new Color(teamColor, 0.75f), false, _selected ? 3f : 2f);

        float width = Mathf.Min(76f, bounds.Size.X - 12f);
        var track = new Rect2(-width / 2f, bounds.End.Y - 6f, width, 5f);
        DrawRect(track, new Color("#241825"));
        var fill = track.Grow(-1f);
        fill.Size = new Vector2(fill.Size.X * CurrentHealth / MaxHealth, fill.Size.Y);
        DrawRect(fill, FactionStyle.HealthColor(this));
    }

    private void OnHitFinished()
    {
        _hit.Hide();
        if (CurrentHealth == 0) QueueFree();
    }
}
