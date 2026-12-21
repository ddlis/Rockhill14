using System.Linq;
using System.Numerics;
using Content.Server.Movement.Systems;
using Content.Shared.ActionBlocker;
using Content.Shared.CombatMode;
using Content.Shared.CombatMode.Pacification;
using Content.Shared.Gravity;
using Content.Shared.Throwing;
using Content.Shared.Cuffs;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Inventory.VirtualItem;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Events;
using Content.Shared.Buckle.Components;
using Content.Shared.Stunnable;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Pulling.Events;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Rockhill;
using Content.Shared.Standing;
using Robust.Shared.Map;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Events;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Player;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server.Rockhill;

[RegisterComponent]
public sealed partial class RockhillGrapplerComponent : Component
{
    public EntityUid Target;
    public readonly Dictionary<string, EntityUid> Grips = new();
    public TimeSpan NextAction;
    public bool MovementBlocked;
}

[RegisterComponent]
public sealed partial class RockhillGrappledComponent : Component
{
    public EntityUid Holder;
    public TimeSpan NextResist;
    public TimeSpan MoveUntil;
}

[RegisterComponent]
public sealed partial class RockhillGripRecoveryComponent : Component
{
    public TimeSpan Until;
}

[RegisterComponent]
public sealed partial class RockhillGripFlightComponent : Component
{
    public EntityUid Holder;
    public MapCoordinates Origin;
    public float Range;
    public Vector2 Direction;
    public TimeSpan Until;
}

[RegisterComponent]
public sealed partial class RockhillGripEscapeComponent : Component
{
    public TimeSpan Until;
}

