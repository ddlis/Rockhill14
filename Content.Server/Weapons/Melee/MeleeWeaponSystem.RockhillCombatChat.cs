using Content.Server.Rockhill;
using Content.Shared.Damage;
using Content.Shared.Rockhill;

namespace Content.Server.Weapons.Melee;

public sealed partial class MeleeWeaponSystem
{
    [Dependency] private RockhillCombatChatSystem _rockhillCombatChat = default!;
    [Dependency] private RockhillVitalitySystem _rockhillAbdomen = default!;
    [Dependency] private RockhillVolfBiteSystem _rockhillVolfBite = default!;
    [Dependency] private RockhillEyeLossSystem _rockhillEyes = default!;

    protected override DamageSpecifier ApplyScopedRockhillMeleeDamage(EntityUid victim, EntityUid attacker,
        EntityUid weapon, RockhillVitalityComponent anatomy, RockhillHitZone zone, DamageSpecifier damage, bool ignoreResistances)
    {
        var before = _rockhillCombatChat.ReadWounds(victim, anatomy, zone);
        var result = base.ApplyScopedRockhillMeleeDamage(victim, attacker, weapon, anatomy, zone, damage, ignoreResistances);
        if (result.GetTotal() > 0)
        {
            if (attacker == weapon && HasComp<RockhillVolfBiteComponent>(attacker))
                _rockhillVolfBite.ApplyCommittedArterialWound(victim, anatomy, zone, result);
            else if (attacker != victim && zone == RockhillHitZone.Stomach)
                _rockhillAbdomen.ApplyCommittedAbdominalInjury(victim, weapon, anatomy, result);
            else if (attacker != victim && RockhillVitalityComponent.IsEye(zone))
                _rockhillEyes.ApplyCommittedEyeInjury(victim, weapon, anatomy, zone, result);
            _rockhillCombatChat.ShowNewWound(victim, attacker, weapon, anatomy, before);
        }
        return result;
    }
}
