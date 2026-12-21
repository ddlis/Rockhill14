using Content.Shared.ActionBlocker;
using Content.Shared.Eye.Blinding.Systems;
using Content.Shared.Humanoid;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Movement.Pulling.Events;
using Content.Shared.Pulling.Events;
using Content.Shared.Rockhill;
using Content.Shared.Stunnable;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Melee.Events;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Timing;

namespace Content.Server.Rockhill;

public sealed partial class RockhillSprintSystem
{
    [Dependency] private readonly ActionBlockerSystem _blocker = default!;
    [Dependency] private readonly SharedStunSystem _stun = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly BlurryVisionSystem _blur = default!;
    [Dependency] private readonly IGameTiming _time = default!;

    private static readonly SoundPathSpecifier MalePant = new("/Audio/Rockhill/fatigue-male.ogg");
    private static readonly SoundCollectionSpecifier FemalePant = new("RockhillFemaleFatigue");

    private void InitializeExertion()
    {
        SubscribeLocalEvent<MeleeWeaponComponent, MeleeHitEvent>(OnMeleeExertion);
        SubscribeLocalEvent<RockhillSprintComponent, RockhillShoveSpentEvent>(OnShove);
        SubscribeLocalEvent<RockhillSprintComponent, StartPullAttemptEvent>(OnGrabAttempt);
        SubscribeLocalEvent<RockhillSprintComponent, PullStartedMessage>(OnGrab);
        SubscribeLocalEvent<RockhillSprintComponent, GetBlurEvent>(OnFatigueBlur);
    }

    private void BeginExhaustion(EntityUid uid, RockhillSprintComponent comp)
    {
        if (comp.ExhaustionAge >= 0)
            return;
        comp.ExhaustionAge = 0;
        comp.FallOnExhaustion = comp.Energy <= 0f;
        // Redmoon: last_fatigued = now + 3 seconds, followed by the normal delay.
        comp.RecoveryRemaining = comp.RecoveryDelay + 3f;
        if (TryComp<RockhillCharacterStatsComponent>(uid, out var stats))
        {
            stats.ExhaustionPulseUntil = _time.CurTime + TimeSpan.FromSeconds(1);
            Dirty(uid, stats);
        }
        _blur.UpdateBlurMagnitude(uid);
        SoundSpecifier pant = CompOrNull<HumanoidProfileComponent>(uid)?.Sex == Sex.Female ? FemalePant : MalePant;
        _audio.PlayPvs(pant, uid);
    }

    private static void OnFatigueBlur(EntityUid uid, RockhillSprintComponent comp, GetBlurEvent ev)
    {
        if (comp.ExhaustionAge is >= 0f and < 1f)
            ev.Blur += 2f;
    }

    private void AdvanceExhaustion(EntityUid uid, RockhillSprintComponent comp, float dt)
    {
        if (comp.ExhaustionAge < 0f)
            return;
        var before = comp.ExhaustionAge;
        var age = comp.ExhaustionAge += dt;
        if (before < 1f && age >= 1f)
        {
            _blur.UpdateBlurMagnitude(uid); // Recalculate from all sources; do not cure eye damage.
            if (age < 4f)
            {
                SetExhaustionLock(uid, true);
                if (comp.FallOnExhaustion)
                    _stun.TryKnockdown(uid, TimeSpan.FromSeconds(4f - age), autoStand: false, drop: false);
            }
        }
        if (age < 4f)
            return;
        SetExhaustionLock(uid, false);
        comp.ExhaustionAge = -1f;
        comp.FallOnExhaustion = false;
    }

    private void SetExhaustionLock(EntityUid uid, bool locked)
    {
        if (!TryComp<RockhillCharacterStatsComponent>(uid, out var stats) ||
            stats.ExhaustionMovementLocked == locked)
            return;
        stats.ExhaustionMovementLocked = locked;
        Dirty(uid, stats);
        _blocker.UpdateCanMove(uid); // Never unconditionally unlock another source of immobilization.
    }

    // Pinned Redmoon intents.dm: releasedrain/misscost 1/1 armed, 5/5 innate.
    // Rockhill tuning: ordinary human fists cost 3 on a living hit or 6 on an empty miss.
    // item_attack.dm: solid object +5 and strong/swift living hit +10.
    // STRONG is a selected targeted strike, not the ordinary wide arc.
    // A single committed swing is billed once, not once per victim in an arc.
    private void OnMeleeExertion(EntityUid uid, MeleeWeaponComponent weapon, MeleeHitEvent ev)
    {
        if (!ev.IsHit || !HasComp<RockhillSprintComponent>(ev.User))
            return; // Examine/prediction must not incur cost.
        var release = ev.Weapon == ev.User ? 5f : 1f;
        var livingTarget = false;
        var surcharge = ev.HitEntities.Count == 0 ? release : 0f;
        foreach (var target in ev.HitEntities)
        {
            if (HasComp<MobStateComponent>(target))
            {
                livingTarget |= IsLivingGrab(target);
                surcharge = Math.Max(surcharge, ev.RockhillStrongStrike && IsLivingGrab(target) ? 10f : 0f);
            }
            else if (ev.BaseDamage.GetTotal() > 1)
                surcharge = Math.Max(surcharge, 5f);
        }
        if (ev.Weapon == ev.User && !ev.Direction.HasValue &&
            TryComp<HumanoidProfileComponent>(ev.User, out var humanoid) && humanoid.Species == "Human" &&
            !HasComp<RockhillVolfBiteComponent>(ev.User) &&
            (ev.HitEntities.Count == 0 || ev.HitEntities.Count == 1 && livingTarget))
        {
            TrySpendStamina(ev.User, ev.HitEntities.Count == 0 ? 6f : 3f);
            return;
        }
        TrySpendStamina(ev.User, release + surcharge);
    }

    private void OnShove(EntityUid uid, RockhillSprintComponent comp, ref RockhillShoveSpentEvent ev)
    {
        // Native SS14 disarm/shove maps to unarmed/shove: base release 1, extra 5 on miss.
        TrySpendStamina(uid, ev.Missed ? 6f : 1f);
    }

    private bool IsLivingGrab(EntityUid uid) =>
        TryComp<MobStateComponent>(uid, out var mob) && mob.CurrentState != MobState.Dead;

    private void OnGrabAttempt(EntityUid uid, RockhillSprintComponent comp, StartPullAttemptEvent ev)
    {
        if (IsLivingGrab(ev.Pulled) && (comp.Current <= 0f || comp.ExhaustionAge >= 0f))
            ev.Cancel();
    }

    private void OnGrab(EntityUid uid, RockhillSprintComponent comp, PullStartedMessage ev)
    {
        // Not the already-held grab object's 2-point follow-up; this is the initial unarmed grab (8).
        if (!ev.RockhillGrapple && uid == ev.PullerUid && IsLivingGrab(ev.PulledUid))
            TrySpendStamina(uid, 8f);
    }
}
