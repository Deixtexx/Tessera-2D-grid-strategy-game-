using Godot;

public partial class SphereVisual : AnimatedSprite2D
{
    public override void _Ready()
    {
        var team = GetParent<Building>().Team;
        Play(team == UnitData.Faction.Player ? "blue_idle" : "red_idle");
    }
}
