using Godot;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

public partial class Unit : Node2D
{
    [Export] public UnitData Data { get; set; }

    public Vector2I GridPosition { get; set; }
    public int CurrentHealth { get; private set; }

    public event Action<Unit, Vector2I, Vector2I> UnitMoved;
    public event Action<Unit> UnitDied;

    // статусы юнита
    private List<StatusInstance> _statuses = new();

    private Sprite2D _selectionFrame;

    private Sprite2D _teamFrame;

    private AnimatedSprite2D _anim;

    public override void _Ready()
    {
        _selectionFrame = GetNode<Sprite2D>("SelectionFrame");
        _teamFrame = GetNode<Sprite2D>("TeamFrame");
        _selectionFrame.Visible = false;

        _anim = GetNode<AnimatedSprite2D>("Visual"); // Имя твоего узла с анимациями

        if (Data != null && Data.Visuals != null)
        {
            _anim.SpriteFrames = Data.Visuals;
            CurrentHealth = Data.MaxHealth;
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

    public int TakeDamage(int damage)
    {
        int finalDamage = damage;
        foreach (var passive in Data.Passives)
            finalDamage = passive.ModifyIncomingDamage(finalDamage, this);

        CurrentHealth -= finalDamage;
        GD.Print($"{Data.UnitName}: -{finalDamage} HP, осталось {CurrentHealth}/{Data.MaxHealth}");

        if (CurrentHealth <= 0)
        {
            UnitDied?.Invoke(this);
            QueueFree();
        }

        return finalDamage; // возвращаем фактический урон
    }

    public void Heal(int amount)
    {
        CurrentHealth = Mathf.Min(CurrentHealth + amount, Data.MaxHealth);
        GD.Print($"{Data.UnitName}: +{amount} HP, теперь {CurrentHealth}/{Data.MaxHealth}");
    }

    public void ApplyStatus(StatusInstance status)
    {
        // Ищем существующий статус того же типа
        var existing = _statuses.Find(s => s.Type == status.Type);

        if (existing != null)
        {
            // Не стакаем, но обновляем длительность до максимума
            existing.RemainingTurns = Mathf.Max(existing.RemainingTurns, status.RemainingTurns);
            // Для яда/огня можно также обновить Power до максимума
            existing.Power = Mathf.Max(existing.Power, status.Power);
            GD.Print($"{Data.UnitName}: статус {status.Type} обновлён до {existing.RemainingTurns} ходов");
        }
        else
        {
            _statuses.Add(status);
            GD.Print($"{Data.UnitName} получил статус {status.Type} на {status.RemainingTurns} ходов");
        }
    }

    public void TickStatuses()
    {
        foreach (var status in _statuses.ToArray())
        {
            switch (status.Type)
            {
                case StatusEffect.StatusType.Poison:
                    TakeDamage(status.Power);
                    GD.Print($"{Data.UnitName}: яд наносит {status.Power} урона");
                    break;
                case StatusEffect.StatusType.Burn:
                    TakeDamage(status.Power);
                    GD.Print($"{Data.UnitName}: огонь наносит {status.Power} урона");
                    break;
                case StatusEffect.StatusType.Stun:
                    GD.Print($"{Data.UnitName} оглушён");
                    break;
            }
            status.RemainingTurns--;
            if (status.RemainingTurns <= 0)
                _statuses.Remove(status);
        }
    }

    public bool IsStunned() => _statuses.Exists(s => s.Type == StatusEffect.StatusType.Stun);

    public int GetStunRemainingTurns()
    {
        var stun = _statuses.Find(s => s.Type == StatusEffect.StatusType.Stun);
        return stun?.RemainingTurns ?? 0;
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

    private void PlayIdleAnimation()
    {
        if (_anim.SpriteFrames.HasAnimation("idle"))
        {
            _anim.Play("idle");
        }
    }

    public Task<bool> PlayAttackAnimationAsync() => PlayActionAnimationAsync("attack");

    public async Task<bool> PlayActionAnimationAsync(string animation, int impactFrame = 0, Action onImpact = null)
    {
        var frames = _anim.SpriteFrames;
        if (string.IsNullOrWhiteSpace(animation))
        {
            onImpact?.Invoke();
            return true;
        }

        if (!frames.HasAnimation(animation) || frames.GetFrameCount(animation) == 0
            || frames.GetAnimationSpeed(animation) <= 0 || _anim.SpeedScale <= 0)
        {
            GD.PushWarning($"{Data.UnitName}: анимация «{animation}» недоступна.");
            onImpact?.Invoke();
            return true;
        }

        int frame = Mathf.Clamp(impactFrame, 0, frames.GetFrameCount(animation) - 1);
        if (onImpact != null && frame != impactFrame)
            GD.PushWarning($"{Data.UnitName}: кадр {impactFrame} вне анимации «{animation}», используется кадр {frame}.");

        var completed = new TaskCompletionSource<bool>();
        bool applied = false;
        bool exiting = false;

        void ApplyImpact()
        {
            if (applied || onImpact == null) return;
            applied = true;
            try { onImpact(); }
            catch (Exception exception) { completed.TrySetException(exception); }
        }

        void OnFrameChanged()
        {
            if (_anim.Animation == animation && _anim.Frame >= frame)
                ApplyImpact();
        }

        void OnPlaybackEnded()
        {
            ApplyImpact();
            completed.TrySetResult(true);
        }

        void OnVisualExiting()
        {
            exiting = true;
            completed.TrySetResult(false);
        }

        _anim.Stop();
        _anim.FrameChanged += OnFrameChanged;
        _anim.AnimationFinished += OnPlaybackEnded;
        _anim.AnimationLooped += OnPlaybackEnded;
        _anim.TreeExiting += OnVisualExiting;

        try
        {
            _anim.Play(animation);
            OnFrameChanged(); // Первый кадр может не вызвать FrameChanged.
            return await completed.Task;
        }
        finally
        {
            _anim.FrameChanged -= OnFrameChanged;
            _anim.AnimationFinished -= OnPlaybackEnded;
            _anim.AnimationLooped -= OnPlaybackEnded;
            _anim.TreeExiting -= OnVisualExiting;
            if (!exiting) PlayIdleAnimation();
        }
    }
}
