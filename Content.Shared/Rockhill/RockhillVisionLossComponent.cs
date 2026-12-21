using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared.Rockhill;

[Flags]
[Serializable, NetSerializable]
public enum RockhillEyeLoss : byte
{
    None = 0,
    Left = 1,
    Right = 2,
    Both = Left | Right,
}

/// <summary>Actual sided wound state and loss of the paired eye organ, not the local damage tint.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class RockhillVisionLossComponent : Component
{
    [AutoNetworkedField] public RockhillEyeLoss EyesLost;
    [AutoNetworkedField] public bool PairedOrganMissing;

    public bool IsBlind => PairedOrganMissing || EyesLost == RockhillEyeLoss.Both;
    public override bool SendOnlyToOwner => true;
}
