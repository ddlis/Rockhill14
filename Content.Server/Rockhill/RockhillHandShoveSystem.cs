using System.Linq;
using System.Numerics;
using Content.Shared.ActionBlocker;
using Content.Shared.Actions.Events;
using Content.Shared.Buckle;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Systems;
using Content.Shared.Physics;
using Content.Shared.Rockhill;
using Content.Shared.Standing;
using Content.Shared.Stunnable;
using Content.Shared.Weapons.Melee;
using Robust.Shared.Map;
using Robust.Shared.Physics.Collision.Shapes;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Dynamics;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server.Rockhill;

[RegisterComponent]
public sealed partial class RockhillShoveRecoveryComponent : Component
{
    public TimeSpan Until;
}

public sealed class RockhillHandShoveSystem : EntitySystem
{
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedMeleeWeaponSystem _melee = default!;
    [Dependency] private StandingStateSystem _standing = default!;
    [Dependency] private MobStateSystem _mobs = default!;
    [Dependency] private SharedBuckleSystem _buckle = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private ActionBlockerSystem _blocker = default!;
    [Dependency] private SharedTransformSystem _xform = default!;
    [Dependency] private SharedPhysicsSystem _physics = default!;
    [Dependency] private RayCastSystem _cast = default!;
    [Dependency] private SharedStunSystem _stun = default!;
    [Dependency] private MovementSpeedModifierSystem _movement = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private IGameTiming _timing = default!;

    private static readonly TimeSpan ShoveCooldown = TimeSpan.FromSeconds(1.2);
    private static readonly TimeSpan ShoveSlow = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan TargetFall = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan CollateralFall = TimeSpan.FromSeconds(1);

    public override void Initialize()
    {
        SubscribeLocalEvent<RockhillHandIntentStateComponent, RockhillBareShoveActionEvent>(OnShove);
        SubscribeLocalEvent<RockhillShoveRecoveryComponent, RefreshMovementSpeedModifiersEvent>(OnSlow);
    }

    private void OnShove(EntityUid user, RockhillHandIntentStateComponent state, RockhillBareShoveActionEvent action)
    {
        if (action.Intent == RockhillHandIntent.Shove && state.Selected == action.Intent)
            TryShove(user, action.Target);
    }

    internal static float DisplacementChance(int strength, int constitution)
    {
        var difference = strength - constitution;
        return Math.Clamp(30 + (Math.Abs(difference) > 1 ? 10 * difference : 0), 0, 100) / 100f;
    }

