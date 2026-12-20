using System.Linq;
using Content.Shared.Body.Components;
using Content.Shared.Inventory;
using Content.Shared.Rockhill;
using Robust.Shared.Utility;

namespace Content.Server.Examine;

public sealed partial class ExamineSystem
{
    private static readonly RockhillHitZone[] VisibleZones =
    [
        RockhillHitZone.Head, RockhillHitZone.Chest,
        RockhillHitZone.RightArm, RockhillHitZone.LeftArm,
        RockhillHitZone.RightLeg, RockhillHitZone.LeftLeg,
    ];

    private void AppendRockhillWounds(EntityUid target, FormattedMessage report)
    {
        if (!TryComp<RockhillVitalityComponent>(target, out var anatomy))
            return;

        // Pinned Redmoon human/examine.dm: overall tissue loss and external blood,
        // never blood volume, arterial damage, or other detailed diagnoses.
        var physical = anatomy.LocalDamage.Values.Sum(d =>
            d.DamageDict.Where(p => p.Key.Id is "Blunt" or "Slash" or "Piercing" or
                "Heat" or "Cold" or "Shock" or "Caustic").Sum(p => p.Value.Float()));
        var injury = physical switch { >= 100 => 4, >= 50 => 3, >= 25 => 2, >= 5 => 1, _ => 0 };
        if (injury != 0)
        {
            report.PushNewline();
            report.AddText(Loc.GetString($"rockhill-examine-injury-{injury}"));
        }

        if (!TryComp<BloodstreamComponent>(target, out var blood) || !(blood.BleedAmount > 0f))
            return;

        var strength = blood.BleedAmount switch { > 10f => 4, > 5f => 3, > 1f => 2, _ => 1 };
        var visible = new List<string>();
        foreach (var zone in VisibleZones)
        {
            // Redmoon treats jaw/neck as part of the head on ordinary examination.
            var bleeding = HasActiveBleed(anatomy, zone) || zone == RockhillHitZone.Head &&
                (HasActiveBleed(anatomy, RockhillHitZone.Jaw) || HasActiveBleed(anatomy, RockhillHitZone.Neck) ||
                 HasActiveBleed(anatomy, RockhillHitZone.LeftEye) || HasActiveBleed(anatomy, RockhillHitZone.RightEye));
            if (!bleeding || IsCovered(target, zone))
                continue;

            visible.Add(Loc.GetString($"rockhill-examine-zone-{zone.ToString().ToLowerInvariant()}"));
        }

        report.PushNewline();
        var severity = Loc.GetString($"rockhill-examine-bleed-{strength}");
        report.AddText(visible.Count == 0
            ? Loc.GetString("rockhill-examine-bleeding", ("severity", severity))
            : Loc.GetString("rockhill-examine-bleeding-located", ("severity", severity), ("zones", string.Join(", ", visible))));
    }

    private static bool HasActiveBleed(RockhillVitalityComponent anatomy, RockhillHitZone zone) =>
        anatomy.LocalArterialBleeding.TryGetValue(zone, out var artery) && artery.Rate > 0f ||
        anatomy.LocalBleeding.TryGetValue(zone, out var wounds) && wounds.Values.Any(w => w.Rate > 0f);

    private bool IsCovered(EntityUid target, RockhillHitZone zone)
    {
        // SS14 has equipment slots instead of Redmoon body_parts_covered flags.
        // Use conservative coverage: do not name a zone that clothes can conceal.
        var inventory = EntityManager.System<InventorySystem>();
        bool Wears(string slot) => inventory.TryGetSlotEntity(target, slot, out _);
        return zone switch
        {
            RockhillHitZone.Head => Wears("head") || Wears("mask") || Wears("neck"),
            RockhillHitZone.LeftLeg or RockhillHitZone.RightLeg =>
                Wears("legs") || Wears("pants") || Wears("jumpsuit") || Wears("outerClothing"),
            _ => Wears("jumpsuit") || Wears("outerClothing"),
        };
    }
}
