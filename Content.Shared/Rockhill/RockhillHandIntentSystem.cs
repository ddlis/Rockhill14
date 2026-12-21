using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Mobs.Components;
using Robust.Shared.GameStates;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Serialization;

namespace Content.Shared.Rockhill;

[Serializable, NetSerializable]
public enum RockhillHandIntent : byte
{
    Touch,
    Shove,
    Grab,
    Punch,
}

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class RockhillHandIntentStateComponent : Component
{
    [AutoNetworkedField] public RockhillHandIntent Selected;
    public TimeSpan NextShoveAt;
    public override bool SendOnlyToOwner => true;
}

[Serializable, NetSerializable]
public sealed class RockhillSelectHandIntentEvent(RockhillHandIntent intent) : EntityEventArgs
{
    public readonly RockhillHandIntent Intent = intent;
}

/// <summary>Server-only hand action after the regular click's access, range and action blocker checks.</summary>
public class RockhillHandIntentActionEvent(EntityUid target, RockhillHandIntent intent, HandLocation side) : EntityEventArgs
{
    public readonly EntityUid Target = target;
    public readonly RockhillHandIntent Intent = intent;
    public readonly HandLocation Side = side;
}

public sealed class RockhillBareTouchActionEvent(EntityUid target, HandLocation side)
    : RockhillHandIntentActionEvent(target, RockhillHandIntent.Touch, side);
public sealed class RockhillBareShoveActionEvent(EntityUid target, HandLocation side)
    : RockhillHandIntentActionEvent(target, RockhillHandIntent.Shove, side);
public sealed class RockhillBarePunchActionEvent(EntityUid target, HandLocation side)
    : RockhillHandIntentActionEvent(target, RockhillHandIntent.Punch, side);

public sealed class RockhillHandIntentSystem : EntitySystem
{
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private INetManager _net = default!;

    public override void Initialize()
    {
        SubscribeAllEvent<RockhillSelectHandIntentEvent>(OnSelect);
        SubscribeNetworkEvent<RockhillSelectGripModeEvent>(OnSelectGripMode);
    }

    private void OnSelect(RockhillSelectHandIntentEvent message, EntitySessionEventArgs args)
    {
        if (args.SenderSession.AttachedEntity is { } actor)
            ApplySelection(actor, message.Intent);
    }

    public RockhillHandIntent Selected(EntityUid actor) =>
        CompOrNull<RockhillHandIntentStateComponent>(actor)?.Selected ?? RockhillHandIntent.Touch;

    public bool TrySelect(EntityUid actor, RockhillHandIntent intent) =>
        _net.IsServer && ApplySelection(actor, intent);

    private bool ApplySelection(EntityUid actor, RockhillHandIntent intent)
    {
        if (!Enum.IsDefined(intent) || !TryComp<RockhillHandIntentStateComponent>(actor, out var state) ||
            !TryGetEmptyHand(actor, out _, out _))
            return false;
        if (state.Selected != intent)
        {
            state.Selected = intent;
            Dirty(actor, state);
        }
        return true;
    }

    public void Select(EntityUid actor, RockhillHandIntent intent)
    {
        if (_net.IsServer)
            TrySelect(actor, intent);
        else if (TryGetEmptyHand(actor, out _, out _))
            RaisePredictiveEvent(new RockhillSelectHandIntentEvent(intent));
    }

    private void OnSelectGripMode(RockhillSelectGripModeEvent message, EntitySessionEventArgs args)
    {
        if (_net.IsServer && args.SenderSession.AttachedEntity is { } actor &&
            TryGetEntity(message.Item, out var item))
            TrySelectGripMode(actor, item.Value, message.Action);
    }

    // Only true extremities get the native contextual surface strike.
    public static bool IsLimbSmashZone(RockhillHitZone zone) =>
        zone is RockhillHitZone.LeftArm or RockhillHitZone.RightArm or RockhillHitZone.LeftHand or RockhillHitZone.RightHand
            or RockhillHitZone.LeftLeg or RockhillHitZone.RightLeg or RockhillHitZone.LeftFoot or RockhillHitZone.RightFoot;

    internal static (RockhillGripAction First, RockhillGripAction? Second) GetAuthoredGripProfile(
        bool aggressive, RockhillHitZone zone)
    {
        if (!aggressive)
            return (RockhillGripAction.Upgrade, null);

        if (zone is RockhillHitZone.Chest or RockhillHitZone.Stomach)
            return (RockhillGripAction.Move, RockhillGripAction.Shove);

        return (RockhillGripAction.Move, IsLimbSmashZone(zone) ? RockhillGripAction.Smash : null);
    }

