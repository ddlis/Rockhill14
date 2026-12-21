using System.Numerics;
using Robust.Shared.GameStates;

namespace Content.Shared.Rockhill;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class RockhillDodgeMotionComponent : Component
{
    [AutoNetworkedField] public TimeSpan Until;
    [AutoNetworkedField] public EntityUid Frame;
    [AutoNetworkedField] public Vector2 Velocity;
}
