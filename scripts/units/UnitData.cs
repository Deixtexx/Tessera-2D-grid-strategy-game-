using Godot;

[GlobalClass]
public partial class UnitData : Resource
{
    public enum MovementType
    {
        Ground,   // ходит по земле, учитывает стоимость
        Flying,   // игнорирует стоимость рельефа и перелетает стены
        Water     // ходит только по воде (задел на будущее)
    }

    [Export] public string UnitName { get; set; } = "Unit";
    [Export] public string RecruitName { get; set; } = "";
    [Export(PropertyHint.Range, "0,500,1,or_greater")]
    public int GoldCost { get; set; } = 40;
    [Export(PropertyHint.Range, "0,50,1,or_greater")]
    public int MaxPerTeam { get; set; }

    public string RecruitDisplayName => string.IsNullOrEmpty(RecruitName) ? UnitName : RecruitName;

    [Export] public int MoveAPCostPerCell { get; set; } = 1;
    [Export] public MovementType Movement { get; set; } = MovementType.Ground;

    [Export] public SpriteFrames Visuals { get; set; }

    public enum Faction { Player, Enemy }

    [Export] public Faction Team { get; set; } = Faction.Player;

    // --- Атака ---
    [Export] public int AttackDamage { get; set; } = 10;
    [Export] public int AttackAPCost { get; set; } = 3;
    // -1 — урон после завершения анимации, 0 — первый кадр.
    [Export(PropertyHint.Range, "-1,30,1,or_greater")]
    public int AttackImpactFrame { get; set; } = -1;
    [Export] public ActionSounds AttackSounds { get; set; }
    [Export] public int MaxHealth { get; set; } = 30;

    // Паттерн атаки: смещения относительно позиции юнита
    [Export]
    public Godot.Collections.Array<Vector2I> AttackPattern { get; set; } = new()
    {
        Vector2I.Right, Vector2I.Left, Vector2I.Up, Vector2I.Down
    };

    [Export] public Godot.Collections.Array<AbilityData> Abilities { get; set; } = new();

    [Export] public Godot.Collections.Array<PassiveAbility> Passives { get; set; } = new();
}
