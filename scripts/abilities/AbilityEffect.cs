using Godot;
using System.Collections.Generic;

[GlobalClass]
public partial class AbilityEffect : Resource
{
    // Смещения относительно цели, куда применяется эффект.
    // По умолчанию только сама цель.
    public virtual IEnumerable<Vector2I> GetEffectOffsets()
    {
        yield return Vector2I.Zero;
    }

    public virtual int Apply(Unit target, Unit caster, UnitManager unitManager, Vector2I targetCell) => 0;
}
