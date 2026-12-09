using Godot;

[GlobalClass]
public partial class BuildWallEffect : AbilityEffect
{
    [Export] public BuildingData Wall { get; set; }

    public override int Apply(ICombatTarget target, Unit caster, Grid grid, Vector2I targetCell)
    {
        if (Wall != null && grid.TurnManager.CurrentTeam == caster.Team)
        {
            grid.TurnManager.TryPurchase(Wall.GoldCost,
                () => grid.Buildings.TryPlace(Wall, caster.Team, targetCell, playConstruction: true));
        }
        return 0;
    }
}
