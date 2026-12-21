using Content.Shared.Damage.Systems;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction.Events;
using Content.Shared.Popups;
using Content.Shared.Rockhill;
using Content.Shared.Standing;
using Content.Shared.Stunnable;
using Robust.Shared.Random;

namespace Content.Server.Rockhill;

public sealed partial class RockhillVitalitySystem
{
    private static readonly TimeSpan PainCheckInterval = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ShockCheckInterval = TimeSpan.FromSeconds(16);
    private static readonly TimeSpan ShockReelingDuration = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan PeriodicPainStunDuration = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ImpactStopDuration = TimeSpan.FromSeconds(0.8);
    private static readonly TimeSpan ArterialSlowDuration = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan ArterialLimbDuration = TimeSpan.FromSeconds(10);

    private static readonly TimeSpan LocalCrawlingDuration = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan ConcussionDuration = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan ConcussionInterval = TimeSpan.FromSeconds(7);

    [Dependency] private StandingStateSystem _standing = default!;
    [Dependency] private SharedPopupSystem _painPopup = default!;
    [Dependency] private RockhillWoundAudioSystem _woundAudio = default!;
    [Dependency] private IRobustRandom _painRandom = default!;
    [Dependency] private SharedHandsSystem _painHands = default!;

    internal static int PainCollapseChance(int endurance) => Math.Max(40 - 2 * endurance, 10);

    private static byte CalculatePain(RockhillVitalityComponent anatomy, float vitalCapacity, int endurance)
    {
        var limbCapacity = vitalCapacity / 2f;
        var pain = MathF.Min(100f,
            ZonePain(anatomy, RockhillHitZone.Head, vitalCapacity) + ZonePain(anatomy, RockhillHitZone.Neck, vitalCapacity) +
            ZonePain(anatomy, RockhillHitZone.Jaw, vitalCapacity) +
            ZonePain(anatomy, RockhillHitZone.LeftEye, vitalCapacity) +
            ZonePain(anatomy, RockhillHitZone.RightEye, vitalCapacity));
        foreach (var zone in Zones)
        {
            if (RockhillVitalityComponent.IsEye(zone) || zone is RockhillHitZone.Head or RockhillHitZone.Neck or RockhillHitZone.Jaw)
                continue;

            var capacity = zone == RockhillHitZone.Chest ? vitalCapacity : limbCapacity;
            pain += MathF.Min(100f, ZonePain(anatomy, zone, capacity));
        }

        // Redmoon compares the sum of the six capped body parts with Endurance × 10.
        return (byte) Math.Clamp(MathF.Floor(pain * 100f / (Math.Max(1, endurance) * 10f)), 0f, byte.MaxValue);
    }

    private bool RefreshPain(RockhillVitalityComponent anatomy, float vitalCapacity, int endurance, bool freshArtery = false)
    {
        var pain = CalculatePain(anatomy, vitalCapacity, endurance);
        if (pain == anatomy.PainPercent)
            return false;
        if (!freshArtery && anatomy.PainPercent < 80 && pain >= 80)
            anatomy.NextPainCheck = TimeSpanMax(anatomy.NextPainCheck, _timing.CurTime + PainCheckInterval);
        anatomy.PainPercent = pain;
        return true;
    }

    internal static float ArterialWoundPain(RockhillHitZone zone) => zone switch
    {
        RockhillHitZone.Chest => 100f,
        RockhillHitZone.Neck => 60f,
        _ => 50f,
    };

    private static float ZonePain(RockhillVitalityComponent anatomy, RockhillHitZone zone, float capacity)
    {
        var arterialPain = anatomy.LocalArterialBleeding.ContainsKey(zone) ? ArterialWoundPain(zone) : 0f;
        if (anatomy.BoneInjuries.TryGetValue(zone, out var bone))
            arterialPain += (bone.Fracture > 0f ? 100f : 0f) +
                (bone.Dislocation > 0f ? zone == RockhillHitZone.Neck ? 100f : 40f : 0f);
        var tissue = TotalPhysical(anatomy, zone);
        if (tissue <= 0 || !anatomy.LocalDamage.TryGetValue(zone, out var ledger))
            return arterialPain;

        // Rockhill keeps aggregate damage per site rather than BYOND wound datums.
        // Map the bruise scale to the pinned small/base/large bruise pain (5/10/25);
        // cuts and other tissue damage still contribute through their physical damage.
        var bruising = Amount(ledger, "Blunt").Float() / capacity;
        var bruisePain = bruising switch
        {
            >= 0.60f => 25f,
            >= 0.25f => 10f,
            >= 0.05f => 5f,
            _ => 0f,
        };
        return tissue * 100f / capacity + bruisePain + arterialPain;
    }

