using System.Numerics;
using Robust.Shared.Serialization;

namespace Content.Shared.Rockhill;

/// <summary>Short presentation-only cue, sent by the server to the injured character's owner.</summary>
[Serializable, NetSerializable]
public sealed class RockhillImpactFeedbackEvent(NetEntity target, byte flash, byte shake, Vector2 direction) : EntityEventArgs
{
    public readonly NetEntity Target = target;
    public readonly byte Flash = flash;
    public readonly byte Shake = shake;
    public readonly Vector2 Direction = direction;
}
