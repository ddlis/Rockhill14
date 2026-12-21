using Robust.Shared.Serialization;

namespace Content.Shared.Rockhill;

[Serializable, NetSerializable]
public sealed class RockhillSelectStrongIntentEvent(NetEntity actor, bool enabled) : EntityEventArgs
{
    public readonly NetEntity Actor = actor;
    public readonly bool Enabled = enabled;
}
