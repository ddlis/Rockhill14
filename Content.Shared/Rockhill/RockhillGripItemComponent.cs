using Robust.Shared.GameStates;

namespace Content.Shared.Rockhill;

/// <summary>A reserved hand holding one precise zone on a nearby Rockhill character.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class RockhillGripItemComponent : Component
{
    [AutoNetworkedField] public EntityUid Holder;
    [AutoNetworkedField] public EntityUid Target;
    [AutoNetworkedField] public RockhillHitZone Zone;
    [AutoNetworkedField] public bool Aggressive;
}
