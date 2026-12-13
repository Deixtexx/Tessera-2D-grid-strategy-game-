using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Threading.Tasks;

public partial class Unit : Node2D, ICombatTarget
{
    [Export] public UnitData Data { get; set; }

    public UnitData.Faction Team => SpawnTeam ?? Data.Team;
    internal UnitData.Faction? SpawnTeam { get; set; }

    public Vector2I GridPosition { get; set; }
    public int CurrentHealth { get; private set; }
    public int MaxHealth => Data.MaxHealth;
    private bool IsDefeated => CurrentHealth <= 0;

    public event Action<Unit, Vector2I, Vector2I> UnitMoved;
    public event Action<Unit> UnitDied;
    public event Action HealthChanged;
    public event Action AbilityCooldownsChanged;
    public event Action<int, int> GuardMitigatedDamage;

    private readonly List<StatusInstance> _statuses = new();
    private readonly Dictionary<AbilityData, int> _abilityCooldowns = new();

    private Sprite2D _selectionFrame;
    private Line2D _teamFrame;
    private ProgressBar _healthBar;
    private AnimatedSprite2D _anim;
    private Node2D _shadow;
    private AnimatedSprite2D _landingDust;
    private AnimatedSprite2D _damageHit;
    private AnimatedSprite2D _guardAura;
    private AnimatedSprite2D _poisonAura;
    private AnimatedSprite2D _freezeAura;
    private AnimatedSprite2D _potionHeal;
    private int _freezeVisualTurns;
    private bool _playingAction;
    private bool _hurtPending;

    public override void _Ready()
    {
        _selectionFrame = GetNode<Sprite2D>("SelectionFrame");
        _teamFrame = GetNode<Line2D>("TeamFrame");
        _healthBar = GetNode<ProgressBar>("HealthBar");
        _selectionFrame.Visible = false;

        _shadow = GetNode<Node2D>("Shadow");
        _landingDust = GetNode<AnimatedSprite2D>("LandingDust");
        _landingDust.AnimationFinished += _landingDust.Hide;

        _anim = GetNode<AnimatedSprite2D>("Visual");
        _anim.AnimationFinished += OnHurtPlaybackEnded;
        _anim.AnimationLooped += OnHurtPlaybackEnded;
        _damageHit = GetNodeOrNull<AnimatedSprite2D>("DamageHit");
        _guardAura = GetNodeOrNull<AnimatedSprite2D>("GuardAura");
        _poisonAura = GetNodeOrNull<AnimatedSprite2D>("PoisonAura");
        _freezeAura = GetNodeOrNull<AnimatedSprite2D>("FreezeAura");
        _potionHeal = GetNodeOrNull<AnimatedSprite2D>("PotionHeal");
        if (_potionHeal != null) _potionHeal.AnimationFinished += _potionHeal.Hide;
        if (_damageHit != null)
            _damageHit.AnimationFinished += _damageHit.Hide;

        if (Data != null)
        {
            if (Data.Visuals != null)
                _anim.SpriteFrames = Data.Visuals;
            _healthBar.MaxValue = Data.MaxHealth;
            SetHealth(Data.MaxHealth);
        }

        PlayIdleAnimation();
    }

    public void SetTeamFrameVisible(bool visible, Color? color = null)
    {
        if (_teamFrame == null) return;
        _teamFrame.Visible = visible;
        if (color.HasValue)
            _teamFrame.SelfModulate = color.Value;
    }

    public void MoveTo(Vector2I newCell, Vector2 globalPosition)
    {
        var oldCell = GridPosition;
        GridPosition = newCell;
        GlobalPosition = globalPosition;
        UnitMoved?.Invoke(this, oldCell, newCell);
    }

    public void SetSelected(bool selected)
    {
        _selectionFrame.Visible = selected;
    }

    public bool CanReceiveDamage(DamageSource source) => !IsDefeated;