/// <summary>Server-owned selected-limb grips. The stock distance joint is only the transport.</summary>
public sealed partial class RockhillGrappleSystem : EntitySystem
{
    private const float Reach = 1.5f;
    private const float GripThrowSpeed = 4f;
    private static readonly TimeSpan GrabDelay = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan MoveDelay = TimeSpan.FromSeconds(1.2);
    private static readonly TimeSpan ResistDelay = TimeSpan.FromSeconds(2);
    private static readonly SoundPathSpecifier GrabSound = new("/Audio/Rockhill/grip-start.ogg");
    private static readonly SoundPathSpecifier UpgradeSound = new("/Audio/Rockhill/grip-upgrade.ogg");
    private static readonly SoundPathSpecifier StruggleSound = new("/Audio/Rockhill/grip-struggle.ogg");
    private static readonly TimeSpan EscapeGrace = TimeSpan.FromSeconds(1.6);
    [Dependency] private readonly ActionBlockerSystem _blocker = default!;
    [Dependency] private readonly SharedCombatModeSystem _combat = default!;
    [Dependency] private readonly SharedCuffableSystem _cuffs = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly MobStateSystem _mobs = default!;
    [Dependency] private readonly PullingSystem _pulling = default!;
    [Dependency] private readonly RockhillSprintSystem _sprint = default!;
    [Dependency] private readonly StandingStateSystem _standing = default!;
    [Dependency] private readonly SharedVirtualItemSystem _virtual = default!;
    [Dependency] private readonly IGameTiming _time = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly PullController _pullController = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedStunSystem _stun = default!;
    [Dependency] private readonly SharedGravitySystem _gravity = default!;
    [Dependency] private readonly ThrowingSystem _throwing = default!;
    [Dependency] private readonly SharedPhysicsSystem _throwPhysics = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<RockhillVitalityComponent, RockhillHandIntentActionEvent>(OnBareHandAction);
        SubscribeLocalEvent<RockhillGrapplerComponent, RockhillGripWorldUseEvent>(OnWorldUse);
        SubscribeLocalEvent<RockhillGrapplerComponent, PullStoppedMessage>(OnPullStopped);
        SubscribeLocalEvent<RockhillGrapplerComponent, UpdateCanMoveEvent>(OnHolderMove);
        SubscribeLocalEvent<RockhillGripRecoveryComponent, UpdateCanMoveEvent>(OnRecoveryMove);
        SubscribeLocalEvent<RockhillGripFlightComponent, StopThrowEvent>(OnFlightStopped);
        SubscribeLocalEvent<RockhillGripFlightComponent, StartCollideEvent>(OnFlightImpact);
        SubscribeLocalEvent<RockhillGripFlightComponent, MoveInputEvent>(OnFlightInput);
        SubscribeLocalEvent<RockhillGrappledComponent, UpdateCanMoveEvent>(OnVictimMove);
        SubscribeLocalEvent<RockhillGrappledComponent, RockhillGripResistRequestedEvent>(OnResist);
        SubscribeLocalEvent<RockhillGrapplerComponent, PlayerDetachedEvent>(OnHolderDetached);
        SubscribeLocalEvent<RockhillGrappledComponent, PlayerDetachedEvent>(OnVictimDetached);
        SubscribeNetworkEvent<RockhillGripActionRequestEvent>(OnRequest);
    }

    private void OnBareHandAction(EntityUid actor, RockhillVitalityComponent component, RockhillHandIntentActionEvent args)
    {
        if (args.Intent != RockhillHandIntent.Grab)
            return;
        if (HasComp<RockhillVitalityComponent>(args.Target))
            TryGrab(actor, args.Target, args.Side);
        else if (!HasComp<Content.Shared.Mobs.Components.MobStateComponent>(args.Target))
            TryPullObject(actor, args.Target, args.Side);
    }

    private bool TryPullObject(EntityUid actor, EntityUid target, HandLocation side)
    {
        if (!TryGetFreeActiveHand(actor, side, out _) || !CanReach(actor, target) ||
            TryComp<RockhillGrapplerComponent>(actor, out _))
            return false;
        return _pulling.TryStartPull(actor, target);
    }

    private bool TryGetFreeActiveHand(EntityUid actor, HandLocation side, out string active)
    {
        active = _hands.GetActiveHand(actor) ?? string.Empty;
        return _hands.TryGetHand(actor, active, out var hand) && hand.Value.Location == side &&
            _hands.IsRockhillHandUsable(actor, active) && _hands.CanUseActiveHandForRockhillWorldAction(actor) &&
            _hands.GetHeldItem(actor, active) == null;
    }

    private bool CanReach(EntityUid actor, EntityUid target) =>
        actor != target && !TerminatingOrDeleted(target) &&
        _interaction.InRangeUnobstructed(actor, target, range: Reach);

    private bool CanSpend(EntityUid uid) => TryComp<RockhillSprintComponent>(uid, out var pool) &&
        pool.Current > 0 && pool.ExhaustionAge < 0;

    public bool TryGrab(EntityUid actor, EntityUid target, HandLocation side)
    {
        if (!TryComp<RockhillVitalityComponent>(actor, out var anatomy) || !HasComp<RockhillVitalityComponent>(target) ||
            !_mobs.IsAlive(actor) || _mobs.IsDead(target) || !_blocker.CanInteract(actor, target) ||
            !CanReach(actor, target) || !CanSpend(actor) || !TryGetFreeActiveHand(actor, side, out var hand) ||
            TryComp<RockhillGripRecoveryComponent>(actor, out var recovering) && recovering.Until > _time.CurTime ||
            TryComp<RockhillGripEscapeComponent>(target, out var escaped) && escaped.Until > _time.CurTime)
            return false;

        var holder = CompOrNull<RockhillGrapplerComponent>(actor);
        if (holder != null && (holder.Target != target || holder.NextAction > _time.CurTime || holder.Grips.ContainsKey(hand)))
            return false;

        var first = holder == null;
        if (first && !_pulling.TryStartPull(actor, target, rockhillGrapple: true))
            return false;
        if (!_pulling.IsRockhillGrapple(actor, target))
            return false;

        if (!_virtual.TrySpawnVirtualItemInHand(target, actor, out var gripItem, empty: hand, silent: true))
        {
            if (first && TryComp<PullableComponent>(target, out var pullable))
                _pulling.TryStopPull(target, pullable, actor);
            return false;
        }

        holder ??= EnsureComp<RockhillGrapplerComponent>(actor);
        holder.Target = target;
        holder.Grips.Add(hand, gripItem.Value);
        holder.NextAction = _time.CurTime + GrabDelay;
        var info = EnsureComp<RockhillGripItemComponent>(gripItem.Value);
        info.Holder = actor;
        info.Target = target;
        info.Zone = anatomy.Aim;
        Dirty(gripItem.Value, info);

        var grabbed = EnsureComp<RockhillGrappledComponent>(target);
        grabbed.Holder = actor;
        RefreshRestrainedHands(target, holder);
        RefreshGripMovementAlert(target);
        _blocker.UpdateCanMove(target);
        RefreshHolderMovement(actor, holder);
        _sprint.TrySpendStamina(actor, 8f); // Per committed hand. Stock pull expenditure skips this mode.
        _audio.PlayPvs(GrabSound, actor);
        return true;
    }

    private void OnRequest(RockhillGripActionRequestEvent message, EntitySessionEventArgs args)
    {
        if (args.SenderSession.AttachedEntity is not {} actor || !TryGetEntity(message.Grip, out var grip) || grip == null)
            return;
        if (message.Action == RockhillGripAction.Release)
            Release(actor, grip.Value);
    }

    private void OnWorldUse(EntityUid actor, RockhillGrapplerComponent holder, RockhillGripWorldUseEvent args)
    {
        if (!HeldGrip(actor, args.Grip, out var grip, out _))
            return;

        switch (args.Action)
        {
            case RockhillGripAction.Upgrade when args.Target == grip.Target:
                TryUpgrade(actor, args.Grip);
                break;
            case RockhillGripAction.Move when args.Target == null:
                TryMove(actor, args.Grip, args.Coordinates);
                break;
            case RockhillGripAction.Shove when args.Target == grip.Target:
                TryTorsoShove(actor, args.Grip);
                break;
            case RockhillGripAction.Smash:
                TryLimbSmash(actor, args.Grip, args.Target, args.Coordinates);
                break;
        }
    }

    private bool HeldGrip(EntityUid actor, EntityUid item, out RockhillGripItemComponent info, out RockhillGrapplerComponent holder)
    {
        info = default!;
        holder = default!;
        if (!TryComp<RockhillGripItemComponent>(item, out var grip) || grip.Holder != actor ||
            !TryComp<RockhillGrapplerComponent>(actor, out var state) || state.Target != grip.Target ||
            !_pulling.IsRockhillGrapple(actor, grip.Target) || !_hands.IsHolding(actor, item, out var hand) ||
            state.Grips.GetValueOrDefault(hand) != item || !_hands.IsRockhillHandUsable(actor, hand))
            return false;
        info = grip;
        holder = state;
        return true;
    }

    public bool TryUpgrade(EntityUid actor, EntityUid item, int? noise = null, float? roll = null)
    {
        if (!HeldGrip(actor, item, out var grip, out var holder) || grip.Aggressive ||
            _hands.GetActiveItem(actor) != item || holder.NextAction > _time.CurTime ||
            !_mobs.IsAlive(actor) || _mobs.IsDead(grip.Target) || !CanReach(actor, grip.Target) ||
            !_blocker.CanInteract(actor, grip.Target) || !CanSpend(actor))
            return false;

        var victim = grip.Target;
        var speed = CompOrNull<RockhillCharacterStatsComponent>(actor)?.EffectiveSpeed ?? 10;
        holder.NextAction = _time.CurTime + TimeSpan.FromSeconds(Math.Max(24 - speed, 1) / 10.0);
        _sprint.TrySpendStamina(actor, 2 + _random.Next(7, 16));
        var holderCombat = _combat.IsInCombatMode(actor);
        var victimCombat = _combat.IsInCombatMode(victim);
        var chance = UpgradeChance(Strength(actor), Strength(victim), holderCombat, victimCombat,
            _cuffs.IsCuffed(victim, requireFullyCuffed: false), !_standing.IsDown(actor) && _standing.IsDown(victim),
            noise ?? _random.Next(-5, 6));
        if (_mobs.IsAlive(victim) && victimCombat && !(roll is {} sample ? sample < chance : _random.Prob(chance)))
        {
            _audio.PlayPvs(StruggleSound, victim);
            StartRecovery(actor, TimeSpan.FromSeconds(2));
            holder.NextAction = _time.CurTime + TimeSpan.FromSeconds(2);
            if (TryComp<RockhillGrappledComponent>(victim, out var grabbed))
                grabbed.NextResist = _time.CurTime + TimeSpan.FromSeconds(1);
            RefreshHolderMovement(actor, holder);
            return false;
        }

        grip.Aggressive = true;
        Dirty(item, grip);
        _audio.PlayPvs(UpgradeSound, victim);
        if (_pulling.GetPulling(victim) is {} outgoing && TryComp<PullableComponent>(outgoing, out var outgoingPull))
            _pulling.TryStopPull(outgoing, outgoingPull, victim);
        RefreshHolderMovement(actor, holder);
        return true;
    }

    internal bool TryTorsoShove(EntityUid actor, EntityUid item, int? noise = null, float? roll = null)
    {
        if (!HeldGrip(actor, item, out var grip, out var holder) || !grip.Aggressive ||
            grip.Zone is not (RockhillHitZone.Chest or RockhillHitZone.Stomach) ||
            _hands.GetActiveItem(actor) != item || holder.NextAction > _time.CurTime ||
            !_mobs.IsAlive(actor) || _mobs.IsDead(grip.Target) || _standing.IsDown(actor) || !CanSpend(actor) ||
            !_blocker.CanInteract(actor, grip.Target) || !CanReach(actor, grip.Target) ||
            CompOrNull<BuckleComponent>(actor)?.Buckled == true)
            return false;

        var target = grip.Target;
        var victimDown = _standing.IsDown(target);
        if (victimDown && !SameTile(actor, target))
            return false; // Pin is a close same-tile action, not a ranged shove on the floor.

        var holderSpeed = CompOrNull<RockhillCharacterStatsComponent>(actor)?.EffectiveSpeed ?? 10;
        holder.NextAction = _time.CurTime + TimeSpan.FromSeconds(Math.Max(24 - holderSpeed, 1) / 10.0);
        var modifier = 1f + CombatAdjustment(_combat.IsInCombatMode(actor), _combat.IsInCombatMode(target)) +
                       (_cuffs.IsCuffed(target, requireFullyCuffed: false) ? 0.25f : 0f) + (victimDown ? 0.05f : 0f);
        var strengthDifference = Strength(actor) - Strength(target);
        if (victimDown)
        {
            // Pinned Redmoon grabbing.dm:218–222. Pin and standing shove are distinct branches.
            _sprint.TrySpendStamina(actor, 2 + _random.Next(10, 16));
            var stun = TimeSpan.FromSeconds(Math.Max((65 + 5f * strengthDifference) * modifier, 20) / 10f);
            if (!_stun.TryUpdateStunDuration(target, stun))
                return false;
            StartRecovery(actor, TimeSpan.FromSeconds(2));
            _audio.PlayPvs(UpgradeSound, target); // Rockhill pin confirmation, reusing the native grip cue.
            return true;
        }

        _sprint.TrySpendStamina(actor, 2 + _random.Next(5, 16));
        var chance = Math.Clamp((40f + strengthDifference * 5f + (noise ?? _random.Next(-5, 6))) * modifier, 5f, 95f) / 100f;
        if (!(roll is {} sample ? sample < chance : _random.Prob(chance)))
            return false;

        // StandingState already plays BodyFall; avoid a second fallback playback.
        return _stun.TryKnockdown(target, TimeSpan.FromSeconds(1), autoStand: false, drop: false);
    }

    /// <summary>Separate stock throw input for an owned grab item, never used by disarm or by ordinary items.</summary>
    public bool TryThrowGrip(EntityUid actor, EntityUid item, EntityCoordinates destination)
    {
        if (!HeldGrip(actor, item, out var grip, out var holder) || _hands.GetActiveItem(actor) != item ||
            holder.NextAction > _time.CurTime || !_blocker.CanThrow(actor, item) ||
            !_blocker.CanInteract(actor, grip.Target) || !CanReach(actor, grip.Target) ||
            CompOrNull<BuckleComponent>(grip.Target)?.Buckled == true)
            return false;

        var victim = grip.Target;
        var map = _transform.ToMapCoordinates(destination);
        var origin = _transform.GetMapCoordinates(victim);
        if (map.MapId == MapId.Nullspace || map.MapId != origin.MapId ||
            !float.IsFinite(map.Position.X) || !float.IsFinite(map.Position.Y))
            return false;

        var throwsTarget = grip.Aggressive && !HasComp<PacifiedComponent>(actor);
        if (throwsTarget && (_gravity.IsWeightless(actor) || _gravity.IsWeightless(victim)))
            return false; // Keep authored character throws on grounded game tiles.

        var direction = map.Position - origin.Position;
        if (throwsTarget && direction.LengthSquared() < 0.0001f)
            return false;
        var constitution = CompOrNull<RockhillCharacterStatsComponent>(victim)?.EffectiveConstitution ?? 10;
        var distance = GameThrowDistance(Strength(actor), constitution);
        if (!TryComp<PullableComponent>(victim, out var pullable) || !_pulling.TryStopPull(victim, pullable, actor))
            return false;

        if (!throwsTarget)
            return true; // Native passive or pacified throw input releases without moving the victim.

        var range = Math.Min(direction.Length(), distance);
        direction = Vector2.Normalize(direction) * range;
        if (!TryComp<PhysicsComponent>(victim, out var body))
            return false;

        // The stock item approximation can slide a humanoid far past the intended endpoint.
        // Launch with normal collision physics, then end only this grip flight at its range/deadline.
        _throwPhysics.SetLinearVelocity(victim, Vector2.Zero, body: body);
        if (!_throwing.TryThrow(victim, direction, baseThrowSpeed: GripThrowSpeed, user: actor,
                pushbackRatio: 0f, recoil: false, animated: false, playSound: false, doSpin: false))
            return false;

        var flight = EnsureComp<RockhillGripFlightComponent>(victim);
        flight.Holder = actor;
        flight.Origin = origin;
        flight.Range = range;
        flight.Direction = Vector2.Normalize(direction);
        flight.Until = _time.CurTime + TimeSpan.FromSeconds(range / GripThrowSpeed);
        return true;
    }

    private void OnFlightStopped(EntityUid target, RockhillGripFlightComponent flight, ref StopThrowEvent args)
    {
        if (args.User == flight.Holder)
            EndGripFlight(target, flight);
    }

    private void OnFlightImpact(EntityUid target, RockhillGripFlightComponent flight, ref StartCollideEvent args)
    {
        if (!args.OtherFixture.Hard || args.OtherEntity == flight.Holder)
            return;

        var holder = flight.Holder;
        var wallImpact = args.OurFixture.Hard && _time.CurTime <= flight.Until &&
            IsGripThrowWall(args.OtherEntity) && TryComp<ThrownItemComponent>(target, out var thrown) && thrown.Thrower == holder;
        EndGripFlight(target, flight); // Consume the authored flight before any damage callbacks.
        if (wallImpact)
            ApplyGripThrowWallImpact(target, holder);
    }

    private void OnFlightInput(EntityUid target, RockhillGripFlightComponent flight, ref MoveInputEvent args)
    {
        if (args.HasDirectionalMovement && _blocker.CanMove(target))
            EndGripFlight(target, flight); // Give ordinary player input back control immediately.
    }

    private void EndGripFlight(EntityUid target, RockhillGripFlightComponent flight)
    {
        // Remove only the remaining forward impulse from this authored flight. Do not change
        // position, reverse or sideways velocity, and never apply a movement/action block.
        if (TryComp<PhysicsComponent>(target, out var body))
        {
            var localDirection = (-_transform.GetWorldRotation(Transform(target).ParentUid))
                .RotateVec(flight.Direction);
            var along = Math.Clamp(Vector2.Dot(body.LinearVelocity, localDirection), 0f, GripThrowSpeed);
            _throwPhysics.SetLinearVelocity(target, body.LinearVelocity - localDirection * along, body: body);
        }
        RemComp<RockhillGripFlightComponent>(target);
    }

    internal static float GameThrowDistance(int strength, int constitution) =>
        Math.Max(MathF.Round(2f * Math.Clamp(strength, 1, 20) / Math.Clamp(constitution, 1, 20),
            MidpointRounding.AwayFromZero), 1);

    private bool SameTile(EntityUid actor, EntityUid target)
    {
        var a = Transform(actor);
        var b = Transform(target);
        return a.MapUid == b.MapUid && a.GridUid == b.GridUid &&
            _transform.GetGridOrMapTilePosition(actor, a) == _transform.GetGridOrMapTilePosition(target, b);
    }

    private void StartRecovery(EntityUid actor, TimeSpan duration)
    {
        var recovery = EnsureComp<RockhillGripRecoveryComponent>(actor);
        recovery.Until = _time.CurTime + duration;
        RefreshGripMovementAlert(actor);
        _blocker.UpdateCanMove(actor);
    }

    private void OnRecoveryMove(EntityUid actor, RockhillGripRecoveryComponent recovery, UpdateCanMoveEvent args)
    {
        if (recovery.Until > _time.CurTime)
            args.Cancel();
    }

    public bool TryResist(EntityUid target, int? noise = null, float? roll = null)
    {
        if (!TryComp<RockhillGrappledComponent>(target, out var grabbed) || grabbed.NextResist > _time.CurTime ||
            !HasComp<RockhillGrapplerComponent>(grabbed.Holder) || !_pulling.IsRockhillGrapple(grabbed.Holder, target) ||
            !_mobs.IsAlive(target) || !_blocker.CanConsciouslyPerformAction(target) ||
            _cuffs.IsCuffed(target) || !CanSpend(target))
            return false;

        var actor = grabbed.Holder;
        grabbed.NextResist = _time.CurTime + ResistDelay;
        _sprint.TrySpendStamina(target, _random.Next(5, 16));
        var chance = ResistChance(Strength(target), Strength(actor), _combat.IsInCombatMode(target),
            _combat.IsInCombatMode(actor), _cuffs.IsCuffed(target, requireFullyCuffed: false),
            !_standing.IsDown(target) && _standing.IsDown(actor), noise ?? _random.Next(-5, 11));
        if (!(roll is {} sample ? sample < chance : _random.Prob(chance)) ||
            !TryComp<PullableComponent>(target, out var pullable) || !_pulling.TryStopPull(target, pullable, actor))
            return false;

        EnsureComp<RockhillGripEscapeComponent>(target).Until = _time.CurTime + EscapeGrace;
        return true;
    }

    private int Strength(EntityUid uid) => CompOrNull<RockhillCharacterStatsComponent>(uid)?.EffectiveStrength ?? 10;

    private static float CombatAdjustment(bool striker, bool defender) => striker == defender ? 0f : striker ? 0.3f : -0.3f;

    internal static float UpgradeChance(int holder, int target, bool holderCombat, bool targetCombat, bool targetRestrained,
        bool holderStandingVsDown, int noise) =>
        Math.Clamp((40f + 5f * (holder - target) + noise) *
            (1f + CombatAdjustment(holderCombat, targetCombat) + (targetRestrained ? 0.25f : 0f) +
             (holderStandingVsDown ? 0.05f : 0f)), 5f, 95f) / 100f;

    internal static float ResistChance(int victim, int holder, bool victimCombat, bool holderCombat, bool victimRestrained,
        bool victimStandingVsDown, int noise) =>
        Math.Clamp((40f + 5f * (victim - holder) + noise) *
            (1f + CombatAdjustment(victimCombat, holderCombat) - (victimRestrained ? 0.25f : 0f) +
             (victimStandingVsDown ? 0.2f : 0f)), 5f, 95f) / 100f;

    public bool Release(EntityUid actor, EntityUid item)
    {
        if (!HeldGrip(actor, item, out _, out var holder))
            return false;
        var hand = holder.Grips.First(kv => kv.Value == item).Key;
        RemoveGrip(actor, hand, item, holder);
        return true;
    }

    private void RemoveGrip(EntityUid actor, string hand, EntityUid item, RockhillGrapplerComponent holder)
    {
        holder.Grips.Remove(hand);
        RefreshRestrainedHands(holder.Target, holder);
        if (!TerminatingOrDeleted(item))
            QueueDel(item);
        if (holder.Grips.Count == 0)
            End(actor, holder);
        else
            RefreshHolderMovement(actor, holder);
    }

    private void RefreshRestrainedHands(EntityUid target, RockhillGrapplerComponent holder)
    {
        if (TerminatingOrDeleted(target))
            return;

        var left = false;
        var right = false;
        foreach (var item in holder.Grips.Values)
        {
            if (!TryComp<RockhillGripItemComponent>(item, out var grip))
                continue;
            var arm = RockhillVitalityComponent.HandToArm(grip.Zone);
            left |= arm == RockhillHitZone.LeftArm;
            right |= arm == RockhillHitZone.RightArm;
        }

        if (!left && !right)
        {
            RemComp<RockhillRestrainedHandsComponent>(target);
            return;
        }

        var hands = EnsureComp<RockhillRestrainedHandsComponent>(target);
        if (hands.Left == left && hands.Right == right)
            return;
        hands.Left = left;
        hands.Right = right;
        Dirty(target, hands);
    }

    private void End(EntityUid actor, RockhillGrapplerComponent holder)
    {
        if (_pulling.IsRockhillGrapple(actor, holder.Target) && TryComp<PullableComponent>(holder.Target, out var pullable) &&
            _pulling.TryStopPull(holder.Target, pullable, actor))
            return;
        Clean(actor, holder.Target, holder);
    }

    private void Clean(EntityUid actor, EntityUid target, RockhillGrapplerComponent holder)
    {
        foreach (var item in holder.Grips.Values)
            if (!TerminatingOrDeleted(item))
                QueueDel(item);
        holder.Grips.Clear();
        RemComp<RockhillGrapplerComponent>(actor);
        if (TryComp<RockhillGrappledComponent>(target, out var grabbed) && grabbed.Holder == actor)
        {
            RemComp<RockhillGrappledComponent>(target);
            RemComp<RockhillRestrainedHandsComponent>(target);
        }
        RefreshGripMovementAlert(actor);
        RefreshGripMovementAlert(target);
        _blocker.UpdateCanMove(actor);
        _blocker.UpdateCanMove(target);
    }

    private void OnPullStopped(EntityUid actor, RockhillGrapplerComponent holder, PullStoppedMessage args)
    {
        if (args.RockhillGrapple && args.PullerUid == actor)
            Clean(actor, args.PulledUid, holder);
    }

    private void OnHolderDetached(EntityUid actor, RockhillGrapplerComponent holder, PlayerDetachedEvent args) => End(actor, holder);
    private void OnVictimDetached(EntityUid target, RockhillGrappledComponent grabbed, PlayerDetachedEvent args)
    {
        if (TryComp<RockhillGrapplerComponent>(grabbed.Holder, out var holder))
            End(grabbed.Holder, holder);
    }

    private void OnResist(EntityUid target, RockhillGrappledComponent comp, RockhillGripResistRequestedEvent args) =>
        args.Released = TryResist(target);

    private void OnVictimMove(EntityUid target, RockhillGrappledComponent grabbed, UpdateCanMoveEvent args)
    {
        if (_pulling.IsRockhillGrapple(grabbed.Holder, target))
            args.Cancel();
    }

    private void OnHolderMove(EntityUid actor, RockhillGrapplerComponent holder, UpdateCanMoveEvent args)
    {
        if (holder.MovementBlocked)
            args.Cancel();
    }

    private bool CanDrag(EntityUid actor, RockhillGrapplerComponent holder) =>
        !_mobs.IsAlive(holder.Target) || !_combat.IsInCombatMode(holder.Target) || _standing.IsDown(holder.Target) ||
        holder.Grips.Values.Any(item => CompOrNull<RockhillGripItemComponent>(item)?.Aggressive == true);

    private void RefreshHolderMovement(EntityUid actor, RockhillGrapplerComponent holder)
    {
        var blocked = !CanDrag(actor, holder);
        if (blocked == holder.MovementBlocked)
            return;
        holder.MovementBlocked = blocked;
        RefreshGripMovementAlert(actor);
        _blocker.UpdateCanMove(actor);
    }

    private void RefreshGripMovementAlert(EntityUid actor)
    {
        if (TerminatingOrDeleted(actor) || !TryComp<RockhillCharacterStatsComponent>(actor, out var stats))
            return;

        var locked = CompOrNull<RockhillGrapplerComponent>(actor)?.MovementBlocked == true ||
            (TryComp<RockhillGrappledComponent>(actor, out var held) && _pulling.IsRockhillGrapple(held.Holder, actor)) ||
            (TryComp<RockhillGripRecoveryComponent>(actor, out var recovery) && recovery.Until > _time.CurTime);
        if (stats.GripMovementLocked == locked)
            return;

        stats.GripMovementLocked = locked;
        Dirty(actor, stats);
    }

    public bool TryMove(EntityUid actor, EntityUid item, EntityCoordinates destination)
    {
        if (!HeldGrip(actor, item, out var grip, out var holder) || !grip.Aggressive || _hands.GetActiveItem(actor) != item ||
            holder.NextAction > _time.CurTime || !_blocker.CanInteract(actor, grip.Target) ||
            !CanDrag(actor, holder) || !CanReach(actor, grip.Target) ||
            !TryComp<RockhillGrappledComponent>(grip.Target, out var grabbed))
            return false;

        var map = _transform.ToMapCoordinates(destination);
        if (map.MapId == MapId.Nullspace || !float.IsFinite(map.Position.X) || !float.IsFinite(map.Position.Y) ||
            !_interaction.InRangeUnobstructed(actor, map, range: Reach) ||
            !_interaction.InRangeUnobstructed(grip.Target, map, range: Reach))
            return false;

        if (!_pullController.TryMoveRockhillGrapple(actor, grip.Target, destination))
            return false;

        holder.NextAction = _time.CurTime + MoveDelay;
        grabbed.MoveUntil = _time.CurTime + TimeSpan.FromSeconds(0.75);
        return true;
    }

    public override void Update(float frameTime)
    {
        var query = EntityQueryEnumerator<RockhillGrapplerComponent>();
        while (query.MoveNext(out var actor, out var holder))
        {
            var target = holder.Target;
            if (!_mobs.IsAlive(actor) || !_blocker.CanConsciouslyPerformAction(actor) ||
                TerminatingOrDeleted(target) || _mobs.IsDead(target) ||
                !CanReach(actor, target) || !_pulling.IsRockhillGrapple(actor, target))
            {
                End(actor, holder);
                continue;
            }

            foreach (var (hand, item) in holder.Grips.ToArray())
                if (TerminatingOrDeleted(item) || _hands.GetHeldItem(actor, hand) != item || !_hands.IsRockhillHandUsable(actor, hand))
                    RemoveGrip(actor, hand, item, holder);

            if (holder.Grips.Count == 0)
                continue;
            RefreshHolderMovement(actor, holder);
            if (TryComp<RockhillGrappledComponent>(target, out var grabbed) && grabbed.MoveUntil != TimeSpan.Zero &&
                (grabbed.MoveUntil <= _time.CurTime || !CanDrag(actor, holder)))
            {
                grabbed.MoveUntil = TimeSpan.Zero;
                _pullController.StopRockhillGrappleMove(target);
            }
        }

        var flights = EntityQueryEnumerator<RockhillGripFlightComponent>();
        while (flights.MoveNext(out var flying, out var flight))
        {
            var current = _transform.GetMapCoordinates(flying);
            if (current.MapId != flight.Origin.MapId || _pulling.IsPulled(flying) ||
                TryComp<ThrownItemComponent>(flying, out var thrown) && thrown.Thrower != flight.Holder)
            {
                RemComp<RockhillGripFlightComponent>(flying);
                continue;
            }

            if (_time.CurTime < flight.Until &&
                Vector2.DistanceSquared(current.Position, flight.Origin.Position) < flight.Range * flight.Range)
                continue;

            EndGripFlight(flying, flight);
        }

        var recovery = EntityQueryEnumerator<RockhillGripRecoveryComponent>();
        while (recovery.MoveNext(out var recovering, out var recoveryComp))
        {
            if (recoveryComp.Until > _time.CurTime)
                continue;
            RemComp<RockhillGripRecoveryComponent>(recovering);
            RefreshGripMovementAlert(recovering);
            _blocker.UpdateCanMove(recovering);
        }

        var immunity = EntityQueryEnumerator<RockhillGripEscapeComponent>();
        while (immunity.MoveNext(out var target, out var expired))
            if (expired.Until <= _time.CurTime)
                RemComp<RockhillGripEscapeComponent>(target);
    }
}
