using Content.Shared.Rockhill;

namespace Content.Shared.Weapons.Melee;

public abstract partial class SharedMeleeWeaponSystem
{
    // Pinned Redmoon human_defense.dm#302: unauthored NPC aim starts with this seven-zone pool.
    // Rockhill keeps the intended neck separate and maps both hands to their respective arms.
    private static readonly RockhillHitZone[] RockhillNpcMeleeTargets =
    [
        RockhillHitZone.Head,
        RockhillHitZone.Chest,
        RockhillHitZone.Neck,
        RockhillHitZone.LeftArm,
        RockhillHitZone.RightArm,
        RockhillHitZone.LeftLeg,
        RockhillHitZone.RightLeg,
    ];

    private RockhillHitZone RollRockhillNpcMeleeZone()
    {
        var intended = _random.Next(RockhillNpcMeleeTargets.Length);
        var accuracy = _random.Next(100);
        return RockhillNpcMeleeZoneForRolls(intended, accuracy, accuracy < 80 ? 0 : _random.Next(18));
    }

    /// <summary>
    /// Resolves the three rolls (0–6, 0–99, 0–17) using the pinned Redmoon mob_helpers.dm#54 formula.
    /// The 20% fallback gives one weight each to head/torso and four to each limb.
    /// </summary>
    public static RockhillHitZone RockhillNpcMeleeZoneForRolls(int intended, int accuracy, int scatter) =>
        accuracy < 80 ? RockhillNpcMeleeTargets[intended] : scatter switch
        {
            0 => RockhillHitZone.Head,
            1 => RockhillHitZone.Chest,
            < 6 => RockhillHitZone.LeftArm,
            < 10 => RockhillHitZone.RightArm,
            < 14 => RockhillHitZone.LeftLeg,
            _ => RockhillHitZone.RightLeg,
        };
}
