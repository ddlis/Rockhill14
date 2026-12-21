using Content.Shared.Body;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Rockhill;
using Content.Shared.Wall;

namespace Content.Server.Rockhill;

public sealed partial class RockhillGrappleSystem
{
    [Dependency] private BodySystem _wallImpactBody = default!;
    [Dependency] private DamageableSystem _wallImpactDamage = default!;

    private bool IsGripThrowWall(EntityUid wall) =>
        HasComp<WallComponent>(wall) && TryComp<TransformComponent>(wall, out var transform) && transform.Anchored;

    private void ApplyGripThrowWallImpact(EntityUid victim, EntityUid holder)
    {
        if (!TryComp<RockhillVitalityComponent>(victim, out var anatomy) || _mobs.IsDead(victim))
            return;

        // Pinned Redmoon carbon.dm:123-145 and damage_procs.dm:168-174:
        // one present bodypart, 10 blunt with ordinary armor; no weapon wound-roll proc.
        Span<RockhillHitZone> candidates = stackalloc RockhillHitZone[6];
        var count = 0;
        var seen = 0u;
        foreach (var organ in _wallImpactBody.EnumerateOrgans<OrganComponent>(victim))
        {
            RockhillHitZone? zone = organ.Comp1.Category?.Id switch
            {
                "Head" => RockhillHitZone.Head,
                "Torso" => RockhillHitZone.Chest,
                "ArmLeft" => RockhillHitZone.LeftArm,
                "ArmRight" => RockhillHitZone.RightArm,
                "LegLeft" => RockhillHitZone.LeftLeg,
                "LegRight" => RockhillHitZone.RightLeg,
                _ => null,
            };
            if (zone is not { } part)
                continue;
            var bit = 1u << (int) part;
            if ((seen & bit) != 0)
                continue;
            seen |= bit;
            candidates[count++] = part;
        }

        if (count == 0)
            return;

        var previous = (anatomy.ScopedMeleeZone, anatomy.ScopedBoneAttack, anatomy.ScopedStrongStrike, anatomy.ScopedRockhillSweep);
        anatomy.ScopedMeleeZone = candidates[_random.Next(count)];
        anatomy.ScopedBoneAttack = null;
        anatomy.ScopedStrongStrike = false;
        anatomy.ScopedRockhillSweep = false;
        try
        {
            _wallImpactDamage.ChangeDamage(victim, new DamageSpecifier { DamageDict = { ["Blunt"] = 10 } },
                origin: holder, ignoreResistances: false);
        }
        finally
        {
            (anatomy.ScopedMeleeZone, anatomy.ScopedBoneAttack, anatomy.ScopedStrongStrike, anatomy.ScopedRockhillSweep) = previous;
        }
    }
}
