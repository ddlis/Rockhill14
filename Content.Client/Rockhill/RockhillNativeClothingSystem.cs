using Content.Client.Clothing;
using Content.Shared.Body;
using Content.Shared.Clothing;
using Content.Shared.Humanoid;
using Content.Shared.Rockhill;
using Robust.Shared.Enums;
using Robust.Shared.Prototypes;

namespace Content.Client.Rockhill;

public sealed partial class RockhillNativeClothingSystem : EntitySystem
{
    private static readonly ProtoId<OrganCategoryPrototype> Torso = "Torso";

    internal const string MaleState = "equipped-male-Human";
    internal const string FemaleState = "equipped-female-Human";

    [Dependency] private BodySystem _body = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<RockhillNativeClothingVisualsComponent, GetEquipmentVisualsEvent>(
            OnGetVisuals, after: [typeof(ClientClothingSystem)]);
    }

    private void OnGetVisuals(Entity<RockhillNativeClothingVisualsComponent> ent, ref GetEquipmentVisualsEvent args)
    {
        if (VisualSex(args.Equipee) != Sex.Female)
            return;

        // The ordinary clothing system supplies independent copies for this render.
        foreach (var (_, layer) in args.Layers)
        {
            if (layer.State == MaleState)
                layer.State = FemaleState;
        }
    }

    private Sex VisualSex(EntityUid wearer)
    {
        // The preview doll receives appearance data on its organs but is not a station-spawned profile.
        // The same visible torso profile gives the right result in-world and in the character editor.
        foreach (var organ in _body.EnumerateOrgans<VisualOrganComponent>(wearer))
        {
            if (organ.Comp1.Category == Torso)
                return organ.Comp2.Profile.Sex;
        }

        return CompOrNull<HumanoidProfileComponent>(wearer)?.Sex ?? Sex.Unsexed;
    }
}
