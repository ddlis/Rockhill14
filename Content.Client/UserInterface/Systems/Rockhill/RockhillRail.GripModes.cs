using Content.Client.Hands.Systems;
using Content.Shared.Rockhill;
using Robust.Shared.Utility;

namespace Content.Client.UserInterface.Systems.Rockhill;

public sealed partial class RockhillRail
{
    private (EntityUid Item, RockhillGripAction First, RockhillGripAction? Second)? _renderedGrip;

    private HandsSystem? _gripHands;

    private void SubscribeRockhillHandEvents()
    {
        if (_gripHands != null || !_entities.TrySystem<HandsSystem>(out var hands))
            return;
        _gripHands = hands;
        hands.OnPlayerSetActiveHand += OnRockhillActiveHandChanged;
    }

    private void OnRockhillActiveHandChanged(string? _)
    {
        if (_players.LocalEntity is not { } owner)
            return;

        RefreshHands(owner);
        RefreshItemModeCells(owner);
    }

    private bool TrySelectDisplayedGrip(HandVisual hand)
    {
        if (hand.Shown is not { } item || OwnedDisplayedGrip(item) is not { } grip)
            return false;

        return _entities.System<HandsSystem>().UISelectRockhillGrip(grip.Holder, item);
    }

    private bool HandleGripModeCell(EntityUid owner, int index)
    {
        var intents = _entities.System<RockhillHandIntentSystem>();
        if (!intents.TryGetActiveGripModes(owner, out var modes))
        {
            if (_renderedGrip == null)
                return false;
            RefreshItemModeCells(owner);
            return true;
        }

        if (_renderedGrip != (modes.Item, modes.First, modes.Second))
        {
            RefreshGripModeCells(owner);
            return true;
        }

        if (modes.At(index) is { } action)
        {
            intents.SelectGripMode(owner, modes, action);
            var description = GripModeDescription(action);
            _altIntentMenu.Visible = false;
            ModeInfo.SetMessage(FormattedMessage.FromUnformatted(description));
            ModeInfo.ToolTip = description;
            ModeHelp.Visible = true;
            _openMode = "grip-mode";
        }

        return true;
    }

    internal bool RefreshGripModeCells(EntityUid owner)
    {
        var intents = _entities.System<RockhillHandIntentSystem>();
        if (!intents.TryGetActiveGripModes(owner, out var modes))
        {
            SetRenderedGrip(null);
            return false;
        }

        SetRenderedGrip((modes.Item, modes.First, modes.Second));
        for (var i = 0; i < _itemModeCells.Length; i++)
        {
            if (_itemModeCells[i] is not { } cell)
                continue;
            var action = modes.At(i);
            cell.Button.Disabled = action == null;
            cell.Selection.Visible = action == modes.Selected;
            cell.Label.Texture = action is { } active ? ItemModeArt(GripModeIcon(active)) : null;
            cell.Button.ToolTip = action is { } visible ? GripModeDescription(visible) : null;
        }

        return true;
    }

    private void SetRenderedGrip((EntityUid Item, RockhillGripAction First, RockhillGripAction? Second)? profile)
    {
        if (_renderedGrip == profile)
            return;
        _renderedGrip = profile;
        if (_openMode == "grip-mode")
        {
            _openMode = null;
            ModeHelp.Visible = false;
        }
    }

    private static string GripModeIcon(RockhillGripAction action) => action switch
    {
        RockhillGripAction.Upgrade => "ingrab",
        RockhillGripAction.Shove => "intackle",
        RockhillGripAction.Smash => "insmash",
        _ => "inmove",
    };

    private static string GripModeDescription(RockhillGripAction action) => Loc.GetString(action switch
    {
        RockhillGripAction.Upgrade => "rockhill-grip-ui-upgrade",
        RockhillGripAction.Shove => "rockhill-grip-ui-shove",
        RockhillGripAction.Smash => "rockhill-grip-ui-smash",
        _ => "rockhill-grip-ui-move",
    });

    private bool TryReleaseDisplayedGrip(HandVisual hand)
    {
        if (hand.Shown is not { } item || OwnedDisplayedGrip(item) is not { } grip)
            return false;
        _entities.System<RockhillHandIntentSystem>().ReleaseHeldGrip(grip.Holder, item);
        return true;
    }

    private RockhillGripItemComponent? OwnedDisplayedGrip(EntityUid? item) =>
        _players.LocalEntity is { } owner && item is { } held &&
        _entities.TryGetComponent<RockhillGripItemComponent>(held, out var grip) && grip.Holder == owner ? grip : null;

    private void UpdateGripHandInteraction(HandVisual visual, RockhillGripItemComponent? grip)
    {
        visual.Pane.MouseFilter = grip != null ? MouseFilterMode.Pass : MouseFilterMode.Ignore;
        if (grip == null)
        {
            visual.Pane.ToolTip = null;
            return;
        }

        var key = grip.Zone switch
        {
            RockhillHitZone.LeftHand => "rockhill-rail-zone-left-hand",
            RockhillHitZone.RightHand => "rockhill-rail-zone-right-hand",
            RockhillHitZone.LeftFoot => "rockhill-rail-zone-left-foot",
            RockhillHitZone.RightFoot => "rockhill-rail-zone-right-foot",
            _ => InjuryZoneName(grip.Zone),
        };
        visual.Pane.ToolTip = Loc.GetString("rockhill-grip-ui-release", ("zone", Loc.GetString(key)));
    }
}
