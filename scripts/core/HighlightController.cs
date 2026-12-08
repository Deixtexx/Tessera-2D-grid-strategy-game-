using Godot;
using System.Collections.Generic;

public class HighlightController
{
    private readonly TileMapLayer _moveLayer;
    private readonly TileMapLayer _attackLayer;
    private readonly TileMapLayer _previewLayer;
    private readonly TileMapLayer _abilityRangeLayer;

    private readonly int _moveSourceId, _attackSourceId, _previewSourceId, _abilityRangeSourceId;
    private readonly Vector2I _moveAtlas, _attackAtlas, _previewAtlas, _abilityRangeAtlas;

    public HighlightController(
        TileMapLayer moveLayer, int moveSourceId, Vector2I moveAtlas,
        TileMapLayer attackLayer, int attackSourceId, Vector2I attackAtlas,
        TileMapLayer previewLayer, int previewSourceId, Vector2I previewAtlas,
        TileMapLayer abilityRangeLayer, int abilityRangeSourceId, Vector2I abilityRangeAtlas)
    {
        _moveLayer = moveLayer;
        _moveSourceId = moveSourceId;
        _moveAtlas = moveAtlas;

        _attackLayer = attackLayer;
        _attackSourceId = attackSourceId;
        _attackAtlas = attackAtlas;

        _previewLayer = previewLayer;
        _previewSourceId = previewSourceId;
        _previewAtlas = previewAtlas;

        _abilityRangeLayer = abilityRangeLayer;
        _abilityRangeSourceId = abilityRangeSourceId;
        _abilityRangeAtlas = abilityRangeAtlas;
    }

    public void ShowMoveCells(IEnumerable<Vector2I> cells) =>
        DrawCells(_moveLayer, _moveSourceId, _moveAtlas, cells);

    public void ShowAttackCells(IEnumerable<Vector2I> cells) =>
        DrawCells(_attackLayer, _attackSourceId, _attackAtlas, cells);

    public void ShowAbilityRange(IEnumerable<Vector2I> cells) =>
        DrawCells(_abilityRangeLayer, _abilityRangeSourceId, _abilityRangeAtlas, cells);

    public void ShowPreviewCells(IEnumerable<Vector2I> cells)
    {
        ClearPreview();
        DrawCells(_previewLayer, _previewSourceId, _previewAtlas, cells);
    }

    public void ClearPreview() => _previewLayer?.Clear();

    public void ClearAll()
    {
        _moveLayer?.Clear();
        _attackLayer?.Clear();
        ClearPreview();
        _abilityRangeLayer?.Clear();
    }

    private static void DrawCells(TileMapLayer layer, int sourceId, Vector2I atlas, IEnumerable<Vector2I> cells)
    {
        if (layer == null) return;
        foreach (var cell in cells)
            layer.SetCell(cell, sourceId, atlas);
    }
}
