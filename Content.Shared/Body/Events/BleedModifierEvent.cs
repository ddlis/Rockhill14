namespace Content.Shared.Body.Events;

/// <summary>
/// Raised on an entity before they bleed to modify the amount.
/// </summary>
/// <param name="BleedAmount">The amount of blood the entity will lose.</param>
/// <param name="BleedReductionAmount">The amount of bleed reduction that will happen.</param>
[ByRefEvent]
public record struct BleedModifierEvent(float BleedAmount, float BleedReductionAmount);

/// <summary>Selects the localized passive clotting rate before general blood modifiers.</summary>
[ByRefEvent]
public record struct RockhillClottingEvent(float Reduction, float AdditionalWoundBleed = 0f);

/// <summary>One living Rockhill Human blood cycle, after the blood loss and oxygen updates.</summary>
[ByRefEvent]
public readonly record struct RockhillBloodTickEvent(float Fraction, float DizzyThreshold);
