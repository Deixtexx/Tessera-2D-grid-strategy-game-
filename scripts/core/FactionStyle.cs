using Godot;

public static class FactionStyle
{
    public static string GetName(UnitData.Faction team) => team == UnitData.Faction.Player ? "Синие" : "Красные";

    public static Color GetColor(UnitData.Faction team) =>
        team == UnitData.Faction.Player ? new Color("#76baff") : new Color("#ff857b");
    public static Color HealthColor(ICombatTarget target)
    {
        float fraction = target.CurrentHealth / (float)target.MaxHealth;
        return fraction <= 0.25f ? new Color("#ff757a")
            : fraction <= 0.55f ? new Color("#ffc66b")
            : new Color("#83e7a5");
    }
}
