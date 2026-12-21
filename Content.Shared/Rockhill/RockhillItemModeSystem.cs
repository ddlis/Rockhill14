using System.Collections.Generic;
using System.Numerics;
using Content.Shared.DoAfter;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Wieldable.Components;
using Robust.Shared.GameStates;
using Robust.Shared.Network;
using Robust.Shared.Map;
using Robust.Shared.Serialization;

namespace Content.Shared.Rockhill;

/// <summary>Ordered authored item modes. The held item and its live grip choose the list.</summary>
[RegisterComponent]
public sealed partial class RockhillItemModesComponent : Component
{
    [DataField(required: true)] public List<RockhillItemMode> OneHand = new();
    [DataField] public List<RockhillItemMode> TwoHand = new();
    [DataField] public bool SectorSmash;
    public DoAfterId? PendingWindup;
}

[Serializable, NetSerializable]
public enum RockhillItemMode : byte
{
    Use,
    Strike,
    Smash,
}

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class RockhillItemModeMemoryComponent : Component
{
    [AutoNetworkedField] public byte Left;
    [AutoNetworkedField] public byte Right;
    // A change during a targeted wind-up invalidates that wind-up, even if the old slot is reselected.
    [AutoNetworkedField] public uint Revision;
    public override bool SendOnlyToOwner => true;
}

[Serializable, NetSerializable]
public sealed class RockhillSelectItemModeEvent(NetEntity item, string hand, bool wielded, byte index) : EntityEventArgs
{
    public readonly NetEntity Item = item;
    public readonly string Hand = hand;
    public readonly bool Wielded = wielded;
    public readonly byte Index = index;
}

[Serializable, NetSerializable]
public sealed partial class RockhillItemModeWindupEvent : DoAfterEvent
{
    [DataField] public uint ModeRevision;
    [DataField] public RockhillHitZone Aim;

    [DataField] public Vector2? SectorDirection;
    [DataField] public MapId SectorMap;

    public override DoAfterEvent Clone() => new RockhillItemModeWindupEvent
    {
        ModeRevision = ModeRevision, Aim = Aim, SectorDirection = SectorDirection, SectorMap = SectorMap,
    };
}

public sealed class RockhillItemModeSystem : EntitySystem
{
    private static readonly RockhillItemMode[] UseOnly = [RockhillItemMode.Use];
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private INetManager _net = default!;
    [Dependency] private SharedDoAfterSystem _doAfter = default!;
    public const int SlotCount = 4;

    public readonly record struct ActiveModes(EntityUid Item, string Hand, HandLocation Side, bool Wielded,
        IReadOnlyList<RockhillItemMode> Modes, int Selected)
    {
        public int Count => Math.Min(Modes.Count, SlotCount);
        public RockhillItemMode Current => Modes[Selected];
    }

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<RockhillCharacterStatsComponent, ComponentStartup>(OnStatsStartup);
        SubscribeNetworkEvent<RockhillSelectItemModeEvent>(OnSelect);
    }

    private void OnStatsStartup(Entity<RockhillCharacterStatsComponent> user, ref ComponentStartup args)
    {
        if (!_net.IsServer)
            return;

        // One ECS subscription owns initialization for both independent mode selections.
        EnsureComp<RockhillItemModeMemoryComponent>(user.Owner);
        EnsureComp<RockhillHandIntentStateComponent>(user.Owner);
    }

    private void OnSelect(RockhillSelectItemModeEvent args, EntitySessionEventArgs session)
    {
        if (!_net.IsServer || session.SenderSession.AttachedEntity is not { } user ||
            !TryGetEntity(args.Item, out var item) || item is not { } held)
            return;
        TrySelect(user, held, args.Hand, args.Wielded, args.Index);
    }

    public bool TrySelect(EntityUid user, EntityUid item, string hand, bool wielded, byte index)
    {
        if (!_net.IsServer || !TryGetActiveModes(user, out var modes) || modes.Item != item || modes.Hand != hand ||
            modes.Wielded != wielded || index >= modes.Count ||
            !TryComp<RockhillItemModeMemoryComponent>(user, out var memory))
            return false;

        var previous = modes.Side == HandLocation.Left ? memory.Left : memory.Right;
        if (previous == index)
            return true;
        if (modes.Side == HandLocation.Left)
            memory.Left = index;
        else
            memory.Right = index;
        memory.Revision++;
        Dirty(user, memory);
        if (TryComp<RockhillItemModesComponent>(item, out var profile) && profile.PendingWindup is { } pending)
            _doAfter.Cancel(pending);
        return true;
    }

    public void Select(EntityUid user, ActiveModes modes, byte index)
    {
        if (index >= modes.Count)
            return;
        if (_net.IsClient)
            RaiseNetworkEvent(new RockhillSelectItemModeEvent(GetNetEntity(modes.Item), modes.Hand, modes.Wielded, index));
        else
            TrySelect(user, modes.Item, modes.Hand, modes.Wielded, index);
    }

    public bool TryGetActiveModes(EntityUid user, out ActiveModes result)
    {
        result = default;
        if (!HasComp<RockhillCharacterStatsComponent>(user) || _hands.GetActiveHand(user) is not { } active ||
            !_hands.TryGetHand(user, active, out var hand) || !_hands.TryGetActiveItem(user, out var item) ||
            item is not { } held || HasComp<Content.Shared.Inventory.VirtualItem.VirtualItemComponent>(held))
            return false;

        var wielded = TryComp<WieldableComponent>(held, out var grip) && grip.Wielded;
        IReadOnlyList<RockhillItemMode> modes = UseOnly;
        if (TryComp<RockhillItemModesComponent>(held, out var profile))
        {
            var authored = wielded && profile.TwoHand.Count > 0 ? profile.TwoHand : profile.OneHand;
            if (authored.Count > 0)
                modes = authored;
        }
        var memory = CompOrNull<RockhillItemModeMemoryComponent>(user);
        var stored = hand.Value.Location == HandLocation.Left ? memory?.Left : memory?.Right;
        var selected = stored is { } slot && slot < Math.Min(modes.Count, SlotCount) ? slot : 0;
        result = new(held, active, hand.Value.Location, wielded, modes, selected);
        return true;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if (!_net.IsServer)
            return;

        // Native behavior: when a remembered slot does not exist on the active item/grip,
        // default to first and remember it instead of resurrecting an invalid selection later.
        var users = EntityQueryEnumerator<RockhillItemModeMemoryComponent>();
        while (users.MoveNext(out var uid, out var memory))
        {
            if (memory.Left == 0 && memory.Right == 0 || !TryGetActiveModes(uid, out var modes))
                continue;
            var stored = modes.Side == HandLocation.Left ? memory.Left : memory.Right;
            if (stored >= modes.Count)
                TrySelect(uid, modes.Item, modes.Hand, modes.Wielded, 0);
        }
    }
}