    private bool RefreshArterialLegImpairment(RockhillVitalityComponent anatomy, TimeSpan now)
    {
        var impaired = IsArteriallyImpaired(anatomy, RockhillHitZone.LeftLeg, now) ||
            IsArteriallyImpaired(anatomy, RockhillHitZone.RightLeg, now);
        var changed = anatomy.ArterialLegImpaired != impaired;
        anatomy.ArterialLegImpaired = impaired;
        return changed;
    }

    private static bool IsArteriallyImpaired(RockhillVitalityComponent anatomy, RockhillHitZone zone, TimeSpan now) =>
        anatomy.LocalArterialBleeding.TryGetValue(zone, out var wound) && wound.ImpairedUntil > now;

    private bool IsUsingDisabledArm(EntityUid uid, RockhillVitalityComponent anatomy, string? handId)
    {
        if (!_painHands.TryGetHand(uid, handId, out var hand))
            return false;
        var now = _timing.CurTime;
        return hand.Value.Location switch
        {
            HandLocation.Left => IsArmDisabled(uid, anatomy, RockhillHitZone.LeftArm, now),
            HandLocation.Right => IsArmDisabled(uid, anatomy, RockhillHitZone.RightArm, now),
            _ => false,
        };
    }

    private void OnArterialArmAttack(EntityUid uid, RockhillVitalityComponent anatomy, AttackAttemptEvent args)
    {
        var handId = args.Weapon is {} weapon && _painHands.IsHolding(uid, weapon.Owner, out var heldIn)
            ? heldIn : _painHands.GetActiveHand(uid);
        if (IsUsingDisabledArm(uid, anatomy, handId) ||
            (anatomy.HasFracture(RockhillHitZone.Jaw) || anatomy.HasFracture(RockhillHitZone.Head)) &&
            args.Weapon?.Comp.Animation == "WeaponArcBite")
            args.Cancel();
    }

    private void OnArterialArmUse(EntityUid uid, RockhillVitalityComponent anatomy, UseAttemptEvent args)
    {
        if (_painHands.IsHolding(uid, args.Used, out var handId) && IsUsingDisabledArm(uid, anatomy, handId))
            args.Cancel();
    }

    private void UpdateArterialPain(EntityUid uid, RockhillVitalityComponent anatomy, RockhillHitZone? newWound)
    {
        var now = _timing.CurTime;
        var stats = CompOrNull<RockhillCharacterStatsComponent>(uid);
        var vitalCapacity = 200f * Math.Max(0.1f, (stats?.Constitution ?? 10) / 10f);
        var changed = RefreshPain(anatomy, vitalCapacity, stats?.Endurance ?? 10, newWound != null);
        var refreshMovement = RefreshArterialLegImpairment(anatomy, now);
        RefreshBoneState(uid, anatomy, now);
        if (newWound != null && _mobState.IsAlive(uid))
        {
            // Fresh arterial bleed only. Another injury during this two-second window does not
            // restart it; ordinary bites and passive bleeding never feed the timer.
            if (anatomy.ArterialSlowEnds <= now)
            {
                anatomy.ArterialSlowEnds = now + ArterialSlowDuration;
                refreshMovement = true;
                _woundAudio.PlayCriticalWound(uid);
                _painPopup.PopupEntity(Loc.GetString("rockhill-pain-artery"), uid, uid);
                EntityManager.System<RockhillImpactFeedbackSystem>().ShowArterialTrauma(uid);
            }

            // Permit one normal pain roll promptly, without circumventing the existing cooldown.
            if (anatomy.PainPercent >= 100 && now >= anatomy.NextPainCheck)
                EvaluatePain(uid, anatomy, now, _painRandom.NextFloat());
        }

        if (changed)
            Dirty(uid, anatomy);
        if (refreshMovement)
            _movement.RefreshMovementSpeedModifiers(uid);
    }

