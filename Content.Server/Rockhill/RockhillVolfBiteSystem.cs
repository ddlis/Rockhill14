using Content.Shared.Body.Systems;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Rockhill;
using Content.Shared.Weapons.Melee.Events;
using Robust.Shared.Random;

namespace Content.Server.Rockhill;

public sealed class RockhillVolfBiteSystem : EntitySystem
{
    private const int MinBite = 15;
    private const int MaxBite = 20;

    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private DamageableSystem _damageable = default!;
    [Dependency] private RockhillVitalitySystem _vitality = default!;
    [Dependency] private RockhillArmorSystem _armor = default!;
    [Dependency] private BloodstreamSystem _blood = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<RockhillVolfBiteComponent, MeleeHitEvent>(OnMeleeHit);
    }

    private void OnMeleeHit(EntityUid uid, RockhillVolfBiteComponent component, MeleeHitEvent args)
    {
        if (args.Handled || !args.IsHit || args.HitEntities.Count == 0 || args.User != uid)
            return;

        // The prototype supplies 15; roll the remaining 0..5 only on a real strike.
        var additional = FixedPoint2.New(_random.Next(0, MaxBite - MinBite + 1)) * _damageable.UniversalMeleeDamageModifier;
        args.BonusDamage += new DamageSpecifier { DamageDict = { ["Slash"] = additional } };
    }

    // Call only after the native bite's damage and localized ledger have both been committed.
    internal void ApplyCommittedArterialWound(EntityUid victim, RockhillVitalityComponent anatomy,
        RockhillHitZone aim, DamageSpecifier dealt)
    {
        if (!dealt.DamageDict.TryGetValue("Slash", out var injury) || injury < FixedPoint2.New(1))
            return;

        if (_armor.PreventsCritical(victim, aim, RockhillBoneAttack.Cut))
            return;

        var zone = _vitality.ResolveZone(victim, aim);
        if (anatomy.LocalArterialBleeding.ContainsKey(zone))
            return;

        var constitution = TryComp<RockhillCharacterStatsComponent>(victim, out var stats) ? stats.EffectiveConstitution : 10;
        var fraction = CommittedBodypartFraction(anatomy, zone, constitution);
        var rate = ArterialRate(zone, injury.Float(), fraction, _random.NextFloat());
        if (rate > 0f)
            _blood.TryModifyBleedAmount(victim, 0f, arterialChange: rate);
    }

    internal static float CommittedBodypartFraction(RockhillVitalityComponent anatomy, RockhillHitZone zone, int constitution)
    {
        // The native get_bodypart/check_zone maps neck, jaw and eyes onto the head's shared damage.
        var head = zone is RockhillHitZone.Head or RockhillHitZone.Neck or RockhillHitZone.Jaw or
            RockhillHitZone.LeftEye or RockhillHitZone.RightEye;
        var damage = head
            ? RockhillVitalitySystem.TotalPhysical(anatomy, RockhillHitZone.Head) +
              RockhillVitalitySystem.TotalPhysical(anatomy, RockhillHitZone.Neck) +
              RockhillVitalitySystem.TotalPhysical(anatomy, RockhillHitZone.Jaw) +
              RockhillVitalitySystem.TotalPhysical(anatomy, RockhillHitZone.LeftEye) +
              RockhillVitalitySystem.TotalPhysical(anatomy, RockhillHitZone.RightEye)
            : RockhillVitalitySystem.TotalPhysical(anatomy, zone);
        var capacity = (head || zone == RockhillHitZone.Chest ? 200f : 100f) * Math.Max(0.1f, constitution / 10f);
        return damage / capacity;
    }

    internal static float ArterialRate(RockhillHitZone zone, float actual, float localFraction, float roll)
    {
        if (actual < 1f)
            return 0f;

        // Pinned simple/bite is BCLASS_CUT. A successful artery roll adds a distinct
        // wound alongside the ordinary cut, rather than replacing its bleeding rate.
        var chance = Math.Clamp(localFraction, 0f, 1f) * 20f + actual / (zone == RockhillHitZone.Chest ? 4f : 3f);
        if (roll * 100f >= MathF.Round(chance, MidpointRounding.AwayFromZero))
            return 0f;

        return zone is RockhillHitZone.Neck or RockhillHitZone.Chest ? 50f : 20f;
    }
}