    public int TakeDamage(int damage, DamageSource source = DamageSource.BasicAttack)
    {
        if (!CanReceiveDamage(source)) return 0;

        int finalDamage = EstimateIncomingDamage(damage, out int damageBeforeGuard);

        SetHealth(CurrentHealth - finalDamage);
        GD.Print($"{Data.UnitName}: -{finalDamage} HP, осталось {CurrentHealth}/{Data.MaxHealth}");
        if (finalDamage < damageBeforeGuard)
        {
            GameAudio.Play(GameAudio.Effect.ShieldBlock);
            GuardMitigatedDamage?.Invoke(damageBeforeGuard, finalDamage);
        }
        else if (finalDamage > 0)
            GameAudio.Play(GameAudio.Effect.Hurt);

        if (IsDefeated)
        {
            SetSelected(false);
            SetTeamFrameVisible(false);
            SetGuardAura(false);
            RefreshPotionAuras();
            _potionHeal?.Hide();
            UnitDied?.Invoke(this);
        }

        if (finalDamage > 0) ShowDamageReaction();

        return finalDamage; // возвращаем фактический урон
    }

    internal int EstimateIncomingDamage(int damage) => EstimateIncomingDamage(damage, out _);

    private int EstimateIncomingDamage(int damage, out int damageBeforeGuard) =>
        EstimateIncomingDamage(damage, StatusPower(StatusEffect.StatusType.Guard), out damageBeforeGuard);

    internal int EstimateIncomingDamage(int damage, int guardPower) =>
        EstimateIncomingDamage(damage, guardPower, out _);

    private int EstimateIncomingDamage(int damage, int guardPower, out int damageBeforeGuard)
    {
        foreach (var passive in Data.Passives)
            damage = passive.ModifyIncomingDamage(damage, this);

        damageBeforeGuard = damage;
        if (guardPower <= 0 || damage <= 0) return damage;
        int reduction = Mathf.Clamp(guardPower, 0, 100);
        return Mathf.CeilToInt(damage * (100 - reduction) / 100f);
    }

    internal int StatusTurns(StatusEffect.StatusType type) =>
        _statuses.Find(status => status.Type == type)?.RemainingTurns ?? 0;

    internal int StatusPower(StatusEffect.StatusType type) =>
        _statuses.Find(status => status.Type == type)?.Power ?? 0;

    public void Heal(int amount)
    {
        if (IsDefeated) return;

        SetHealth(Mathf.Min(CurrentHealth + amount, Data.MaxHealth));
        GD.Print($"{Data.UnitName}: +{amount} HP, теперь {CurrentHealth}/{Data.MaxHealth}");
    }

    private void SetHealth(int health)
    {
        if (CurrentHealth == health) return;

        CurrentHealth = health;
        _healthBar.Value = health;
        _healthBar.SelfModulate = FactionStyle.HealthColor(this);
        _healthBar.Visible = !IsDefeated;
        HealthChanged?.Invoke();
    }

    public void ApplyStatus(StatusInstance status)
    {
        if (IsDefeated) return;

        var existing = _statuses.Find(s => s.Type == status.Type);

        if (existing != null)
        {
            existing.RemainingTurns = Mathf.Max(existing.RemainingTurns, status.RemainingTurns);
            existing.Power = Mathf.Max(existing.Power, status.Power);
            GD.Print($"{Data.UnitName}: статус {status.Type} обновлён до {existing.RemainingTurns} ходов");
        }
        else
        {
            _statuses.Add(status);
            GD.Print($"{Data.UnitName} получил статус {status.Type} на {status.RemainingTurns} ходов");
        }

        if (status.Type == StatusEffect.StatusType.Guard)
            SetGuardAura(true);
        else if (status.Type == StatusEffect.StatusType.Poison)
            RefreshPotionAuras();
    }

    internal void ApplyFreeze(int turns)
    {
        if (IsDefeated) return;
        ApplyStatus(new StatusInstance(StatusEffect.StatusType.Stun, turns, 0));
        _freezeVisualTurns = Mathf.Max(_freezeVisualTurns, turns);
        RefreshPotionAuras();
    }

    internal void PlayPotionHeal()
    {
        if (_potionHeal == null || IsDefeated) return;
        _potionHeal.Stop();
        _potionHeal.Show();
        _potionHeal.Play("heal");
    }

    private void RefreshPotionAuras()
    {
        SetAura(_poisonAura, "poison", !IsDefeated && StatusTurns(StatusEffect.StatusType.Poison) > 0);
        SetAura(_freezeAura, "freeze", !IsDefeated && _freezeVisualTurns > 0 && IsStunned());

        static void SetAura(AnimatedSprite2D sprite, StringName animation, bool active)
        {
            if (sprite == null || sprite.Visible == active) return;
            sprite.Visible = active;
            if (active) sprite.Play(animation);
            else sprite.Stop();
        }
    }