    private void UpdatePain(EntityUid uid, RockhillVitalityComponent anatomy, TimeSpan now)
    {
        var refreshArterialMovement = anatomy.ArterialLegImpaired && RefreshArterialLegImpairment(anatomy, now);
        if (anatomy.ArterialSlowEnds != TimeSpan.Zero && anatomy.ArterialSlowEnds <= now)
        {
            anatomy.ArterialSlowEnds = TimeSpan.Zero;
            refreshArterialMovement = true;
        }
        if (anatomy.AbdominalImpactEnds != TimeSpan.Zero && anatomy.AbdominalImpactEnds <= now)
        {
            anatomy.AbdominalImpactEnds = TimeSpan.Zero;
            refreshArterialMovement = true;
        }
        if (refreshArterialMovement)
            _movement.RefreshMovementSpeedModifiers(uid);
        if (anatomy.ConcussionVision != 0 && (now >= anatomy.ConcussionEnds || !_mobState.IsAlive(uid)))
        {
            anatomy.ConcussionVision = 0;
            Dirty(uid, anatomy);
        }

        if (anatomy.AcutePainEnds != TimeSpan.Zero && anatomy.AcutePainEnds <= now)
        {
            anatomy.AcutePainEnds = TimeSpan.Zero;
            _movement.RefreshMovementSpeedModifiers(uid);
        }

        if (anatomy.ImpactPainBlocksMovement && anatomy.ImpactPainBlockingEnds <= now)
        {
            anatomy.ImpactPainBlocksMovement = false;
            Dirty(uid, anatomy);
            _blocker.UpdateCanMove(uid);
        }

        if (anatomy.PainShock != RockhillPainShock.None)
        {
            if (!_mobState.IsAlive(uid))
                SetPainShock(uid, anatomy, RockhillPainShock.None, now);
            else if (now >= anatomy.PainShockEnds)
            {
                var next = anatomy.PainShock switch
                {
                    RockhillPainShock.Reeling when anatomy.LocalPainShockZone != null => RockhillPainShock.Crawling,
                    RockhillPainShock.Reeling => RockhillPainShock.Stunned,
                    _ => RockhillPainShock.None,
                };
                SetPainShock(uid, anatomy, next, now);
            }
            return;
        }

        if (anatomy.PainPercent >= 80 && now >= anatomy.NextPainCheck && _mobState.IsAlive(uid))
            EvaluatePain(uid, anatomy, now, _painRandom.NextFloat());
    }

    /// <summary>Applies one periodic pain check; passed the rolled value so tests can exercise either outcome reliably.</summary>
    internal void EvaluatePain(EntityUid uid, RockhillVitalityComponent anatomy, TimeSpan now, float roll)
    {
        if (anatomy.SkeletalParalysis || anatomy.PainPercent < 80 || now < anatomy.NextPainCheck ||
            anatomy.PainShock != RockhillPainShock.None || !_mobState.IsAlive(uid))
            return;

        anatomy.NextPainCheck = now + PainCheckInterval;
        if (_standing.IsDown(uid))
            return;

        var endurance = TryComp<RockhillCharacterStatsComponent>(uid, out var stats) ? stats.EffectiveEndurance : 10;
        var threshold = PainCollapseChance(endurance) / 100f;
        if (anatomy.PainPercent >= 100 && roll < threshold)
        {
            anatomy.NextPainCheck = now + ShockCheckInterval;
            _woundAudio.PlayVoice(uid, RockhillWoundAudioSystem.VoiceCue.Scream);
            _painPopup.PopupEntity(Loc.GetString("rockhill-pain-shock"), uid, uid);
            SetPainShock(uid, anatomy, RockhillPainShock.Reeling, now);
        }
        else if (anatomy.PainPercent >= 100 || roll < threshold)
        {
            _woundAudio.PlayVoice(uid, RockhillWoundAudioSystem.VoiceCue.Pain);
            _painPopup.PopupEntity(Loc.GetString("rockhill-pain-strained"), uid, uid);
        }
    }