    public bool TryGetActiveGripModes(EntityUid actor, out RockhillGripModes profile)
    {
        profile = default;
        if (_hands.GetActiveItem(actor) is not { } held ||
            !TryComp<RockhillGripItemComponent>(held, out var grip) || grip.Holder != actor)
            return false;

        var (first, second) = GetAuthoredGripProfile(grip.Aggressive, grip.Zone);
        var selected = CompOrNull<RockhillGripModeComponent>(held)?.Action;
        profile = new RockhillGripModes(held, first, second,
            selected is { } action && (first == action || second == action) ? action : first);
        return true;
    }

    public bool TryGetActiveGripAction(EntityUid actor, out EntityUid item, out RockhillGripAction action)
    {
        var hasGrip = TryGetActiveGripModes(actor, out var profile);
        item = profile.Item;
        action = profile.Selected;
        return hasGrip;
    }

    public bool TrySelectGripMode(EntityUid actor, EntityUid item, RockhillGripAction action)
    {
        if (!_net.IsServer || !TryGetActiveGripModes(actor, out var profile) || item != profile.Item ||
            !(action == profile.First || action == profile.Second))
            return false;

        var state = EnsureComp<RockhillGripModeComponent>(item);
        if (state.Action != action)
        {
            state.Action = action;
            Dirty(item, state);
        }
        return true;
    }

    public void SelectGripMode(EntityUid actor, RockhillGripModes profile, RockhillGripAction action)
    {
        if (_net.IsServer)
            TrySelectGripMode(actor, profile.Item, action);
        else
            RaiseNetworkEvent(new RockhillSelectGripModeEvent(GetNetEntity(profile.Item), action));
    }

    public void ReleaseHeldGrip(EntityUid actor, EntityUid item)
    {
        if (_net.IsClient && TryComp<RockhillGripItemComponent>(item, out var grip) && grip.Holder == actor)
            RaiseNetworkEvent(new RockhillGripActionRequestEvent(GetNetEntity(item), RockhillGripAction.Release));
    }

    internal void DispatchGripWorldUse(EntityUid actor, EntityUid? target, EntityCoordinates coordinates)
    {
        if (!_net.IsServer || !TryGetActiveGripAction(actor, out var item, out var action) ||
            !_hands.CanUseActiveHandForRockhillWorldAction(actor) ||
            !_hands.IsRockhillHandUsable(actor, _hands.GetActiveHand(actor)) ||
            !TryComp<RockhillGripItemComponent>(item, out var grip) ||
            (action is (RockhillGripAction.Upgrade or RockhillGripAction.Shove) && target != grip.Target))
            return;

        RaiseLocalEvent(actor, new RockhillGripWorldUseEvent(item, action, target, coordinates));
    }

    public bool RoutesMobClick(EntityUid actor, EntityUid? target) =>
        target is { } victim && HasComp<MobStateComponent>(victim) && HasComp<RockhillVitalityComponent>(actor) &&
        (!_net.IsServer || HasComp<ActorComponent>(actor)) && _hands.GetActiveItem(actor) == null;

    private bool TryGetEmptyHand(EntityUid actor, out string? handId, out HandLocation side)
    {
        handId = _hands.GetActiveHand(actor);
        side = default;
        if (handId == null || !_hands.TryGetHand(actor, handId, out var hand) || _hands.GetActiveItem(actor) != null)
            return false;

        side = hand.Value.Location;
        return true;
    }

    internal void Dispatch(EntityUid actor, EntityUid target)
    {
        if (!_net.IsServer || !RoutesMobClick(actor, target) || !_hands.CanUseActiveHandForRockhillWorldAction(actor) ||
            !TryComp<RockhillHandIntentStateComponent>(actor, out var state) ||
            !TryGetEmptyHand(actor, out var handId, out var side) || !_hands.IsRockhillHandUsable(actor, handId))
            return;

        switch (state.Selected)
        {
            case RockhillHandIntent.Touch:
                RaiseLocalEvent(actor, new RockhillBareTouchActionEvent(target, side));
                break;
            case RockhillHandIntent.Shove:
                RaiseLocalEvent(actor, new RockhillBareShoveActionEvent(target, side));
                break;
            case RockhillHandIntent.Grab:
                RaiseLocalEvent(actor, new RockhillHandIntentActionEvent(target, state.Selected, side));
                break;
            case RockhillHandIntent.Punch:
                RaiseLocalEvent(actor, new RockhillBarePunchActionEvent(target, side));
                break;
        }
    }
}
