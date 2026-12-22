namespace Content.Shared.Rockhill;

public sealed partial class RockhillArmorSystem
{
    /// <summary>
    /// The original game's colorgrade_rating in code/game/objects/items.dm (pinned Redmoon Keep).
    /// Display only: never changes the flat armor rating used by the damage system.
    /// </summary>
    public static (string Grade, string Color) NativeRating(int rating) => rating switch
    {
        0 => ("F", "#f81a1a"),
        >= 1 and <= 19 => ("D", "#680d0d"),
        >= 20 and <= 39 => ("D+", "#753e11"),
        >= 40 and <= 49 => ("C", "#c0a739"),
        >= 50 and <= 59 => ("C+", "#e3e63c"),
        >= 60 and <= 69 => ("B", "#425c33"),
        >= 70 and <= 79 => ("B+", "#1a9c00"),
        >= 80 and <= 89 => ("A", "#0fe021"),
        >= 90 and <= 99 => ("A+", "#ffffff"),
        100 => ("S", "#339dff"),
        _ => ("?", "#ffffff"),
    };

    private static string ArmorClassLoc(RockhillArmorClass armorClass) => armorClass switch
    {
        RockhillArmorClass.Light => "rockhill-armor-class-light",
        RockhillArmorClass.Medium => "rockhill-armor-class-medium",
        RockhillArmorClass.Heavy => "rockhill-armor-class-heavy",
        _ => "rockhill-armor-class-none",
    };

    private string AbsorptionExamine(RockhillArmorComponent armor)
    {
        var blunt = NativeRating(armor.Blunt);
        var slash = NativeRating(armor.Slash);
        var stab = NativeRating(armor.Stab);
        return Loc.GetString("rockhill-armor-absorption",
            ("blunt", blunt.Grade), ("bluntColor", blunt.Color),
            ("slash", slash.Grade), ("slashColor", slash.Color),
            ("stab", stab.Grade), ("stabColor", stab.Color));
    }
}
