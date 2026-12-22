using System.Linq;
using Content.Shared.Body;
using Content.Shared.Body.Components;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Rockhill;
using Robust.Shared.Containers;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server.Rockhill;

public sealed partial class RockhillVitalitySystem
{
    internal const float AbdominalOpenBleed = 20f;
    internal const float AbdominalClotFloor = 10f;
    internal const float AbdominalClotStep = 0.02f;
    [Dependency] private SharedContainerSystem _abdominalContainers = default!;
    [Dependency] private OrganRelationSystem _abdominalOrgans = default!;

    internal enum AbdominalCritical
    {
        None,
        Rupture,
        Artery,
    }

    internal static AbdominalCritical SelectAbdominalCritical(float torsoFraction, float dealt, float roll,
        bool canRupture, bool canArtery, bool pickRuptureFirst, float criticalMultiplier = 1f)
    {
        var chance = MathF.Round(Math.Clamp(torsoFraction, 0f, 1f) * 20f + dealt / 4f, MidpointRounding.AwayFromZero);
        if (dealt <= 0f || roll * 100f >= chance * criticalMultiplier)
            return AbdominalCritical.None;
        if (canRupture && (!canArtery || pickRuptureFirst))
            return AbdominalCritical.Rupture;
        return canArtery ? AbdominalCritical.Artery : AbdominalCritical.None;
    }

    internal void ApplyCommittedAbdominalInjury(EntityUid uid, EntityUid weapon, RockhillVitalityComponent anatomy,
        DamageSpecifier dealt)
    {
        if (!_mobState.IsAlive(uid) || anatomy.ScopedMeleeZone != RockhillHitZone.Stomach)
            return;

        var slash = Amount(dealt, "Slash").Float();
        var piercing = Amount(dealt, "Piercing").Float();
        // Explicit native classes take precedence. Existing stock melee weapons lack these tags;
        // classify an actual sharp hit narrowly here instead of changing the global bone-class fallback.
        ProtoId<DamageTypePrototype> type;
        if (TryComp<RockhillBoneStrikeComponent>(weapon, out var strike))
        {
            switch (strike.Class)
            {
                case RockhillBoneAttack.Cut:
                case RockhillBoneAttack.Chop:
                    type = "Slash";
                    break;
                case RockhillBoneAttack.Stab:
                case RockhillBoneAttack.Pick:
                    type = "Piercing";
                    break;
                case RockhillBoneAttack.Bite:
                    type = slash >= piercing ? "Slash" : "Piercing";
                    break;
                default:
                    return;
            }
        }
        else
            type = slash >= piercing ? "Slash" : "Piercing";

        var nativeClass = CompOrNull<RockhillBoneStrikeComponent>(weapon)?.Class ??
            (type == "Slash" ? RockhillBoneAttack.Cut : RockhillBoneAttack.Stab);
        if (_nativeArmor.PreventsCritical(uid, RockhillHitZone.Stomach, nativeClass))
            return;

        var sharp = Amount(dealt, type).Float();
        if (sharp <= 0f)
            return;
        var con = TryComp<RockhillCharacterStatsComponent>(uid, out var stats) ? stats.EffectiveConstitution : 10;
        var total = (LocalTotal(anatomy, RockhillHitZone.Chest, Brute) +
            LocalTotal(anatomy, RockhillHitZone.Chest, Burn)).Float();
        var result = SelectAbdominalCritical(total / (200f * MathF.Max(0.1f, con / 10f)), sharp,
            _painRandom.NextFloat(), !anatomy.HasAbdominalRupture,
            !anatomy.LocalArterialBleeding.ContainsKey(RockhillHitZone.Chest), _painRandom.Prob(0.5f),
            anatomy.ScopedLocalizedCriticalMultiplier);
        if (result == AbdominalCritical.Rupture)
            TryOpenAbdominalRupture(uid, anatomy, type);
        else if (result == AbdominalCritical.Artery)
            _blood.TryModifyBleedAmount(uid, 0f, arterialChange: 50f);
    }

    internal bool TryOpenAbdominalRupture(EntityUid uid, RockhillVitalityComponent anatomy, ProtoId<DamageTypePrototype> type)
    {
        if (anatomy.HasAbdominalRupture || !_mobState.IsAlive(uid))
            return false;
        anatomy.HasAbdominalRupture = true;
        anatomy.AbdominalWoundTreatmentRemaining = 100f;
        anatomy.AbdominalWoundType = type;
        anatomy.AbdominalBleedRate = AbdominalOpenBleed;
        anatomy.AbdominalImpactEnds = _timing.CurTime + TimeSpan.FromSeconds(2);
        foreach (var organ in _body.EnumerateOrgans<OrganComponent>(uid)
                     .Where(o => o.Comp1.Category == "Stomach" || o.Comp1.Category == "Liver").ToArray())
        {
            if (_abdominalContainers.TryRemoveFromContainer(organ.Owner, force: true))
                _abdominalOrgans.Orphan(organ.Owner);
        }
        RefreshBleedingVisuals(anatomy, CompOrNull<BloodstreamComponent>(uid)?.BleedAmount ?? 0f);
        Dirty(uid, anatomy);
        RefreshPainAfterBoneChange(uid, anatomy);
        _movement.RefreshMovementSpeedModifiers(uid);
        _woundAudio.PlayAbdominalWound(uid);
        _painPopup.PopupEntity(Loc.GetString("rockhill-abdominal-rupture"), uid, uid);
        EntityManager.System<RockhillImpactFeedbackSystem>().ShowArterialTrauma(uid);
        return true;
    }

    private static float TickAbdominalBleeding(RockhillVitalityComponent anatomy)
    {
        var oldRate = anatomy.AbdominalBleedRate;
        if (oldRate > AbdominalClotFloor)
            anatomy.AbdominalBleedRate = MathF.Max(AbdominalClotFloor, oldRate - AbdominalClotStep);
        return oldRate;
    }

    private void HealAbdominalDamage(EntityUid uid, RockhillVitalityComponent anatomy, RockhillHitZone zone,
        ProtoId<DamageTypePrototype> type, float amount, bool fullyHealed)
    {
        if (zone != RockhillHitZone.Chest || !anatomy.HasAbdominalRupture || anatomy.AbdominalWoundType != type)
            return;
        anatomy.AbdominalWoundTreatmentRemaining = fullyHealed ? 0f : MathF.Max(0f, anatomy.AbdominalWoundTreatmentRemaining - amount);
        if (anatomy.AbdominalWoundTreatmentRemaining > 0f)
            return;
        anatomy.HasAbdominalRupture = false;
        anatomy.AbdominalBleedRate = 0f;
        RefreshBleedingVisuals(anatomy, CompOrNull<BloodstreamComponent>(uid)?.BleedAmount ?? 0f);
        Dirty(uid, anatomy);
    }
}
