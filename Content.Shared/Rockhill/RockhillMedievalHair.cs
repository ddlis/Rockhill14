using System.Collections.Generic;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Markings;

namespace Content.Shared.Rockhill;

/// <summary>The native Humen scalp-hair catalog, independent of saved stock preferences.</summary>
public static partial class RockhillMedievalHair
{
    public const string NeutralHair = "RockhillRedmoonHair_short";

    public static bool IsNative(string? id) => id != null && Catalog.Contains(id);

    public static bool IsVisibleInEditor(MarkingPrototype marking, bool medieval) =>
        marking.BodyPart != HumanoidVisualLayers.Hair || IsNative(marking.ID) == medieval;

    /// <summary>Byond FACE offset in pixels, positive toward the top of the head.</summary>
    public static int NativeVerticalOffset(Sex sex) => sex == Sex.Female ? -1 : 1;

    /// <summary>Null means the existing Bald/native state is already canonical.</summary>
    internal static List<Marking>? Project(IReadOnlyList<Marking> current)
    {
        if (current.Count == 0)
            return null;

        // If an old or malformed profile has many markings, keep at most one actual hairstyle.
        foreach (var mark in current)
        {
            if (!IsNative(mark.MarkingId.Id))
                continue;
            if (current.Count == 1 && !mark.Forced && mark.MarkingColors is { Count: 1 })
                return null;

            return MakeHair(mark.MarkingId.Id, mark);
        }

        // Exact legacy label matches outrank the neutral fallback, even in malformed profiles.
        foreach (var mark in current)
        {
            if (mark.MarkingId.Id is {} id && StockAliases.TryGetValue(id, out var native))
                return MakeHair(native, mark);
        }

        foreach (var mark in current)
        {
            if (mark.MarkingId.Id?.StartsWith("HumanHair", StringComparison.Ordinal) == true)
                return MakeHair(NeutralHair, mark);
        }

        return new List<Marking>();
    }

    private static List<Marking> MakeHair(string style, Marking old)
    {
        var color = old.MarkingColors is { Count: > 0 } ? old.MarkingColors[0] : Color.FromHex("#574135");
        return new List<Marking> { new(style, new[] { color }) };
    }
}
