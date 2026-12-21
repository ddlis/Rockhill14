using System.Collections.Generic;
using System.Linq;
using Content.Shared.Body.Events;
using Content.Shared.Body.Systems;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Rockhill;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server.Rockhill;

public sealed partial class RockhillVitalitySystem
{
    private const float BleedEpsilon = 0.0001f;

    private void OnRockhillBloodTick(EntityUid uid, RockhillVitalityComponent anatomy, ref RockhillBloodTickEvent args)
    {
        var symptoms = args.Fraction <= BloodstreamSystem.RockhillCriticalFraction ? (byte) 3 :
            args.Fraction <= BloodstreamSystem.RockhillFaintFraction ? (byte) 2 :
            args.Fraction <= args.DizzyThreshold ? (byte) 1 : (byte) 0;

        if (symptoms != anatomy.BloodSymptoms)
        {
            anatomy.BloodSymptoms = symptoms;
            _movement.RefreshMovementSpeedModifiers(uid);
        }

        if (symptoms == 3 && args.Fraction > CollapseBloodFraction && !_mobState.IsCritical(uid)
            && _painRandom.Prob(0.03f))
            FaintFromBloodLoss(uid, anatomy, args.Fraction, _painRandom.Next(5, 11));
    }

    internal void FaintFromBloodLoss(EntityUid uid, RockhillVitalityComponent anatomy, float fraction, int seconds)
    {
        if (fraction > BloodstreamSystem.RockhillCriticalFraction || fraction <= CollapseBloodFraction
            || !_mobState.IsAlive(uid) || _mobState.IsCritical(uid))
            return;

        anatomy.BloodFaintEnds = _timing.CurTime + TimeSpan.FromSeconds(Math.Clamp(seconds, 5, 10));
        _thresholds.VerifyThresholds(uid);
    }

    private void OnRockhillClotting(EntityUid uid, RockhillVitalityComponent anatomy, ref RockhillClottingEvent args)
    {
        if (!TryComp<Content.Shared.Body.Components.BloodstreamComponent>(uid, out var blood))
            return;

        var localRates = 0f;
        var localClot = 0f;
        args.AdditionalWoundBleed = TickAbdominalBleeding(anatomy);
        foreach (var rates in anatomy.LocalBleeding.Values)
        {
            foreach (var state in rates.Values)
            {
                localRates += state.Rate;
                localClot += MathF.Min(state.ClotStep, MathF.Max(0f, state.Rate - state.Floor));
            }
        }

        // Unlocalized bleed sources retain the native behavior. Only identified wounds
        // clot at the source rates, and the separately tracked arteries do not self-clot.
        anatomy.NativeClotting = args.Reduction;
        var unknown = MathF.Max(0f, blood.BleedAmount - blood.ArterialBleedAmount - localRates);
        args.Reduction = localClot + MathF.Min(unknown, anatomy.NativeClotting);
    }

