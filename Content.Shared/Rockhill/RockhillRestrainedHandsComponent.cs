using Robust.Shared.GameStates;

namespace Content.Shared.Rockhill;

/// <summary>Hands temporarily held by an opposing grip, independent of arm injuries.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class RockhillRestrainedHandsComponent : Component
{
    [AutoNetworkedField] public bool Left;
    [AutoNetworkedField] public bool Right;
}