    private void SetGuardAura(bool active)
    {
        if (_guardAura == null) return;

        _guardAura.Visible = active;
        if (active)
            _guardAura.Play("pulse");
        else
            _guardAura.Stop();
    }

    public void TickStatuses(UnitData.Faction startingTeam)
    {
        // Защита действует до начала следующего хода команды юнита.
        if (Team == startingTeam)
        {
            var guard = _statuses.Find(s => s.Type == StatusEffect.StatusType.Guard);
            if (guard != null && --guard.RemainingTurns <= 0)
            {
                _statuses.Remove(guard);
                SetGuardAura(false);
            }
        }

        foreach (var status in _statuses.ToArray())
        {
            if (status.Type == StatusEffect.StatusType.Guard) continue;
            if (status.Type is StatusEffect.StatusType.Poison or StatusEffect.StatusType.Burn)
                TakeDamage(status.Power, DamageSource.Status);

            if (--status.RemainingTurns <= 0)
                _statuses.Remove(status);
            if (IsDefeated) break;
        }
        if (_freezeVisualTurns > 0) _freezeVisualTurns--;
        RefreshPotionAuras();
    }

    public bool IsStunned() => _statuses.Exists(s => s.Type == StatusEffect.StatusType.Stun);

    public int ModifyOutgoingDamage(int damage, ICombatTarget target)
    {
        foreach (var passive in Data.Passives)
            damage = passive.ModifyOutgoingDamage(damage, this, target);
        return damage;
    }

    public void NotifyDamageDealt(ICombatTarget target, int damage)
    {
        foreach (var passive in Data.Passives)
            passive.OnDealDamage(this, target, damage);
    }

    public int GetRemainingCooldown(AbilityData ability) => _abilityCooldowns.GetValueOrDefault(ability);

    internal void WriteMatchState(BinaryWriter writer)
    {
        writer.Write(Data.ResourcePath);
        writer.Write((int)Team);
        writer.Write(GridPosition.X);
        writer.Write(GridPosition.Y);
        writer.Write(CurrentHealth);
        writer.Write(Data.Abilities.Count);
        foreach (var ability in Data.Abilities)
            writer.Write(GetRemainingCooldown(ability));

        writer.Write(_statuses.Count);
        foreach (var status in _statuses)
        {
            writer.Write((int)status.Type);
            writer.Write(status.RemainingTurns);
            writer.Write(status.Power);
        }
    }

    internal void StartAbilityCooldown(AbilityData ability)
    {
        if (ability.CooldownTurns <= 0) return;

        _abilityCooldowns[ability] = ability.CooldownTurns;
        AbilityCooldownsChanged?.Invoke();
    }

    internal void TickAbilityCooldowns()
    {
        if (_abilityCooldowns.Count == 0) return;

        foreach (var (ability, remaining) in _abilityCooldowns.ToArray())
        {
            if (remaining == 1)
                _abilityCooldowns.Remove(ability);
            else
                _abilityCooldowns[ability] = remaining - 1;
        }

        AbilityCooldownsChanged?.Invoke();
    }

    public void OnTurnStart()
    {
        foreach (var passive in Data.Passives)
            passive.OnTurnStart(this);
    }

    public void FaceCell(Vector2I cell)
    {
        if (cell.X != GridPosition.X)
            _anim.FlipH = cell.X < GridPosition.X;
    }

    public void PlayDeploymentAnimation()
    {
        if (CanPlayAnimation("deploy"))
            _anim.Play("deploy");

        var groundedPosition = _anim.Position;
        _anim.Position = groundedPosition - new Vector2(0, 23);
        _shadow.Scale = Vector2.One * 0.55f;

        var landing = CreateTween().SetParallel();
        landing.TweenProperty(_anim, "position", groundedPosition, 0.17)
            .SetTrans(Tween.TransitionType.Quad).SetEase(Tween.EaseType.In);
        landing.TweenProperty(_shadow, "scale", Vector2.One, 0.17);
        landing.Chain().TweenCallback(Callable.From(PlayLandingDust));
        landing.Chain().TweenProperty(_anim, "position", groundedPosition - new Vector2(0, 2), 0.045);
        landing.Chain().TweenProperty(_anim, "position", groundedPosition, 0.09);
        landing.Finished += () =>
        {
            if (_anim.Animation == "deploy")
                PlayIdleAnimation();
        };
    }

