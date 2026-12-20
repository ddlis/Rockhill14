using System.Collections.Generic;
using Content.Shared.Damage.Prototypes;
using Robust.Shared.Prototypes;

namespace Content.Shared.Rockhill;

public enum RockhillBoneAttack : byte
{
    Blunt,
    Smash,
    Chop,
    Pick,
    Punch,
    Twist,
    Cut,
    Stab,
    Bite,
}

/// <summary>Overrides the native blunt/punch family for weapons that explicitly implement a Redmoon attack class.</summary>
[RegisterComponent]
public sealed partial class RockhillBoneStrikeComponent : Component
{
    [DataField(required: true)] public RockhillBoneAttack Class;
}

/// <summary>Optional protection against bone criticals on the authored zones, independent from material damage reduction.</summary>
[RegisterComponent]
public sealed partial class RockhillBoneGuardComponent : Component
{
    [DataField(required: true)] public HashSet<RockhillHitZone> Zones = new();
    [DataField(required: true)] public HashSet<RockhillBoneAttack> Classes = new();
}

/// <summary>Separate, compatible wound kinds. Fractions are treatment points, not tissue damage or blood loss.</summary>
public readonly record struct RockhillBoneInjury(
    float Fracture, ProtoId<DamageTypePrototype> FractureType,
    float Dislocation, ProtoId<DamageTypePrototype> DislocationType, TimeSpan DisabledUntil);