    private void SetPainShock(EntityUid uid, RockhillVitalityComponent anatomy, RockhillPainShock state, TimeSpan now)
    {
        anatomy.PainShock = state;
        anatomy.PainShockEnds = state switch
        {
            RockhillPainShock.Reeling => now + ShockReelingDuration,
            RockhillPainShock.Crawling => now + LocalCrawlingDuration,
            RockhillPainShock.Stunned => now + PeriodicPainStunDuration,
            _ => TimeSpan.Zero,
        };
        if (state == RockhillPainShock.None)
            anatomy.LocalPainShockZone = null;

        if (state == RockhillPainShock.Reeling)
        {
            anatomy.ImpactPainBlocksMovement = false;
            anatomy.ImpactPainBlockingEnds = TimeSpan.Zero;
            anatomy.AcutePainEnds = TimeSpan.Zero;
            EntityManager.System<RockhillSprintSystem>().Disable(uid);
            EntityManager.System<RockhillSneakSystem>().Disable(uid);
        }
        else if (state == RockhillPainShock.Crawling)
        {
            _painPopup.PopupEntity(Loc.GetString("rockhill-pain-crawl"), uid, uid);
        }
        else if (state == RockhillPainShock.Stunned)
        {
            // Redmoon immobilizes first, then applies both knockdown and stun. Rockhill uses five seconds.
            // This is not a change of consciousness and persists if a wound is treated.
            var stun = EntityManager.System<SharedStunSystem>();
            if (!stun.TryRockhillRest(uid))
                _standing.Down(uid);
            stun.TryUpdateStunDuration(uid, PeriodicPainStunDuration);
            _painPopup.PopupEntity(Loc.GetString("rockhill-periodic-pain-stunned"), uid, uid);
        }

        Dirty(uid, anatomy);
        _blocker.UpdateCanMove(uid);
        _movement.RefreshMovementSpeedModifiers(uid);
    }

    private static TimeSpan TimeSpanMax(TimeSpan first, TimeSpan second) => first > second ? first : second;

    // A local collapse is not a global pain roll, loss of consciousness, or a fracture diagnosis.
    // At ordinary Constitution both thresholds are 60 actual blunt, independently per zone.
    private static float LocalCollapseThreshold(int constitution) => 60f * Math.Max(0.1f, constitution / 10f);

    private static readonly Robust.Shared.Prototypes.ProtoId<Content.Shared.Damage.Prototypes.DamageTypePrototype>[] BluntTraumaTypes = ["Blunt"];

    private static float LocalBlunt(RockhillVitalityComponent anatomy, RockhillHitZone zone) =>
        zone == RockhillHitZone.Head
            ? HeadAndEyeTotal(anatomy, BluntTraumaTypes).Float()
            : anatomy.LocalDamage.TryGetValue(zone, out var ledger) ? Amount(ledger, "Blunt").Float() : 0f;

    private static bool HasSevereLocalBluntTrauma(RockhillVitalityComponent anatomy, RockhillHitZone zone, int constitution) =>
        LocalBlunt(anatomy, zone) >= LocalCollapseThreshold(constitution);

