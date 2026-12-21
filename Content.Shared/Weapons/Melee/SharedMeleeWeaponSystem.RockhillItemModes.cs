using System.Numerics;
using Content.Shared.Damage;
using Content.Shared.DoAfter;
using Content.Shared.FixedPoint;
using Content.Shared.Hands;
using Content.Shared.Ghost.Components;
using Content.Shared.Mobs.Components;
using Content.Shared.Rockhill;
using Content.Shared.Weapons.Melee.Events;
using Content.Shared.Wieldable;
using Robust.Shared.Player;
using Robust.Shared.Map;

namespace Content.Shared.Weapons.Melee;

public abstract partial class SharedMeleeWeaponSystem
{
    [Dependency] private RockhillItemModeSystem _rockhillItemModes = default!;
    [Dependency] private SharedDoAfterSystem _rockhillItemDoAfter = default!;
    [Dependency] private EntityLookupSystem _rockhillSmashLookup = default!;

    private void InitializeRockhillItemModes()
    {
        SubscribeLocalEvent<RockhillItemModesComponent, RockhillItemModeWindupEvent>(OnRockhillSmashFinished);
        SubscribeLocalEvent<RockhillItemModesComponent, DoAfterAttemptEvent<RockhillItemModeWindupEvent>>(OnRockhillSmashCheck);
        SubscribeLocalEvent<RockhillItemModesComponent, ItemUnwieldedEvent>(OnRockhillItemUnwielded);
        SubscribeLocalEvent<RockhillItemModesComponent, HandDeselectedEvent>(OnRockhillModeHandDeselected);
    }

    private RockhillItemMode? ResolveRockhillLightMode(EntityUid user, EntityUid weapon) =>
        _rockhillItemModes.TryGetActiveModes(user, out var modes) && modes.Item == weapon ? modes.Current : null;

    protected bool UsesRockhillSectorSmash(EntityUid user, EntityUid weapon) =>
        TryComp<RockhillItemModesComponent>(weapon, out var profile) && profile.SectorSmash &&
        _rockhillItemModes.TryGetActiveModes(user, out var modes) &&
        modes.Item == weapon && modes.Wielded && modes.Current == RockhillItemMode.Smash;

    private bool BeginRockhillSectorSmash(EntityUid user, EntityUid weapon, MeleeWeaponComponent melee, NetCoordinates click)
    {
        if (!TryComp<RockhillItemModesComponent>(weapon, out var profile) ||
            !TryComp<RockhillItemModeMemoryComponent>(user, out var memory) ||
            !TryComp<RockhillVitalityComponent>(user, out var vitality) ||
            !Blocker.CanMove(user) || !TryGetEntity(click.NetEntity, out var anchor) ||
            !TryComp<TransformComponent>(anchor, out _))
            return false;

        var origin = TransformSystem.GetMapCoordinates(user);
        var point = TransformSystem.ToMapCoordinates(GetCoordinates(click));
        if (origin.MapId == MapId.Nullspace || origin.MapId != point.MapId)
            return false;

        var delta = point.Position - origin.Position;
        var distanceSquared = delta.LengthSquared();
        if (!float.IsFinite(distanceSquared) || distanceSquared < 0.0025f)
            return false;

        if (_netMan.IsClient)
        {
            // No predicted damage or cues. Remember the button press until it is released.
            melee.Attacking = true;
            return true;
        }

        var windup = new RockhillItemModeWindupEvent
        {
            ModeRevision = memory.Revision,
            Aim = vitality.Aim,
            SectorDirection = delta / MathF.Sqrt(distanceSquared),
            SectorMap = origin.MapId,
        };
        if (!StartRockhillSmashWindup(user, weapon, melee, profile, windup, null))
            return false;

        melee.Attacking = true;
        DirtyField(weapon, melee, nameof(MeleeWeaponComponent.Attacking));
        return true;
    }

    private bool BeginRockhillItemWindup(EntityUid user, EntityUid weapon, MeleeWeaponComponent melee, EntityUid? target,
        ICommonSession? session)
    {
        if (target is not { } victim || !InRange(user, victim, melee.Range, session) ||
            !TryComp<RockhillItemModeMemoryComponent>(user, out var memory) ||
            !TryComp<RockhillVitalityComponent>(user, out var vitality) ||
            !TryComp<RockhillItemModesComponent>(weapon, out var profile))
            return false;

        // Wait for the authoritative timed strike rather than predicting an ordinary hit.
        if (_netMan.IsClient)
            return true;

        return StartRockhillSmashWindup(user, weapon, melee, profile, new RockhillItemModeWindupEvent
        {
            ModeRevision = memory.Revision,
            Aim = vitality.Aim,
        }, victim);
    }

    private bool StartRockhillSmashWindup(EntityUid user, EntityUid weapon, MeleeWeaponComponent melee,
        RockhillItemModesComponent profile, RockhillItemModeWindupEvent windup, EntityUid? victim)
    {
        if (profile.PendingWindup != null)
            return false;

        var args = new DoAfterArgs(EntityManager, user, TimeSpan.FromSeconds(0.6), windup,
            weapon, target: victim, used: weapon)
        {
            NeedHand = true,
            BreakOnMove = windup.SectorDirection == null, // The sector follows the wielder; a targeted strike stays anchored.
            BreakOnDamage = true,
            DistanceThreshold = melee.Range,
            AttemptFrequency = AttemptFrequency.EveryTick,
            DuplicateCondition = DuplicateConditions.SameEvent,
            CancelDuplicate = false,
        };
        if (!_rockhillItemDoAfter.TryStartDoAfter(args, out var id))
            return false;
        profile.PendingWindup = id;
        return true;
    }

