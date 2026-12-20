using System.Collections.Generic;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.FixedPoint;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared.Rockhill;

[Serializable, NetSerializable]
public enum RockhillHitZone : byte
{
    Chest,
    Head,
    LeftArm,
    RightArm,
    LeftLeg,
    RightLeg,
    Neck,
    Jaw, // Existing precise server/API target.
    LeftEye,
    RightEye,
}

[Serializable, NetSerializable]
public enum RockhillPainShock : byte
{
    None,
    Reeling,
    Crawling,
    Stunned,
}

public enum RockhillWoundKind : byte
{
    None,
    Bruise,
    Cut,
    Puncture,
    Burn,
}

public enum RockhillWoundSeverity : byte
{
    None,
    Minor,
    Moderate,
    Severe,
}

public readonly record struct RockhillWoundVisual(RockhillWoundKind Kind, RockhillWoundSeverity Severity)
{
    public ulong Pack(RockhillHitZone zone) => ((ulong) Kind | ((ulong) Severity << 3)) << ((int) zone * 5);
}

public readonly record struct RockhillLocalBleed(float Rate, float Floor, float ClotStep);
public readonly record struct RockhillArterialBleed(ProtoId<DamageTypePrototype> InjuryType, float Rate, TimeSpan ImpairedUntil);

/// <summary>A player may select a region for their own swing, never its victim or damage amount.</summary>
[Serializable, NetSerializable]
public sealed class RockhillSelectHitZoneEvent(RockhillHitZone zone) : EntityEventArgs
{
    public readonly RockhillHitZone Zone = zone;
}

/// <summary>Opt-in Redmoon-style physiology for Rockhill humans.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class RockhillVitalityComponent : Component
{
    [AutoNetworkedField] public FixedPoint2 Health = FixedPoint2.New(100);
    [AutoNetworkedField] public bool ImpairedLeg;
    [AutoNetworkedField] public bool SoftCritical;
    [AutoNetworkedField] public byte PainPercent;
    [AutoNetworkedField] public byte ConcussionVision;
    [AutoNetworkedField] public RockhillPainShock PainShock;
    [AutoNetworkedField] public bool ImpactPainBlocksMovement;
    [AutoNetworkedField] public bool NeckTraumaPreventsCrawl;
    [AutoNetworkedField] public byte Fractures;
    [AutoNetworkedField] public byte Dislocations;
    [AutoNetworkedField] public bool BoneCrawl;
    [AutoNetworkedField] public bool SkeletalParalysis;
    [AutoNetworkedField] public bool NoWorkingLimbs;

    // Redmoon's default Human enters full critical at zero. This opt-in models its
    // explicit no-hardcrit exception without changing everyone's walk-to-crit path.
    [DataField] public bool AllowSoftCriticalHealth;
    public bool HasFracture(RockhillHitZone zone) => zone <= RockhillHitZone.Jaw && (Fractures & 1 << (int) zone) != 0;
    public bool HasDislocation(RockhillHitZone zone) => zone <= RockhillHitZone.Jaw && (Dislocations & 1 << (int) zone) != 0;

    /// <summary>Owner HUD trauma signal (0 healthy to 100 worst), independent of HP.</summary>
    [AutoNetworkedField] public byte HeartDamage;

    /// <summary>Owner-only presentation percentage, independent of trauma and symptoms.</summary>
    [AutoNetworkedField] public byte BloodPercent = 100;

    /// <summary>The precise server survival cutoff, unrelated to transient fainting and HUD rounding.</summary>
    [AutoNetworkedField] public bool BloodAtSurvivalLimit;

    // Five bits per zone: three for kind and two for severity. No raw injury ledger leaves the server.
    [AutoNetworkedField] public ulong WoundVisuals;
    [AutoNetworkedField] public ulong WoundOpacity;
    // Eight ordinary zones fit WoundOpacity; the two appended eyes must not wrap its 64-bit shift.
    [AutoNetworkedField] public ushort EyeWoundOpacity;
    [AutoNetworkedField] public ushort BleedingZones;
    [AutoNetworkedField] public bool HasUnlocalizedBleeding;
    public override bool SendOnlyToOwner => true;

    public RockhillWoundVisual GetWoundVisual(RockhillHitZone zone)
    {
        if (zone > RockhillHitZone.RightEye)
            return default;

        var packed = WoundVisuals >> ((int) zone * 5);
        return new((RockhillWoundKind) (packed & 7), (RockhillWoundSeverity) ((packed >> 3) & 3));
    }

    public byte GetWoundOpacity(RockhillHitZone zone) => zone switch
    {
        RockhillHitZone.LeftEye => (byte) EyeWoundOpacity,
        RockhillHitZone.RightEye => (byte) (EyeWoundOpacity >> 8),
        <= RockhillHitZone.Jaw => (byte) (WoundOpacity >> ((int) zone * 8)),
        _ => 0,
    };

    public bool IsBleedingAt(RockhillHitZone zone) =>
        zone <= RockhillHitZone.RightEye && (BleedingZones & (1 << (int) zone)) != 0;

    public static bool IsEye(RockhillHitZone zone) => zone is RockhillHitZone.LeftEye or RockhillHitZone.RightEye;

    // The standard damage container remains the source of truth for actual amounts and healing.
    public readonly Dictionary<RockhillHitZone, DamageSpecifier> LocalDamage = new();
    public readonly Dictionary<RockhillHitZone, Dictionary<ProtoId<DamageTypePrototype>, RockhillLocalBleed>> LocalBleeding = new();
    public readonly Dictionary<RockhillHitZone, RockhillArterialBleed> LocalArterialBleeding = new();
    public float NativeClotting;
    public byte BloodSymptoms;
    public TimeSpan BloodFaintEnds;
    public bool ApplyingLocalBleedClosure;
    public RockhillHitZone Aim = RockhillHitZone.Chest;
    public RockhillHitZone? ScopedMeleeZone;
    public RockhillBoneAttack? ScopedBoneAttack;
    public readonly Dictionary<RockhillHitZone, RockhillBoneInjury> BoneInjuries = new();
    public TimeSpan NextBoneHeal;
    public TimeSpan BoneImpactEnds;
    public TimeSpan NextBloodCheck;
    public TimeSpan NextPainCheck;
    public TimeSpan NextLocalPainCollapse;
    public TimeSpan PainShockEnds;
    public RockhillHitZone? LocalPainShockZone;
    public TimeSpan ConcussionEnds;
    public TimeSpan NextConcussion;
    public TimeSpan AcutePainEnds;
    public TimeSpan ArterialSlowEnds;
    public bool ArterialLegImpaired;
    public TimeSpan ImpactPainBlockingEnds;
    public bool BloodCollapse;
    public float HeartDamageWithoutBlood;
}
