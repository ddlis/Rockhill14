using Content.Shared.Bed.Sleep;
using Content.Shared.Mobs.Systems;
using Content.Shared.Rockhill;
using Content.Shared.Standing;
using Content.Shared.StatusEffectNew;
using Content.Shared.Stunnable;

namespace Content.Server.Rockhill;

public sealed class RockhillHandTouchSystem : EntitySystem
{
    [Dependency] private MobStateSystem _mobs = default!;
    [Dependency] private StandingStateSystem _standing = default!;
    [Dependency] private SleepingSystem _sleeping = default!;
    [Dependency] private SharedStunSystem _stun = default!;
    [Dependency] private StatusEffectsSystem _status = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<RockhillHandIntentStateComponent, RockhillBareTouchActionEvent>(OnTouch);
    }

    private void OnTouch(EntityUid user, RockhillHandIntentStateComponent state, RockhillBareTouchActionEvent action)
    {
        if (action.Intent != RockhillHandIntent.Touch || !_standing.IsDown(action.Target) || _mobs.IsDead(action.Target))
            return;

        var victim = action.Target;
        // Touch shakes a prone character; it neither attacks nor heals anatomy, oxygen, or blood loss.
        // Physiological critical state, buckle/leg restrictions and the Rockhill rise DoAfter remain authoritative.
        _sleeping.TryWakeWithCooldown(victim, user);
        if (!_mobs.IsAlive(victim))
            return;

        _status.TryRemoveTime(victim, SharedStunSystem.StunId, TimeSpan.FromSeconds(6));
        _stun.TryRockhillHelpStand(victim, TimeSpan.FromSeconds(6));
    }
}