    private bool CanFinishRockhillSmash(EntityUid weapon, RockhillItemModeWindupEvent evt, DoAfterArgs args)
    {
        var user = args.User;
        if (!TryGetWeapon(user, out var held, out var melee) || held != weapon ||
            ResolveRockhillLightMode(user, weapon) != RockhillItemMode.Smash ||
            !TryComp<RockhillItemModeMemoryComponent>(user, out var memory) || memory.Revision != evt.ModeRevision ||
            !TryComp<RockhillVitalityComponent>(user, out var vitality) || vitality.Aim != evt.Aim ||
            !CombatMode.IsInCombatMode(user) || !Blocker.CanAttack(user, args.Target, (weapon, melee)))
            return false;

        if (evt.SectorDirection != null)
            return UsesRockhillSectorSmash(user, weapon) && Blocker.CanMove(user) &&
                Transform(user).MapID == evt.SectorMap;

        return args.Target is { } target && !Deleted(target) &&
            InRange(user, target, melee.Range, null) && CanRockhillReachAimedZone(user, weapon, target);
    }

    private void OnRockhillSmashCheck(EntityUid weapon, RockhillItemModesComponent profile,
        DoAfterAttemptEvent<RockhillItemModeWindupEvent> args)
    {
        if (_netMan.IsServer && !CanFinishRockhillSmash(weapon, args.Event, args.DoAfter.Args))
            args.Cancel();
    }

    private void OnRockhillSmashFinished(EntityUid weapon, RockhillItemModesComponent profile, RockhillItemModeWindupEvent evt)
    {
        if (!_netMan.IsServer)
            return;
        profile.PendingWindup = null;
        if (evt.Cancelled || !CanFinishRockhillSmash(weapon, evt, evt.Args) ||
            !TryComp<MeleeWeaponComponent>(weapon, out var melee))
            return;

        if (evt.SectorDirection is { } direction)
        {
            var origin = TransformSystem.GetMapCoordinates(evt.User);
            var targetUid = PickRockhillSectorSmashTarget(evt.User, weapon, melee, origin, direction);
            var aim = new MapCoordinates(origin.Position + direction * melee.Range, origin.MapId);
            var coordinates = TransformSystem.ToCoordinates(Maps.GetMap(origin.MapId), aim);
            AttemptAttack(evt.User, weapon, melee,
                new LightAttackEvent(GetNetEntity(targetUid), GetNetEntity(weapon), GetNetCoordinates(coordinates)),
                null, finishedItemWindup: true, finishedSectorSmash: true);
            return;
        }

        if (evt.Target is not { } target || !TryComp<TransformComponent>(target, out var xform))
            return;
        AttemptAttack(evt.User, weapon, melee,
            new LightAttackEvent(GetNetEntity(target), GetNetEntity(weapon), GetNetCoordinates(xform.Coordinates)),
            null, finishedItemWindup: true);
    }

    private EntityUid? PickRockhillSectorSmashTarget(EntityUid user, EntityUid weapon, MeleeWeaponComponent melee,
        MapCoordinates origin, Vector2 direction)
    {
        var minAlignment = MathF.Cos((float) melee.Angle.Theta / 2f);
        var rangeSquared = melee.Range * melee.Range;
        EntityUid? best = null;
        var bestAlignment = float.NegativeInfinity;
        var bestDistance = float.PositiveInfinity;
        foreach (var candidate in _rockhillSmashLookup.GetEntitiesInRange<MobStateComponent>(
                     origin, melee.Range, LookupFlags.Uncontained))
        {
            var target = candidate.Owner;
            if (target == user || TerminatingOrDeleted(target) || MobState.IsDead(target, candidate.Comp) ||
                HasComp<GhostComponent>(target) || !_damageQuery.HasComponent(target))
                continue;

            var delta = TransformSystem.GetWorldPosition(target) - origin.Position;
            var distance = delta.LengthSquared();
            if (distance <= 0.0001f || distance > rangeSquared)
                continue;

            var alignment = Vector2.Dot(direction, delta / MathF.Sqrt(distance));
            if (alignment < minAlignment || alignment < bestAlignment ||
                (alignment == bestAlignment && (distance > bestDistance ||
                   (distance == bestDistance && best is { } other && target.CompareTo(other) >= 0))) ||
                !InRange(user, target, melee.Range, null) || !CanRockhillReachAimedZone(user, weapon, target) ||
                !Blocker.CanAttack(user, target, (weapon, melee)))
                continue;

            best = target;
            bestAlignment = alignment;
            bestDistance = distance;
        }
        return best;
    }

    private void OnRockhillItemUnwielded(EntityUid uid, RockhillItemModesComponent profile, ref ItemUnwieldedEvent args)
    {
        if (_netMan.IsServer)
            _rockhillItemDoAfter.Cancel(profile.PendingWindup);
    }

    private void OnRockhillModeHandDeselected(EntityUid uid, RockhillItemModesComponent profile, HandDeselectedEvent args)
    {
        if (_netMan.IsServer)
            _rockhillItemDoAfter.Cancel(profile.PendingWindup);
    }

    internal static DamageSpecifier RockhillSmashDamage(DamageSpecifier original)
    {
        var result = new DamageSpecifier(original);
        foreach (var (kind, amount) in original.DamageDict)
            result.DamageDict[kind] = FixedPoint2.New(MathF.Round(amount.Float() * 1.1f, MidpointRounding.AwayFromZero));
        return result;
    }
}