    private void PlayLandingDust()
    {
        _landingDust.Show();
        _landingDust.Play("impact");
        GameAudio.Play(GameAudio.Effect.UnitPlace);
    }

    private void PlayIdleAnimation()
    {
        if (CanPlayAnimation("idle"))
            _anim.Play("idle");
    }

    private void ShowDamageReaction()
    {
        if (_damageHit != null)
        {
            _damageHit.Stop();
            _damageHit.Show();
            _damageHit.Play("impact");
        }

        if (_playingAction)
            _hurtPending = true;
        else
            PlayHurtAnimation();
    }

    private void PlayHurtAnimation()
    {
        _hurtPending = false;
        if (!CanPlayAnimation("hurt"))
        {
            FinishHurtAnimation();
            return;
        }

        _anim.Stop();
        _anim.Play("hurt");
    }

    private void OnHurtPlaybackEnded()
    {
        if (!_playingAction && _anim.Animation == "hurt")
            FinishHurtAnimation();
    }

    private void FinishHurtAnimation()
    {
        if (IsDefeated)
            QueueFree();
        else
            PlayIdleAnimation();
    }

    private bool CanPlayAnimation(StringName animation)
    {
        var frames = _anim.SpriteFrames;
        return frames != null && frames.HasAnimation(animation) && frames.GetFrameCount(animation) > 0
            && frames.GetAnimationSpeed(animation) > 0 && _anim.SpeedScale > 0;
    }

    public Task<bool> PlayAttackAnimationAsync(Action onImpact = null) =>
        PlayActionAnimationAsync("attack", Data.AttackImpactFrame, onImpact, Data.AttackSounds?.CreateFrameCues());

    public async Task<bool> PlayActionAnimationAsync(string animation, int impactFrame = 0, Action onImpact = null,
        Action<int> onFrame = null)
    {
        if (IsDefeated) return false;

        if (string.IsNullOrWhiteSpace(animation))
        {
            onFrame?.Invoke(int.MaxValue);
            onImpact?.Invoke();
            return true;
        }

        if (!CanPlayAnimation(animation))
        {
            GD.PushWarning($"{Data.UnitName}: анимация «{animation}» недоступна.");
            onFrame?.Invoke(int.MaxValue);
            onImpact?.Invoke();
            return true;
        }

        int frame = Mathf.Clamp(impactFrame, 0, _anim.SpriteFrames.GetFrameCount(animation) - 1);
        if (onImpact != null && frame != impactFrame)
            GD.PushWarning($"{Data.UnitName}: кадр {impactFrame} вне анимации «{animation}», используется кадр {frame}.");

        var completed = new TaskCompletionSource<bool>();
        bool applied = false;
        bool exiting = false;

        void ApplyImpact()
        {
            if (applied || onImpact == null || IsDefeated) return;
            applied = true;
            try { onImpact(); }
            catch (Exception exception) { completed.TrySetException(exception); }
        }

        void OnFrameChanged()
        {
            if (_anim.Animation != animation) return;
            onFrame?.Invoke(_anim.Frame);
            if (_anim.Frame >= frame)
                ApplyImpact();
        }

        void OnPlaybackEnded()
        {
            onFrame?.Invoke(_anim.SpriteFrames.GetFrameCount(animation) - 1);
            ApplyImpact();
            completed.TrySetResult(true);
        }

        void OnVisualExiting()
        {
            exiting = true;
            completed.TrySetResult(false);
        }

        _playingAction = true;
        _anim.Stop();
        _anim.FrameChanged += OnFrameChanged;
        _anim.AnimationFinished += OnPlaybackEnded;
        _anim.AnimationLooped += OnPlaybackEnded;
        _anim.TreeExiting += OnVisualExiting;

        try
        {
            _anim.Play(animation);
            OnFrameChanged(); // Первый кадр может не вызвать FrameChanged.
            return await completed.Task && !IsDefeated;
        }
        finally
        {
            _anim.FrameChanged -= OnFrameChanged;
            _anim.AnimationFinished -= OnPlaybackEnded;
            _anim.AnimationLooped -= OnPlaybackEnded;
            _anim.TreeExiting -= OnVisualExiting;
            _playingAction = false;
            if (!exiting)
            {
                if (_hurtPending) PlayHurtAnimation();
                else PlayIdleAnimation();
            }
        }
    }
}
