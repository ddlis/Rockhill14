using System.Numerics;
using Content.Shared.Rockhill;
using Robust.Client.Graphics;
using Robust.Client.UserInterface.Controls;

namespace Content.Client.UserInterface.Systems.Rockhill;

public sealed partial class RockhillRail
{
    private sealed record ItemModeCell(ContainerButton Button, TextureRect Label, TextureRect Selection, Texture? EmptyHandTexture, string EmptyHandTooltip);
    private readonly ItemModeCell?[] _itemModeCells = new ItemModeCell?[RockhillItemModeSystem.SlotCount];
    private readonly Dictionary<string, Texture?> _itemModeArt = new();

    private static int ItemModeCellIndex(string key) => key switch
    {
        "touch" => 0, "shove" => 1, "grab" => 2, "punch" => 3,
        _ => -1,
    };

    private void RegisterItemModeCell(string key, ContainerButton button, TextureRect glyph, string desc)
    {
        var index = ItemModeCellIndex(key);
        if (index < 0)
            return;
        var overlay = Art("item-modes/intentselected", new Vector2(32, 16));
        overlay.Texture = ItemModeArt("intentselected");
        overlay.Visible = false;
        button.AddChild(overlay);
        overlay.SetPositionInParent(0);
        _itemModeCells[index] = new(button, glyph, overlay, glyph.Texture, desc);
    }

    private Texture? ItemModeArt(string state)
    {
        if (_itemModeArt.TryGetValue(state, out var cached))
            return cached;
        var atlas = LoadHudTexture($"item-modes/{state}");
        return _itemModeArt[state] = atlas == null ? null :
            new AtlasTexture(atlas, UIBox2.FromDimensions(new Vector2(0, 16), new Vector2(32, 16)));
    }

    private bool HandleItemModeCell(string key)
    {
        var index = ItemModeCellIndex(key);
        if (index < 0 || _players.LocalEntity is not { } owner)
            return false;
        if (HandleGripModeCell(owner, index))
            return true;

        var system = _entities.System<RockhillItemModeSystem>();
        if (!system.TryGetActiveModes(owner, out var modes))
        {
            _entities.System<RockhillHandIntentSystem>().Select(owner, (RockhillHandIntent) index);
            return false; // Keep the original empty-hand help text beneath the cells.
        }
        if (index < modes.Count)
        {
            system.Select(owner, modes, (byte) index);
            _altIntentMenu.Visible = false;
            var description = Loc.GetString($"rockhill-rail-item-mode-{modes.Modes[index].ToString().ToLowerInvariant()}");
            ModeInfo.SetMessage(Robust.Shared.Utility.FormattedMessage.FromUnformatted(description));
            ModeInfo.ToolTip = description;
            ModeHelp.Visible = true;
            _openMode = $"item-mode-{index}";
        }

        return true;
    }

    internal void RefreshItemModeCells(EntityUid owner)
    {
        if (RefreshGripModeCells(owner))
            return;

        var hasItem = _entities.System<RockhillItemModeSystem>().TryGetActiveModes(owner, out var modes);
        for (var index = 0; index < _itemModeCells.Length; index++)
        {
            if (_itemModeCells[index] is not { } cell)
                continue;
            if (!hasItem)
            {
                cell.Label.Texture = cell.EmptyHandTexture;
                cell.Selection.Visible = index == (int) _entities.System<RockhillHandIntentSystem>().Selected(owner);
                cell.Button.Disabled = false;
                cell.Button.ToolTip = cell.EmptyHandTooltip;
                continue;
            }

            var present = index < modes.Count;
            cell.Selection.Visible = present && index == modes.Selected;
            cell.Button.Disabled = !present;
            var mode = present ? modes.Modes[index].ToString().ToLowerInvariant() : null;
            cell.Label.Texture = mode == null ? null : ItemModeArt($"in{mode}");
            cell.Button.ToolTip = mode == null ? null : Loc.GetString($"rockhill-rail-item-mode-{mode}");
        }
    }

    internal bool IsItemModeCellSelected(int index) => _itemModeCells[index]?.Selection.Visible == true;
}
