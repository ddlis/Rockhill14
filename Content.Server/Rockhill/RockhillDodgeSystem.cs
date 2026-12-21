using System.Numerics;
using Content.Shared.ActionBlocker;
using Content.Shared.CombatMode;
using Content.Shared.Gravity;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Physics;
using Content.Shared.Rockhill;
using Content.Shared.Standing;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Collision.Shapes;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Dynamics;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server.Rockhill;

public sealed class RockhillDodgeSystem : EntitySystem
{
    [Dependency] private readonly SharedCombatModeSystem _combat = default!;
    [Dependency] private readonly ActionBlockerSystem _blocker = default!;
    [Dependency] private readonly StandingStateSystem _standing = default!;
    [Dependency] private readonly RockhillSprintSystem _sprint = default!;
    [Dependency] private readonly SharedGravitySystem _gravity = default!;
    [Dependency] private readonly SharedTransformSystem _xform = default!;
    [Dependency] private readonly SharedPhysicsSystem _physics = default!;
    [Dependency] private readonly RayCastSystem _cast = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    private const float Clearance = 0.85f;
    private const float SidestepSpeed = 5f;
    private static readonly TimeSpan MotionDuration = TimeSpan.FromSeconds(0.12);
    private static readonly SoundPathSpecifier DodgeSound = new("/Audio/Rockhill/dodge.ogg");

    public override void Initialize()
    {
        SubscribeNetworkEvent<RockhillSelectDodgeEvent>(OnIntent);
        SubscribeLocalEvent<RockhillCharacterStatsComponent, RockhillIncomingMeleeEvent>(OnIncoming);
    }

    private void OnIntent(RockhillSelectDodgeEvent message, EntitySessionEventArgs args)
    {
        if (args.SenderSession.AttachedEntity is {} actor && GetNetEntity(actor) == message.Actor)
            SetIntent(actor, message.Enabled);
    }

    internal void SetIntent(EntityUid actor, bool enabled)
    {
        if (!TryComp<RockhillCharacterStatsComponent>(actor, out var stats) || stats.DodgeSelected == enabled)
            return;
        stats.DodgeSelected = enabled;
        Dirty(actor, stats);
    }

    private void OnIncoming(EntityUid victim, RockhillCharacterStatsComponent stats, RockhillIncomingMeleeEvent ev)
    {
        if (!ev.Dodged && stats.DodgeSelected && _combat.IsInCombatMode(victim))
            ev.Dodged = TryDodge(victim, ev.Attacker);
    }

    // Redmoon do_dodge: default attacker defprob 50, untrained STASPD difference ×10,
    // no facing term. Weapon balance and combat-skill equivalents are not present in Rockhill.
    internal static float Chance(int defenderSpeed, int attackerSpeed, int baseChance = 50) =>
        Math.Clamp(baseChance + 10f * (defenderSpeed - attackerSpeed), 5f, 90f) / 100f;

    internal bool TryDodge(EntityUid victim, EntityUid attacker, float? roll = null)
    {
        if (victim == attacker ||
            !TryComp<RockhillCharacterStatsComponent>(victim, out var stats) || !stats.DodgeSelected ||
            !TryComp<RockhillSprintComponent>(victim, out var pool) || pool.Current <= 0f || pool.ExhaustionAge >= 0f ||
            !TryComp<MobStateComponent>(victim, out var mob) || mob.CurrentState != MobState.Alive ||
            !_combat.IsInCombatMode(victim) || !_blocker.CanMove(victim) || _standing.IsDown(victim) ||
            _gravity.IsWeightless(victim) ||
            (TryComp<PullableComponent>(victim, out var pulled) && pulled.BeingPulled) ||
            (TryComp<PullableComponent>(attacker, out var held) && held.Puller == victim) ||
            !TryComp<PhysicsComponent>(victim, out var body) || !body.CanCollide ||
            !TryComp<TransformComponent>(victim, out var xf) || !TryComp<TransformComponent>(attacker, out var source) ||
            xf.MapID == MapId.Nullspace || source.MapID != xf.MapID)
            return false;

        if (TryComp<RockhillDodgeMotionComponent>(victim, out var motion) && motion.Until > _timing.CurTime)
            return false;

        var facingIndependent = _xform.GetWorldPosition(victim) - _xform.GetWorldPosition(attacker);
        if (facingIndependent.LengthSquared() < 0.0001f)
            return false;

        // The pinned Redmoon Volf has STASPD 13 and defprob 35. This does not alter wolf movement.
        var volf = HasComp<RockhillVolfBiteComponent>(attacker);
        var attackSpeed = volf ? 13 : CompOrNull<RockhillCharacterStatsComponent>(attacker)?.EffectiveSpeed ?? 10;
        if ((roll ?? _random.NextFloat()) >= Chance(stats.EffectiveSpeed, attackSpeed, volf ? 35 : 50))
            return false;

        var perpendicular = Vector2.Normalize(new Vector2(-facingIndependent.Y, facingIndependent.X));
        if (!PathClear(victim, xf.MapID, perpendicular))
        {
            perpendicular = -perpendicular;
            if (!PathClear(victim, xf.MapID, perpendicular))
                return false;
        }

        if (!_sprint.TrySpendStamina(victim, 10f) || pool.Current <= 0f)
            return false;
        // Prevent a second hit from replacing the current physical sidestep impulse.
        motion ??= EnsureComp<RockhillDodgeMotionComponent>(victim);
        motion.Until = _timing.CurTime + MotionDuration;
        motion.Frame = xf.ParentUid;
        // Actual physical velocity, not a coordinate snap. Physics retains collision enforcement.
        // The body velocity is parent-relative; rotate the world direction into its frame.
        var localDirection = (-_xform.GetWorldRotation(xf.ParentUid)).RotateVec(perpendicular);
        motion.Velocity = localDirection * SidestepSpeed;
        Dirty(victim, motion);
        _physics.SetLinearVelocity(victim, motion.Velocity, body: body);
        _audio.PlayPvs(DodgeSound, victim);
        return true;
    }

    private bool PathClear(EntityUid victim, MapId map, Vector2 direction)
    {
        var blocked = false;
        _cast.CastShape(map, new PhysShapeCircle(0.35f), _physics.GetPhysicsTransform(victim), direction * Clearance,
            new QueryFilter
            {
                LayerBits = (int) CollisionGroup.MobLayer,
                MaskBits = (int) CollisionGroup.MobMask,
                IsIgnored = uid => uid == victim,
            },
            (FixtureProxy _, Vector2 _, Vector2 _, float _, ref RayResult _) =>
            {
                blocked = true;
                return 0f;
            });
        return !blocked;
    }
}
