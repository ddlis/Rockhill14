using System.Linq;
using Content.Shared.Body;
using Content.Shared.Humanoid.Prototypes;
using Content.Shared.Rockhill;
using Robust.Shared.Prototypes;

namespace Content.Client.Lobby.UI;

public sealed partial class HumanoidProfileEditor
{
    private void UpdateMarkings()
    {
        if (Profile == null)
        {
            return;
        }

        _markingsModel.SetOptionFilter(MedievalCharacterEditor
            ? static marking => RockhillMedievalHair.IsVisibleInEditor(marking, medieval: true)
            : static marking => RockhillMedievalHair.IsVisibleInEditor(marking, medieval: false));
        _markingsModel.OrganData = GetEditorMarkingData(Profile.Species);
        _markingsModel.OrganProfileData = _markingManager.GetProfileData(Profile.Species, Profile.Sex, Profile.Appearance.SkinColor, Profile.Appearance.EyeColor);
        _markingsModel.Markings = Profile.Appearance.Markings;
    }

    private Dictionary<ProtoId<OrganCategoryPrototype>, OrganMarkingData> GetEditorMarkingData(ProtoId<SpeciesPrototype> species)
    {
        var data = _markingManager.GetMarkingData(species);
        if (!MedievalCharacterEditor)
            return data;

        foreach (var category in data.Keys.ToArray())
        {
            var organ = data[category];
            organ.Layers = organ.Layers.Where(layer => !RockhillMedievalCharacter.IsStockUndergarmentLayer(layer)).ToHashSet();
            data[category] = organ;
        }
        return data;
    }

    private void OnMarkingChange()
    {
        if (Profile is null)
            return;

        Profile = Profile.WithCharacterAppearance(Profile.Appearance.WithMarkings(_markingsModel.Markings));
        ReloadProfilePreview();
        SetDirty();
    }
}
