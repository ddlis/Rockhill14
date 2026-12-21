using Robust.Shared.Serialization;

namespace Content.Shared.Rockhill;

/// <summary>Directed to the held entity when it explicitly uses the pull-alert Resist action.</summary>
public sealed class RockhillGripResistRequestedEvent : EntityEventArgs
{
    public bool Released;
}

[Serializable, NetSerializable]
public enum RockhillGripAction : byte
{
    Upgrade,
    Release,
    Move,
    Shove,
    Smash,
}

[Serializable, NetSerializable]
public sealed class RockhillGripActionRequestEvent(NetEntity grip, RockhillGripAction action) : EntityEventArgs
{
    public readonly NetEntity Grip = grip;
    public readonly RockhillGripAction Action = action;
}
