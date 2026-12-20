using Content.Shared.Body.Events;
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

    public override void Initialize()
    {
        SubscribeLocalEvent<RockhillVolfBiteComponent, MeleeHitEvent>(OnMeleeHit);
        SubscribeLocalEvent<RockhillVolfBiteComponent, ModifyInflictedBleedingEvent>(OnInflictBleeding);
    }

    private void OnMeleeHit(EntityUid uid, RockhillVolfBiteComponent component, MeleeHitEvent args)
    {
        if (args.Handled || !args.IsHit || args.HitEntities.Count == 0 || args.User != uid)
            return;

        // The prototype supplies 15; roll the remaining 0..5 only on a real strike.
        var additional = FixedPoint2.New(_random.Next(0, MaxBite - MinBite + 1)) * _damageable.UniversalMeleeDamageModifier;
        args.BonusDamage += new DamageSpecifier { DamageDict = { ["Slash"] = additional } };
    }

    private void OnInflictBleeding(EntityUid uid, RockhillVolfBiteComponent component, ref ModifyInflictedBleedingEvent args)
    {
        if (!args.Damage.DamageDict.TryGetValue("Slash", out var injury) || injury <= FixedPoint2.Zero)
            return;

        if (!TryComp<RockhillVitalityComponent>(args.Victim, out var anatomy) || anatomy.ScopedMeleeZone is not { } aim)
            return;

        var zone = _vitality.ResolveZone(args.Victim, aim);
        if (anatomy.LocalArterialBleeding.ContainsKey(zone))
            return;

        var actual = injury.Float();
        var constitution = TryComp<RockhillCharacterStatsComponent>(args.Victim, out var stats) ? stats.Constitution : 10;
        var capacity = (zone is RockhillHitZone.Head or RockhillHitZone.Neck or RockhillHitZone.Chest ? 200f : 100f)
            * Math.Max(0.1f, constitution / 10f);
        var local = MathF.Max(actual, RockhillVitalitySystem.TotalPhysical(anatomy, zone));
        args.ArterialBleeding = ArterialRate(zone, actual, local / capacity, _random.NextFloat());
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
