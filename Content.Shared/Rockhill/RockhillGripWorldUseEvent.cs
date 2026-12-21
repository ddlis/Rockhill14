using Robust.Shared.Map;

namespace Content.Shared.Rockhill;

/// <summary>Ordinary validated server world click while the user has a genuine grip in the active hand.</summary>
public sealed class RockhillGripWorldUseEvent(EntityUid grip, RockhillGripAction action, EntityUid? target, EntityCoordinates coordinates)
    : EntityEventArgs
{
    public readonly EntityUid Grip = grip;
    public readonly RockhillGripAction Action = action;
    public readonly EntityUid? Target = target;
    public readonly EntityCoordinates Coordinates = coordinates;
}
