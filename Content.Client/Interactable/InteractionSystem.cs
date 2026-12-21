using Content.Shared.Interaction;
using Robust.Client.Input;

namespace Content.Client.Interactable
{
    // TODO Remove Shared prefix
    public sealed partial class InteractionSystem : SharedInteractionSystem
    {
        [Dependency] private IInputManager _input = default!;

        protected override bool IgnoreLocalControlUse(EntityUid user, EntityUid target) =>
            _input.IsKeyDown(Keyboard.Key.Control) && IsRockhillHumanoidControlTarget(user, target);
    }
}