    internal bool TryShove(EntityUid user, EntityUid victim, float? roll = null)
    {
        var hand = _hands.GetActiveHand(user);
        if (user == victim || _standing.IsDown(user) || HasComp<KnockedDownComponent>(user) ||
            !_mobs.IsAlive(user) || _mobs.IsDead(victim) || _buckle.IsBuckled(victim) || hand == null ||
            _hands.GetActiveItem(user) != null || !_hands.IsRockhillHandUsable(user, hand) ||
            !TryComp<RockhillHandIntentStateComponent>(user, out var state) || state.Selected != RockhillHandIntent.Shove ||
            !TryComp<RockhillCharacterStatsComponent>(user, out var source) ||
            !TryComp<PhysicsComponent>(victim, out var body) || !body.CanCollide ||
            !_blocker.CanAttack(user, victim) || !_interaction.IsAccessible(user, victim) ||
            !_interaction.InRangeUnobstructed(user, victim, range: 1.5f))
            return false;

        var start = _xform.GetMapCoordinates(victim);
        var attacker = _xform.GetMapCoordinates(user);
        if (start.MapId == MapId.Nullspace || attacker.MapId != start.MapId || _timing.CurTime < state.NextShoveAt)
            return false;

        var grid = Transform(victim).GridUid;
        var frame = grid ?? Transform(victim).MapUid;
        if (frame is not { } frameUid)
            return false;

        var localStart = _xform.ToCoordinates(frameUid, start);
        var localAttacker = _xform.ToCoordinates(frameUid, attacker);
        var tileDelta = new Vector2(MathF.Floor(localStart.Position.X) - MathF.Floor(localAttacker.Position.X),
            MathF.Floor(localStart.Position.Y) - MathF.Floor(localAttacker.Position.Y));
        if (tileDelta == Vector2.Zero)
            return false;

        state.NextShoveAt = _timing.CurTime + ShoveCooldown;

        var held = _hands.GetActiveItem(victim);
        var block = new DisarmAttemptEvent(victim, user, held);
        if (held is { } item)
            RaiseLocalEvent(item, ref block);
        RaiseLocalEvent(victim, ref block);
        if (block.Cancelled)
            return false;

        // A valid shove shows the motion even when it fails to displace the target.
        _melee.PlayRockhillShoveAnimation(user, start);
        _interaction.DoContactInteraction(user, victim);
        var spent = new RockhillShoveSpentEvent(false);
        RaiseLocalEvent(user, ref spent);

        var constitution = CompOrNull<RockhillCharacterStatsComponent>(victim)?.EffectiveConstitution ?? 10;
        if ((roll ?? _random.NextFloat()) >= DisplacementChance(source.EffectiveStrength, constitution))
        {
            ApplySlow(victim);
            return true;
        }

        // A Redmoon shove takes one adjacent grid step. Check the whole swept space, including
        // doors and walls, before relocating; only a mob/table collision causes a fall.
        var destination = localStart.Offset(tileDelta.GetDir().ToVec());
        var worldDestination = _xform.ToMapCoordinates(destination);
        if (worldDestination.MapId != start.MapId)
            return false;
        var nearest = 1f;
        EntityUid? obstacle = null;
        _cast.CastShape(start.MapId, new PhysShapeCircle(0.32f), _physics.GetPhysicsTransform(victim),
            worldDestination.Position - start.Position, new QueryFilter
            {
                LayerBits = (int) (CollisionGroup.MobLayer | CollisionGroup.MidImpassable),
                MaskBits = (int) (CollisionGroup.MobMask | CollisionGroup.InteractImpassable),
                IsIgnored = uid => uid == victim || uid == user,
            },
            (FixtureProxy fixture, Vector2 point, Vector2 normal, float fraction, ref RayResult result) =>
            {
                if (fraction <= nearest)
                {
                    nearest = fraction;
                    obstacle = fixture.Entity;
                }
                return nearest;
            });

        if (obstacle is not { } hit)
        {
            _xform.SetCoordinates(victim, destination);
            ApplySlow(victim);
        }
        else if (HasComp<MobStateComponent>(hit) && !_mobs.IsDead(hit))
        {
            _stun.TryKnockdown(victim, TargetFall, autoStand: false, drop: false);
            if (!_buckle.IsBuckled(hit))
                _stun.TryKnockdown(hit, CollateralFall, autoStand: false, drop: false);
        }
        else if (MetaData(hit).EntityPrototype is { } prototype &&
            _prototypes.EnumerateAllParents<EntityPrototype>(prototype.ID, includeSelf: true).Any(p => p.id == "TableBase"))
        {
            _stun.TryKnockdown(victim, TargetFall, autoStand: false, drop: false);
        }
        else
            ApplySlow(victim);

        return true;
    }

    private void ApplySlow(EntityUid target)
    {
        if (HasComp<RockhillShoveRecoveryComponent>(target))
            return;

        var recovery = EnsureComp<RockhillShoveRecoveryComponent>(target);
        recovery.Until = _timing.CurTime + ShoveSlow;
        _movement.RefreshMovementSpeedModifiers(target);
    }

    private void OnSlow(EntityUid entity, RockhillShoveRecoveryComponent recovery, RefreshMovementSpeedModifiersEvent args)
    {
        if (_timing.CurTime < recovery.Until)
            args.ModifySpeed(0.85f, 0.85f);
    }

    public override void Update(float frameTime)
    {
        var query = EntityQueryEnumerator<RockhillShoveRecoveryComponent>();
        while (query.MoveNext(out var entity, out var recovery))
        {
            if (recovery.Until > _timing.CurTime)
                continue;
            RemCompDeferred<RockhillShoveRecoveryComponent>(entity);
            _movement.RefreshMovementSpeedModifiers(entity);
        }
    }
}
