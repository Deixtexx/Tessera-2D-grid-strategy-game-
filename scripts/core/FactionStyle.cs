using Godot;

public static class FactionStyle
{
    public static string GetName(UnitData.Faction team) => team == UnitData.Faction.Player ? "Синие" : "Красные";

    public static Color GetColor(UnitData.Faction team) =>
        team == UnitData.Faction.Player ? new Color("#76baff") : new Color("#ff857b");
}
