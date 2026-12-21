using Content.Shared.Item;
using Content.Shared.NPC;
using Content.Shared.Rockhill;
using Robust.Shared.Player;

namespace Content.Shared.Weapons.Melee;

public abstract partial class SharedMeleeWeaponSystem
{
    // A wide swing is less focused than an aimed strike, but still rewards hitting a group.
    private const float RockhillSweepDamageMultiplier = 0.85f;

    private const float RockhillSweepAimChance = 0.35f;
    private static readonly (RockhillHitZone Zone, int Weight)[] SweepZones =
    [
        (RockhillHitZone.Chest, 3),
        (RockhillHitZone.LeftArm, 1),
        (RockhillHitZone.RightArm, 1),
        (RockhillHitZone.LeftLeg, 1),
        (RockhillHitZone.RightLeg, 1),
    ];

    // One roll per committed target. Excluding the aim from scatter keeps the exact aimed share
    // independent of where the player aimed, without selecting a precision target during scatter.
    public static RockhillHitZone SelectRockhillSweepZone(RockhillHitZone aimed, float roll)
    {
        if (roll < RockhillSweepAimChance)
            return aimed;

        var total = 0;
        foreach (var (zone, weight) in SweepZones)
            if (zone != aimed)
                total += weight;

        var choice = Math.Min(total - 1, (int) ((roll - RockhillSweepAimChance) /
            (1f - RockhillSweepAimChance) * total));
        foreach (var (zone, weight) in SweepZones)
        {
            if (zone == aimed)
                continue;
            if (choice < weight)
                return zone;
            choice -= weight;
        }

        return RockhillHitZone.Chest; // The weighted choices always contain a valid broad region.
    }

    private bool IsRockhillItemSweep(EntityUid attacker, EntityUid weapon) =>
        attacker != weapon && HasComp<ItemComponent>(weapon) &&
        HasComp<RockhillVitalityComponent>(attacker) &&
        (!HasComp<ActiveNPCComponent>(attacker) || HasComp<ActorComponent>(attacker));
}
