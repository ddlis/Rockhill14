using Robust.Shared.Serialization;

namespace Content.Shared.Rockhill;

[Serializable, NetSerializable]
public sealed class RockhillSurrenderEvent(NetEntity actor, uint episode) : EntityEventArgs
{
    public readonly NetEntity Actor = actor;
    public readonly uint Episode = episode;
}
