using System;

public enum DamageSource { BasicAttack, Ability, Status }

public interface ICombatTarget
{
    UnitData.Faction Team { get; }
    int CurrentHealth { get; }
    int MaxHealth { get; }

    event Action HealthChanged;

    bool CanReceiveDamage(DamageSource source);
    int TakeDamage(int damage, DamageSource source);
    void SetSelected(bool selected);
}
