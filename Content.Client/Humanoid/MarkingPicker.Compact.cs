using System.Linq;
using Content.Shared.Body;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Markings;
using Robust.Shared.Prototypes;

namespace Content.Client.Humanoid;

public sealed partial class MarkingPicker
{
    [Dependency] private MarkingManager _compactMarkings = default!;

    private bool _compact;
    private (ProtoId<OrganCategoryPrototype> Organ, HumanoidVisualLayers Layer)? _preferredCompactArea;
    private readonly List<(ProtoId<OrganCategoryPrototype> Organ, HumanoidVisualLayers Layer)> _compactChoices = new();

    /// <summary>Use a single area selector instead of a row of organ and layer tabs.</summary>
    public void UseCompactBodySelector()
    {
        if (_compact)
            return;

        _compact = true;
        UpdateMarkings();
    }

    private void UpdateCompactMarkings(MarkingsViewModel model)
    {
        CompactArea.Clear();
        OrganTabs.RemoveAllChildren();
        OrganTabs.TabsVisible = false;
        _compactChoices.Clear();

        foreach (var (organ, data) in model.OrganData)
        {
            if (!model.OrganProfileData.TryGetValue(organ, out var profile))
                continue;

            var choices = new List<(HumanoidVisualLayers Layer, IReadOnlyDictionary<string, MarkingPrototype> Marks)>();
            foreach (var layer in data.Layers.OrderBy(layer => layer))
            {
                if (_layerFilter?.Invoke(layer) == false)
                    continue;

                var options = model.EnforceGroupAndSexRestrictions
                    ? _compactMarkings.MarkingsByLayerAndGroupAndSex(layer, data.Group, profile.Sex)
                    : _compactMarkings.MarkingsByLayer(layer);
                var visible = model.FilterOptions(options);
                if (visible.Count != 0)
                    choices.Add((layer, visible));
            }

            var organText = Localized($"rockhill-editor-area-{organ.Id}", $"markings-organ-{organ.Id}");
            foreach (var (layer, marks) in choices)
            {
                var key = (organ, layer);
                var index = _compactChoices.Count;
                _compactChoices.Add(key);
                var layerText = Localized($"rockhill-editor-mark-layer-{layer}",
                    GetMarkingLayerKey(layer, data.Group.Id));
                var title = choices.Count == 1 || organText == layerText ? organText :
                    Loc.GetString("rockhill-editor-area-with-layer", ("area", organText), ("layer", layerText));

                CompactArea.AddItem(title, index);
                CompactArea.SetItemMetadata(index, key);
                OrganTabs.AddChild(new LayerMarkingPicker(model, organ, layer, marks, compact: true));
                OrganTabs.SetTabTitle(index, title);
            }
        }

        CompactAreaRow.Visible = _compactChoices.Count != 0;
        CompactArea.Disabled = _compactChoices.Count < 2;
        if (_compactChoices.Count == 0)
            return;

        var preferred = _preferredCompactArea is { } area ? _compactChoices.IndexOf(area) : 0;
        SelectCompactArea(Math.Max(0, preferred), remember: false);
    }

    private void SelectCompactArea(int index, bool remember = true)
    {
        if ((uint) index >= (uint) _compactChoices.Count)
            return;

        if (remember)
            _preferredCompactArea = _compactChoices[index];
        CompactArea.SelectId(index);
        OrganTabs.CurrentTab = index;
    }

    private static string GetMarkingLayerKey(HumanoidVisualLayers layer, string group) =>
        Loc.TryGetString($"markings-layer-{layer}-{group}", out _) ? $"markings-layer-{layer}-{group}" : $"markings-layer-{layer}";

    private static string Localized(string key, string fallback) =>
        Loc.TryGetString(key, out var title) ? title : Loc.GetString(fallback);
}
