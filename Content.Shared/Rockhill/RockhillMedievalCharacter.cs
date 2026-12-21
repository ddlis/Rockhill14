using System.Collections.Generic;
using System.Linq;
using Content.Shared.Body;
using Content.Shared.Humanoid.Markings;
using Robust.Shared.Prototypes;
using Content.Shared.Humanoid;
using Content.Shared.Preferences;

namespace Content.Shared.Rockhill;

/// <summary>Creates an effective Rockhill appearance without modifying a saved character in place.</summary>
public static class RockhillMedievalCharacter
{
    public static bool IsStockUndergarmentLayer(HumanoidVisualLayers layer) =>
        layer is HumanoidVisualLayers.UndergarmentTop or HumanoidVisualLayers.UndergarmentBottom;

    public static HumanoidCharacterProfile CreateRandom() =>
        ForPlay(HumanoidCharacterProfile.RandomWithSpecies(HumanoidCharacterProfile.DefaultSpecies.Id));

    public static HumanoidCharacterProfile ForPlay(HumanoidCharacterProfile profile)
    {
        if (profile.Species != HumanoidCharacterProfile.DefaultSpecies)
        {
            var human = HumanoidCharacterProfile.DefaultWithSpecies(sex: profile.Sex);
            profile = profile.WithSpecies(HumanoidCharacterProfile.DefaultSpecies.Id)
                .WithCharacterAppearance(human.Appearance);
        }

        var markings = profile.Appearance.Markings;
        Dictionary<ProtoId<OrganCategoryPrototype>, Dictionary<HumanoidVisualLayers, List<Marking>>>? visible = null;
        foreach (var (organ, layers) in markings)
        {
            var removeUnderwear = layers.Keys.Any(IsStockUndergarmentLayer);
            var hair = layers.TryGetValue(HumanoidVisualLayers.Hair, out var styles)
                ? RockhillMedievalHair.Project(styles)
                : null;
            if (!removeUnderwear && hair == null)
                continue;

            visible ??= new(markings);
            var projected = layers.Where(layer => !IsStockUndergarmentLayer(layer.Key))
                .ToDictionary(layer => layer.Key, layer => layer.Value);
            if (hair is { Count: 0 })
                projected.Remove(HumanoidVisualLayers.Hair);
            else if (hair != null)
                projected[HumanoidVisualLayers.Hair] = hair;
            visible[organ] = projected;
        }

        return visible == null ? profile : profile.WithCharacterAppearance(profile.Appearance.WithMarkings(visible));
    }
}
