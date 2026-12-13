using Godot;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Tessera.Online;

internal sealed class PotionController
{
    private readonly Grid _grid;
    private readonly Dictionary<Vector2I, (AnimatedSprite2D Sprite, int Turns)> _poisonPuddles = new();
    private SpriteFrames _potionFrames;

    public PotionController(Grid grid) => _grid = grid;

    internal void OnTurnStarted(UnitData.Faction team)
    {
        foreach (var station in _grid.Buildings.GetPlacedBuildings())
            if (station.Team == team) station.AdvanceBrewing();

        foreach (var (cell, puddle) in _poisonPuddles.ToArray())
        {
            if (puddle.Turns > 1)
                _poisonPuddles[cell] = (puddle.Sprite, puddle.Turns - 1);
            else
            {
                puddle.Sprite.QueueFree();
                _poisonPuddles.Remove(cell);
            }
        }
    }

    internal IEnumerable<Vector2I> GetArea(PotionData potion, Vector2I target) =>
        Grid.GetCellsInArea(potion.AreaAt(target).Intersection(_grid.BoardBounds));

    internal async Task<string> Execute(MatchAction action, UnitData.Faction team, Vector2I cell)
    {
        var anchor = new Vector2I(action.FromX, action.FromY);
        var station = _grid.Buildings.GetBuildingAt(anchor);
        if (station == null || station.CurrentHealth <= 0 || station.Team != team
            || station.Footprint.Position != anchor || station.Data.Potions.Count == 0)
            return "Выберите свою станцию зелий.";

        if (action.Kind == ActionKind.BrewPotion)
        {
            if (station.CurrentPotion != null) return "Котёл уже занят.";
            if ((uint)action.Slot >= (uint)station.Data.Potions.Count || station.Data.Potions[action.Slot] == null)
                return "Выберите рецепт зелья.";

            var recipe = station.Data.Potions[action.Slot];
            return _grid.TurnManager.TryPurchase(recipe.GoldCost, () => station.StartBrewing(action.Slot))
                ? null : "Не хватает золота для варки.";
        }

        var potion = station.TakePotion();
        if (potion == null) return "На станции ещё нет готового зелья.";
        if (!_grid.IsMatchAuthority && potion.Icon != null
            && !await AnimateThrow(potion.Icon, station.Position, _grid.MapToLocal(cell)))
            return "Бросок зелья прерван.";

        foreach (var target in GetArea(potion, cell))
        {
            var unit = _grid.UnitManager.GetUnitAt(target);
            int previousHealth = unit?.CurrentHealth ?? 0;
            potion.Apply(unit, team);
            if (_grid.IsMatchAuthority) continue;

            if (potion.Effect == PotionData.PotionEffect.Healing && unit?.CurrentHealth > previousHealth)
                unit.PlayPotionHeal();
            else if (potion.Effect == PotionData.PotionEffect.Poison)
                ShowPoisonPuddle(target, potion.Duration);
        }
        return null;
    }

    private void ShowPoisonPuddle(Vector2I cell, int turns)
    {
        if (_poisonPuddles.TryGetValue(cell, out var existing))
        {
            if (turns > existing.Turns) _poisonPuddles[cell] = (existing.Sprite, turns);
            return;
        }

        _potionFrames ??= GD.Load<SpriteFrames>("res://assets/sprites/effects/potion_effect_frames.tres");
        var sprite = new AnimatedSprite2D
        {
            Name = "PoisonPuddle",
            SpriteFrames = _potionFrames,
            Position = _grid.MapToLocal(cell),
            Scale = (Vector2)_grid.TileSet.TileSize / 64f,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest
        };
        _grid.AddChild(sprite);
        _grid.MoveChild(sprite, 0);
        sprite.Play("puddle");
        sprite.Frame = (cell.X * 3 + cell.Y * 5) % _potionFrames.GetFrameCount("puddle");
        _poisonPuddles.Add(cell, (sprite, turns));
    }

    private async Task<bool> AnimateThrow(Texture2D icon, Vector2 origin, Vector2 destination)
    {
        var bottle = new Sprite2D { Name = "ThrownPotion", Texture = icon, Position = origin, ZIndex = 12 };
        var vanished = new TaskCompletionSource();
        bottle.TreeExiting += () => vanished.TrySetResult();
        _grid.AddChild(bottle);

        var arrived = new TaskCompletionSource();
        var flight = bottle.CreateTween();
        flight.TweenMethod(Callable.From<float>(progress =>
        {
            bottle.Position = origin.Lerp(destination, progress) - new Vector2(0, 52 * Mathf.Sin(Mathf.Pi * progress));
            bottle.Rotation = Mathf.Tau * progress;
        }), 0f, 1f, 0.30f);
        flight.Finished += () => arrived.TrySetResult();
        bool landed = await Task.WhenAny(arrived.Task, vanished.Task) == arrived.Task;
        if (landed) bottle.QueueFree();
        return landed;
    }
}
