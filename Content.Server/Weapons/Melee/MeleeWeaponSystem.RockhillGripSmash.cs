using Content.Shared.Damage;
using Content.Shared.FixedPoint;
using Content.Shared.Rockhill;

namespace Content.Server.Weapons.Melee;

public sealed partial class MeleeWeaponSystem
{
    internal bool CommitRockhillGripLimbSmash(EntityUid victim, EntityUid attacker, EntityUid grip,
        RockhillVitalityComponent anatomy, RockhillHitZone heldZone, float blunt)
    {
        var previous = (anatomy.ScopedMeleeZone, anatomy.ScopedBoneAttack, anatomy.ScopedStrongStrike, anatomy.ScopedRockhillSweep);
        anatomy.ScopedMeleeZone = heldZone;
        anatomy.ScopedBoneAttack = RockhillBoneAttack.Blunt;
        anatomy.ScopedStrongStrike = false;
        anatomy.ScopedRockhillSweep = false;
        try
        {
            var damage = new DamageSpecifier { DamageDict = { ["Blunt"] = FixedPoint2.New(blunt) } };
            return ApplyScopedRockhillMeleeDamage(victim, attacker, grip, anatomy, heldZone, damage, ignoreResistances: false, out var armorImpact)
                .GetTotal() > FixedPoint2.Zero && !armorImpact;
        }
        finally
        {
            (anatomy.ScopedMeleeZone, anatomy.ScopedBoneAttack, anatomy.ScopedStrongStrike, anatomy.ScopedRockhillSweep) = previous;
        }
    }
}