    private void ApplyLocalBluntTrauma(EntityUid uid, RockhillVitalityComponent anatomy, RockhillHitZone zone,
        int constitution, float impact, TimeSpan now)
    {
        if (zone is not (RockhillHitZone.LeftLeg or RockhillHitZone.RightLeg or RockhillHitZone.Head))
            return;

        var local = LocalBlunt(anatomy, zone);
        var threshold = LocalCollapseThreshold(constitution);
        var severe = local >= threshold;
        if (zone == RockhillHitZone.Head && impact > 10f && local >= threshold * 0.5f)
        {
            // One bounded visual episode: worsening can deepen it, but repeated strikes do not extend it.
            var vision = severe ? (byte) 80 : (byte) 45;
            if (anatomy.ConcussionVision > 0 && now < anatomy.ConcussionEnds)
            {
                if (vision > anatomy.ConcussionVision)
                {
                    anatomy.ConcussionVision = vision;
                    Dirty(uid, anatomy);
                }
            }
            else if (now >= anatomy.NextConcussion)
            {
                anatomy.ConcussionVision = vision;
                anatomy.ConcussionEnds = now + ConcussionDuration;
                anatomy.NextConcussion = now + ConcussionInterval;
                Dirty(uid, anatomy);
            }
        }

        if (!severe || zone == RockhillHitZone.Head && impact <= 10f ||
            anatomy.PainShock != RockhillPainShock.None || now < anatomy.NextLocalPainCollapse ||
            _standing.IsDown(uid) || !EntityManager.System<SharedStunSystem>().TryRockhillRest(uid))
            return;

        anatomy.NextLocalPainCollapse = now + ShockCheckInterval;
        anatomy.NextPainCheck = TimeSpanMax(anatomy.NextPainCheck, anatomy.NextLocalPainCollapse);
        anatomy.LocalPainShockZone = zone;
        _painPopup.PopupEntity(Loc.GetString(zone == RockhillHitZone.Head
            ? "rockhill-pain-head-collapse" : "rockhill-pain-leg-buckle"), uid, uid);
        SetPainShock(uid, anatomy, RockhillPainShock.Reeling, now);
    }

#pragma warning disable CS0618 // DamageChanged is the post-armor, actually applied amount.
    private void OnPainfulImpact(EntityUid uid, RockhillCharacterStatsComponent stats, DamageChangedEvent args)
#pragma warning restore CS0618
    {
        if (!args.DamageIncreased || args.DamageDelta is not { } damage ||
            args.Origin == null || _mobState.IsDead(uid) ||
            !TryComp<RockhillVitalityComponent>(uid, out var anatomy))
            return;

        // Source BRUTE covers blunt, cutting and piercing. Only anatomically blunt
        // damage contributes to the separate concussion / limb buckle thresholds.
        var trauma = 0f;
        foreach (var type in Brute)
            trauma += MathF.Max(0f, Amount(damage, type).Float());

        if (trauma <= 0f)
            return;

        var blunt = Amount(damage, "Blunt").Float();

        var selfInflicted = args.Origin == uid;
        var now = _timing.CurTime;
        var constitution = stats.EffectiveConstitution;
        if (anatomy.ScopedMeleeZone is { } aim)
        {
            var zone = ResolveZone(uid, aim);
            var anatomicalBone = RockhillVitalityComponent.IsEye(zone) ? RockhillHitZone.Head : zone;
            if (anatomy.ScopedBoneAttack is { } attack && (!selfInflicted || blunt > 0f))
                TryInjureBone(uid, anatomy, anatomicalBone, attack, damage, constitution, now);
            if (!selfInflicted && blunt > 0f && _mobState.IsAlive(uid) && !anatomy.BoneCrawl && !anatomy.SkeletalParalysis)
                ApplyLocalBluntTrauma(uid, anatomy, anatomicalBone, constitution, blunt, now);
        }

        if (selfInflicted || trauma <= 10f || !_mobState.IsAlive(uid) || anatomy.PainShock != RockhillPainShock.None)
            return;
        if (trauma > constitution * (10f / 3f))
        {
            if (_painRandom.NextFloat() < MathF.Min(1f, trauma * 0.03f))
                _woundAudio.PlayVoice(uid, RockhillWoundAudioSystem.VoiceCue.Scream);
            anatomy.ImpactPainBlockingEnds = now + ImpactStopDuration;
            if (!anatomy.ImpactPainBlocksMovement)
            {
                anatomy.ImpactPainBlocksMovement = true;
                Dirty(uid, anatomy);
                _blocker.UpdateCanMove(uid);
            }
        }
        else
        {
            var duration = TimeSpan.FromSeconds(Math.Clamp(trauma / 10f, 1f, 5f) / 10f);
            anatomy.AcutePainEnds = TimeSpanMax(anatomy.AcutePainEnds, now + duration);
            _movement.RefreshMovementSpeedModifiers(uid);
        }
    }
}
