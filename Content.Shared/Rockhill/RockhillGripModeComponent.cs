using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared.Rockhill;

/// <summary>Selection lives on the actual held grip and dies with it.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class RockhillGripModeComponent : Component
{
    [AutoNetworkedField] public RockhillGripAction Action;
}

public readonly record struct RockhillGripModes(EntityUid Item, RockhillGripAction First,
    RockhillGripAction? Second, RockhillGripAction Selected)
{
    public RockhillGripAction? At(int index) => index switch
    {
        0 => First,
        1 => Second,
        _ => null,
    };
}

[Serializable, NetSerializable]
public sealed class RockhillSelectGripModeEvent(NetEntity item, RockhillGripAction action) : EntityEventArgs
{
    public readonly NetEntity Item = item;
    public readonly RockhillGripAction Action = action;
}
