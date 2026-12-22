using Content.Shared.Damage;
using Content.Shared.Examine;
using Content.Shared.FixedPoint;
using Content.Shared.Inventory;
using Robust.Shared.Network;

namespace Content.Shared.Rockhill;

/// <summary>
/// Accounts for the armor chosen by a scoped Redmoon strike. Deliberately separate from SS14's
/// generic resistance relay; imported armor carries no generic ArmorComponent.
/// </summary>
public sealed partial class RockhillArmorSystem : EntitySystem
{
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private INetManager _net = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<RockhillArmorComponent, ExaminedEvent>(OnExamine);
    }

    private void OnExamine(EntityUid uid, RockhillArmorComponent armor, ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;
        args.PushMarkup(AbsorptionExamine(armor));
        if (armor.ArmorClass != RockhillArmorClass.None)
        {
            var armorClass = Loc.GetString(ArmorClassLoc(armor.ArmorClass));
            args.PushMarkup(Loc.GetString("rockhill-armor-class", ("class", armorClass)));
        }
        args.PushText(Loc.GetString("rockhill-armor-condition", ("current", armor.Integrity.Int()), ("maximum", armor.MaxIntegrity)));
        if (armor.Broken)
            args.PushText(Loc.GetString("rockhill-armor-broken"));
    }

    public bool PreventsCritical(EntityUid wearer, RockhillHitZone zone, RockhillBoneAttack attack)
    {
        var slots = _inventory.GetSlotEnumerator(wearer, SlotFlags.WITHOUT_POCKET);
        while (slots.MoveNext(out var slot))
        {
            if (TryComp<RockhillArmorComponent>(slot.ContainedEntity, out var armor) && !armor.Broken &&
                armor.Zones.Contains(zone) && armor.CritClasses.Contains(attack))
                return true;
        }
        return false;
    }

    public DamageSpecifier ApplyScopedHit(EntityUid wearer, EntityUid weapon, RockhillHitZone zone,
        RockhillBoneAttack? attack, DamageSpecifier original, bool bypass = false) =>
        ApplyScopedHit(wearer, weapon, zone, attack, original, out _, bypass);

    public DamageSpecifier ApplyScopedHit(EntityUid wearer, EntityUid weapon, RockhillHitZone zone,
        RockhillBoneAttack? attack, DamageSpecifier original, out string? impact, bool bypass = false)
    {
        impact = null;
        if (!_net.IsServer || bypass || !original.AnyPositive())
            return original;

        var penetration = 0;
        if (TryComp<RockhillArmorPenetrationComponent>(weapon, out var profile))
            penetration = Math.Max(0, attack == RockhillBoneAttack.Smash ? profile.Smash : profile.Strike);

        var result = new DamageSpecifier(original);
        // A multi-type SS14 strike may select a different strongest armor for each physical damage type.
        // Resolve all channels using the pre-impact condition, then commit raw wear to each selected item.
        var wear = new Dictionary<EntityUid, FixedPoint2>();
        var loudestImpact = FixedPoint2.Zero;
        foreach (var (kind, amount) in original.DamageDict)
        {
            if (amount <= 0)
                continue;

            var bestRating = 0;
            EntityUid? best = null;
            var slots = _inventory.GetSlotEnumerator(wearer, SlotFlags.WITHOUT_POCKET);
            while (slots.MoveNext(out var slot))
            {
                if (slot.ContainedEntity is not { } item ||
                    !TryComp<RockhillArmorComponent>(item, out var armor) || armor.Broken || !armor.Zones.Contains(zone))
                    continue;

                var rating = kind.Id switch
                {
                    "Blunt" => armor.Blunt,
                    "Slash" => armor.Slash,
                    "Piercing" => armor.Stab,
                    _ => 0,
                };
                if (rating <= bestRating)
                    continue;
                bestRating = rating;
                best = item;
            }

            if (best is not { } selected)
                continue;

            result.DamageDict[kind] = FixedPoint2.Max(0, amount - Math.Max(0, bestRating - penetration));
            wear[selected] = wear.GetValueOrDefault(selected) + amount;
            // The native checkarmor plays one impact for the selected armor, even on a penetrating hit.
            if (amount > loudestImpact)
            {
                loudestImpact = amount;
                impact = attack switch
                {
                    RockhillBoneAttack.Cut or RockhillBoneAttack.Chop => "RockhillPlateHitSlash",
                    RockhillBoneAttack.Stab or RockhillBoneAttack.Pick or RockhillBoneAttack.Bite => "RockhillPlateHitStab",
                    _ => "RockhillPlateHitBlunt",
                };
            }
        }

        foreach (var (item, amount) in wear)
        {
            var armor = Comp<RockhillArmorComponent>(item);
            armor.Wear = FixedPoint2.Min(armor.MaxIntegrity, armor.Wear + amount);
            Dirty(item, armor);
        }
        return result;
    }
}