    private void OnBleedRateChanged(EntityUid uid, RockhillVitalityComponent anatomy, ref BleedRateChangedEvent args)
    {
        var current = MathF.Max(0f, args.Current - args.CurrentArterial);
        var previous = MathF.Max(0f, args.Previous - args.PreviousArterial);
        var delta = current - previous;
        var requested = args.InjuryBleed?.GetTotal().Float() ?? 0f;
        if (current <= BleedEpsilon)
            anatomy.LocalBleeding.Clear();
        else if (delta >= 0f && args.InjuryBleed is { } injury && requested > BleedEpsilon)
        {
            // At the native regular cap, admit new wound attribution without increasing the total.
            var scale = MathF.Min(1f, current / (previous + requested));
            if (scale < 1f)
            {
                foreach (var allRates in anatomy.LocalBleeding.Values)
                    ScaleRates(allRates, scale);
            }

            var attributed = current - previous * scale;
            if (attributed > BleedEpsilon && anatomy.ScopedMeleeZone is { } aimed)
            {
                var zone = ResolveZone(uid, aimed);
                var contribution = 0f;
                foreach (var amount in injury.DamageDict.Values)
                    contribution += MathF.Max(0f, amount.Float());

                if (contribution > BleedEpsilon)
                {
                    if (!anatomy.LocalBleeding.TryGetValue(zone, out var rates))
                        anatomy.LocalBleeding[zone] = rates = new();

                    foreach (var (type, amount) in injury.DamageDict)
                    {
                        if (amount <= 0)
                            continue;

                        var value = amount.Float();
                        var share = attributed * value / contribution;
                        var old = rates.GetValueOrDefault(type);
                        // Only these two types use source wound tiers in the shared blood system.
                        var puncture = type == "Piercing";
                        var floor = type == "Slash" || puncture ? BloodstreamSystem.RockhillClotFloor(value, puncture) : 0f;
                        var step = type == "Slash" ? 0.02f : puncture ? 0.01f : 0.33f;
                        rates[type] = new(old.Rate + share, old.Floor + floor * share / value,
                            old.ClotStep + step * share / value);
                    }
                }
            }
        }
        else if (delta < -BleedEpsilon && !anatomy.ApplyingLocalBleedClosure)
        {
            if (args.PassiveClotting)
            {
                var planned = 0f;
                var known = 0f;
                foreach (var rates in anatomy.LocalBleeding.Values)
                foreach (var state in rates.Values)
                {
                    known += state.Rate;
                    planned += MathF.Min(state.ClotStep, MathF.Max(0f, state.Rate - state.Floor));
                }

                planned += MathF.Min(MathF.Max(0f, previous - known), anatomy.NativeClotting);
                var multiplier = planned > BleedEpsilon ? -delta / planned : 0f;
                foreach (var rates in anatomy.LocalBleeding.Values)
                foreach (var type in rates.Keys.ToArray())
                {
                    var s = rates[type];
                    var clot = MathF.Min(s.ClotStep, MathF.Max(0f, s.Rate - s.Floor)) * multiplier;
                    rates[type] = s with { Rate = MathF.Max(0f, s.Rate - clot) };
                }
            }
            else
            {
                var reduction = -delta;
                if (args.InjuryBleed != null && anatomy.ScopedMeleeZone is { } cauterized &&
                    anatomy.LocalBleeding.TryGetValue(ResolveZone(uid, cauterized), out var rates))
                {
                    var local = SumRates(rates);
                    if (local > BleedEpsilon)
                    {
                        var localReduction = MathF.Min(local, reduction);
                        ScaleRates(rates, (local - localReduction) / local);
                        reduction -= localReduction;
                        previous -= localReduction;
                    }
                }

                if (reduction > BleedEpsilon && previous > BleedEpsilon)
                {
                    var scale = Math.Clamp(current / previous, 0f, 1f);
                    foreach (var allRates in anatomy.LocalBleeding.Values)
                        ScaleRates(allRates, scale);
                }
            }
        }

        var arterialChange = args.CurrentArterial - args.PreviousArterial;
        RockhillHitZone? newArtery = null;
        if (args.CurrentArterial <= BleedEpsilon)
            anatomy.LocalArterialBleeding.Clear();
        else if (arterialChange > BleedEpsilon && anatomy.ScopedMeleeZone is { } arterySite)
        {
            // Only a Volf's cut currently requests a separate arterial wound.
            var zone = ResolveZone(uid, arterySite);
            if (anatomy.LocalArterialBleeding.TryAdd(zone, new("Slash", arterialChange, _timing.CurTime + ArterialLimbDuration)))
                newArtery = zone;
        }
        else if (arterialChange < -BleedEpsilon && !anatomy.ApplyingLocalBleedClosure)
        {
            var scale = args.CurrentArterial / args.PreviousArterial;
            foreach (var site in anatomy.LocalArterialBleeding.Keys.ToArray())
            {
                var artery = anatomy.LocalArterialBleeding[site];
                anatomy.LocalArterialBleeding[site] = artery with { Rate = artery.Rate * scale };
            }
        }

        if (newArtery != null || arterialChange < -BleedEpsilon)
            UpdateArterialPain(uid, anatomy, newArtery);

        if (RefreshBleedingVisuals(anatomy, args.Current))
            Dirty(uid, anatomy);
    }

    private static float SumRates(Dictionary<ProtoId<DamageTypePrototype>, RockhillLocalBleed> rates)
    {
        var sum = 0f;
        foreach (var state in rates.Values)
            sum += state.Rate;

        return sum;
    }

    private static void ScaleRates(Dictionary<ProtoId<DamageTypePrototype>, RockhillLocalBleed> rates, float scale)
    {
        foreach (var type in rates.Keys.ToArray())
        {
            var s = rates[type];
            var remaining = s.Rate * scale;
            if (remaining > BleedEpsilon)
                rates[type] = new(remaining, s.Floor * scale, s.ClotStep * scale);
            else
                rates.Remove(type);
        }
    }

    private static bool RefreshBleedingVisuals(RockhillVitalityComponent anatomy, float actualRate)
    {
        ushort zones = 0;
        ushort arteryZones = 0;
        var known = 0f;
        foreach (var (zone, rates) in anatomy.LocalBleeding)
        {
            var local = SumRates(rates);
            known += local;
            if (local > BleedEpsilon && actualRate > BleedEpsilon)
                zones |= (ushort) (1 << (int) zone);
        }

        foreach (var (zone, artery) in anatomy.LocalArterialBleeding)
        {
            known += artery.Rate;
            if (artery.Rate > BleedEpsilon && actualRate > BleedEpsilon)
                arteryZones |= (ushort) (1 << (int) zone);
        }

        var unknown = actualRate - known > BleedEpsilon;
        zones |= arteryZones;
        if (anatomy.AbdominalBleedRate > BleedEpsilon)
            zones |= (ushort) (1 << (int) RockhillHitZone.Stomach);
        var changed = anatomy.BleedingZones != zones || anatomy.ArterialBleedingZones != arteryZones ||
            anatomy.HasUnlocalizedBleeding != unknown;
        anatomy.BleedingZones = zones;
        anatomy.ArterialBleedingZones = arteryZones;
        anatomy.HasUnlocalizedBleeding = unknown;
        return changed;
    }
}