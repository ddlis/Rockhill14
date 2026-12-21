using Content.Server.Weapons.Melee;
using Content.Shared.Buckle.Components;
using Content.Shared.Rockhill;
using Content.Shared.Wall;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Server.Rockhill;

public sealed partial class RockhillGrappleSystem
{
    [Dependency] private SharedMapSystem _limbSmashMap = default!;
    [Dependency] private MeleeWeaponSystem _limbSmashMelee = default!;

    private static readonly SoundCollectionSpecifier LimbSmashSound = new("RockhillGripLimbSmash");
    private static readonly TimeSpan LimbSmashDelay = TimeSpan.FromSeconds(1.2);
    private const float LimbSmashStamina = 2f;
    private const float LimbSmashReach = 1.5f;

    // Pinned Redmoon human_helpers.dm get_punch_dmg. This applies only to grip Smash;
    // Rockhill's approved basic fists and their stamina policy are unchanged.
    internal static float LimbSmashDamage(int strength) =>
        MathF.Max(1f, 12f * (1f + (strength >= 10 ? 0.3f : 0.1f) * (strength - 10)));

    private bool TryLimbSmash(EntityUid actor, EntityUid item, EntityUid? surface, EntityCoordinates coordinates)
    {
        if (!HeldGrip(actor, item, out var grip, out var holder) || !grip.Aggressive ||
            !RockhillHandIntentSystem.IsLimbSmashZone(grip.Zone) || _hands.GetActiveItem(actor) != item ||
            holder.NextAction > _time.CurTime || !_mobs.IsAlive(actor) || _mobs.IsDead(grip.Target) ||
            _standing.IsDown(actor) || CompOrNull<BuckleComponent>(actor)?.Buckled == true ||
            !CanReach(actor, grip.Target) || !_blocker.CanInteract(actor, grip.Target) ||
            !_blocker.CanAttack(actor, grip.Target) || !CanSpend(actor) ||
            !TryComp<RockhillVitalityComponent>(grip.Target, out var anatomy))
            return false;

        var victim = grip.Target;
        var victimDown = _standing.IsDown(victim);
        if (surface is { } wall)
        {
            if (victimDown || !HasComp<WallComponent>(wall) ||
                !TryComp<TransformComponent>(wall, out var wallTransform) || !wallTransform.Anchored ||
                !_interaction.InRangeUnobstructed(actor, wall, range: LimbSmashReach) ||
                !_interaction.InRangeUnobstructed(victim, wall, range: LimbSmashReach))
                return false;
        }
        else
        {
            if (!victimDown || !coordinates.IsValid(EntityManager))
                return false;
            var clicked = _transform.ToMapCoordinates(coordinates);
            if (clicked.MapId == MapId.Nullspace || !_limbSmashMap.TryFindGridAt(clicked, out var gridUid, out var grid) ||
                !_limbSmashMap.TryGetTileRef(gridUid, grid, coordinates, out var tile) || tile.Tile.IsEmpty ||
                !_interaction.InRangeUnobstructed(actor, coordinates, range: LimbSmashReach) ||
                !_interaction.InRangeUnobstructed(victim, coordinates, range: LimbSmashReach))
                return false;
        }

        holder.NextAction = _time.CurTime + LimbSmashDelay;
        _sprint.TrySpendStamina(actor, LimbSmashStamina);
        if (_limbSmashMelee.CommitRockhillGripLimbSmash(victim, actor, item, anatomy, grip.Zone,
                LimbSmashDamage(Strength(actor))))
            _audio.PlayPvs(LimbSmashSound, victim);
        return true;
    }
}
