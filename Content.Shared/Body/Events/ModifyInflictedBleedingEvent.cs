using Content.Shared.Damage;

namespace Content.Shared.Body.Events;

/// <summary>Optional source-side adjustment after resistances, before applying the native bleeding cap and treatment rules.</summary>
[ByRefEvent]
public record struct ModifyInflictedBleedingEvent(EntityUid Victim, DamageSpecifier Damage, DamageSpecifier Bleeding, float ArterialBleeding = 0f);
