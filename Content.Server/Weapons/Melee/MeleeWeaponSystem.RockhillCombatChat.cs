using Content.Server.Rockhill;
using Content.Shared.Damage;
using Content.Shared.Rockhill;

namespace Content.Server.Weapons.Melee;

public sealed partial class MeleeWeaponSystem
{
    [Dependency] private RockhillCombatChatSystem _rockhillCombatChat = default!;

    protected override DamageSpecifier ApplyScopedRockhillMeleeDamage(EntityUid victim, EntityUid attacker,
        EntityUid weapon, RockhillVitalityComponent anatomy, RockhillHitZone zone, DamageSpecifier damage, bool ignoreResistances)
    {
        var before = _rockhillCombatChat.ReadWounds(victim, anatomy, zone);
        var result = base.ApplyScopedRockhillMeleeDamage(victim, attacker, weapon, anatomy, zone, damage, ignoreResistances);
        if (result.GetTotal() > 0)
            _rockhillCombatChat.ShowNewWound(victim, attacker, weapon, anatomy, before);
        return result;
    }
}
