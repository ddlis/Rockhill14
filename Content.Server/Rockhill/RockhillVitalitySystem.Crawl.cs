using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Rockhill;
using Content.Shared.Standing;

namespace Content.Server.Rockhill;

public sealed partial class RockhillVitalitySystem
{
    public static float NativeCrawlSpeed(int effectiveSpeed, int athletics, int disabledLegs, int usableArms,
        int dislocatedLegs, bool softCritical)
    {
        // BYOND delays are additive deciseconds. Both SS14 movement inputs use the WALK
        // delay while prone so releasing the walk key cannot make a pawn sprint-crawl.
        var delay = 3f + 7f + (1f - effectiveSpeed * 0.08f) - athletics / 15f
            + (softCritical ? 1f : 0f) + disabledLegs * 3f + dislocatedLegs * 2f;
        if (disabledLegs == 2 && usableArms == 1)
            delay += 3f;
        return 10f / MathF.Max(1f, delay);
    }

    private float GetRockhillCrawlSpeed(EntityUid uid, RockhillVitalityComponent anatomy)
    {
        if (!_standing.IsDown(uid) || !_mobState.IsAlive(uid) && !anatomy.SoftCritical)
            return 0f;

        var now = _timing.CurTime;
        var stats = CompOrNull<RockhillCharacterStatsComponent>(uid);
        var capacity = 100f * MathF.Max(0.1f, (stats?.EffectiveConstitution ?? 10) / 10f);
        var disabled = (IsLegFunctionDisabled(anatomy, RockhillHitZone.LeftLeg, capacity, now) ? 1 : 0) +
            (IsLegFunctionDisabled(anatomy, RockhillHitZone.RightLeg, capacity, now) ? 1 : 0);
        var arms = (IsArmDisabled(uid, anatomy, RockhillHitZone.LeftArm, now) ? 0 : 1) +
            (IsArmDisabled(uid, anatomy, RockhillHitZone.RightArm, now) ? 0 : 1);
        var dislocations = (anatomy.HasDislocation(RockhillHitZone.LeftLeg) ? 1 : 0) +
            (anatomy.HasDislocation(RockhillHitZone.RightLeg) ? 1 : 0);
        return NativeCrawlSpeed(stats?.EffectiveSpeed ?? 10, CompOrNull<RockhillSprintComponent>(uid)?.Athletics ?? 0,
            disabled, arms, dislocations, anatomy.SoftCritical);
    }

    private void RefreshRockhillCrawlProfile(EntityUid uid, RockhillVitalityComponent anatomy)
    {
        var speed = GetRockhillCrawlSpeed(uid, anatomy);
        if (MathHelper.CloseTo(speed, anatomy.CachedCrawlSpeed))
            return;

        anatomy.CachedCrawlSpeed = speed;
        _movement.RefreshMovementSpeedModifiers(uid);
    }

    private void OnRockhillStood(EntityUid uid, RockhillVitalityComponent anatomy, StoodEvent args) =>
        RefreshRockhillCrawlProfile(uid, anatomy);

    private bool TryRefreshRockhillCrawlSpeed(EntityUid uid, RockhillVitalityComponent anatomy,
        RefreshMovementSpeedModifiersEvent args, float bloodSpeed)
    {
        var speed = GetRockhillCrawlSpeed(uid, anatomy) * bloodSpeed;
        if (!MathHelper.CloseTo(anatomy.CrawlPredictionSpeed, speed))
        {
            anatomy.CrawlPredictionSpeed = speed;
            Dirty(uid, anatomy);
        }
        if (speed <= 0f || !TryComp<MovementSpeedModifierComponent>(uid, out var modifier) ||
            modifier.BaseWalkSpeed <= 0f || modifier.BaseSprintSpeed <= 0f)
            return false;

        args.ModifySpeed(speed / modifier.BaseWalkSpeed, speed / modifier.BaseSprintSpeed);
        return true;
    }
}
