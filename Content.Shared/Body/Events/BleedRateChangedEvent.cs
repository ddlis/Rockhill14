using Content.Shared.Damage;

namespace Content.Shared.Body.Events;

/// <summary>The effective change after native clamping. InjuryBleed is the native post-resistance per-type contribution, if this came from an impact.</summary>
[ByRefEvent]
public readonly record struct BleedRateChangedEvent(float Previous, float Current, DamageSpecifier? InjuryBleed,
    float PreviousArterial, float CurrentArterial, bool PassiveClotting);
