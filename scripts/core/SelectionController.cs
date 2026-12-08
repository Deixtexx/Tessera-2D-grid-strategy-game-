using Godot;
using System;

public class SelectionController
{
    public ICombatTarget SelectedTarget { get; private set; }
    public Unit SelectedUnit => SelectedTarget as Unit;
    public AbilityData SelectedAbility { get; private set; }
    public InteractionMode Mode { get; private set; } = InteractionMode.Move;

    public event Action SelectionChanged;

    public void Select(ICombatTarget target)
    {
        if (GodotObject.IsInstanceValid(SelectedTarget as GodotObject))
        {
            SelectedTarget.HealthChanged -= OnSelectedHealthChanged;
            SelectedTarget.SetSelected(false);
        }

        SelectedTarget = target;
        if (SelectedTarget != null)
        {
            SelectedTarget.HealthChanged += OnSelectedHealthChanged;
            SelectedTarget.SetSelected(true);
        }

        SelectedAbility = null;
        Mode = InteractionMode.Move;
        SelectionChanged?.Invoke();
    }

    public void Deselect() => Select(null);

    private void OnSelectedHealthChanged()
    {
        if (SelectedTarget?.CurrentHealth <= 0)
            Deselect();
    }

    public void SelectAbility(AbilityData ability)
    {
        if (SelectedUnit == null) return;
        SelectedAbility = ability;
        Mode = InteractionMode.Ability;
        SelectionChanged?.Invoke();
    }

    public void SetMode(InteractionMode mode)
    {
        Mode = mode;
        if (mode != InteractionMode.Ability) SelectedAbility = null;
        SelectionChanged?.Invoke();
    }
}

public enum InteractionMode { Move, Attack, Ability }
