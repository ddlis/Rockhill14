using Robust.Shared.Serialization;

namespace Content.Shared.Rockhill;

[Serializable, NetSerializable]
public sealed class RockhillSelectDodgeEvent(NetEntity actor, bool enabled) : EntityEventArgs
{
    public readonly NetEntity Actor = actor;
    public readonly bool Enabled = enabled;
}

public sealed class RockhillIncomingMeleeEvent(EntityUid attacker) : EntityEventArgs
{
    public readonly EntityUid Attacker = attacker;
    public bool Dodged;
}
