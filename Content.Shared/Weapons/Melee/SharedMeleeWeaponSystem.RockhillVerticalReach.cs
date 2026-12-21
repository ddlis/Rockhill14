using Content.Shared.Item;
using Content.Shared.NPC;
using Content.Shared.Rockhill;
using Content.Shared.Standing;
using Robust.Shared.Player;

namespace Content.Shared.Weapons.Melee;

public abstract partial class SharedMeleeWeaponSystem
{
    [Dependency] private StandingStateSystem _rockhillReachStance = default!;

    private bool CanRockhillReachAimedZone(EntityUid user, EntityUid weapon, EntityUid target)
    {
        if (_netMan.IsClient || target == user ||
            HasComp<ActiveNPCComponent>(user) && !HasComp<ActorComponent>(user) ||
            !TryComp<RockhillVitalityComponent>(user, out var source) ||
            !HasComp<RockhillVitalityComponent>(target))
            return true;

        RockhillWeaponLength? length = user != weapon && HasComp<ItemComponent>(weapon)
            ? CompOrNull<RockhillWeaponReachComponent>(weapon)?.Length ?? RockhillWeaponLength.Normal
            : null;
        return CanReachRockhillZone(source.Aim, _rockhillReachStance.IsDown(user), _rockhillReachStance.IsDown(target), length);
    }

    // Redmoon lying_attack_check checks an exact zone for short/normal or bare attacks against a
    // standing opponent. With long/great reach or a prone opponent it checks the broad body region
    // instead. This does not replace the attack's aim or bypass Robust's horizontal reach checks.
    public static bool CanReachRockhillZone(RockhillHitZone aim, bool attackerProne, bool victimProne,
        RockhillWeaponLength? length)
    {
        if (victimProne || (length is RockhillWeaponLength.Long or RockhillWeaponLength.Great))
        {
            var broad = RockhillVitalityComponent.HandToArm(RockhillVitalityComponent.FootToLeg(aim)) switch
            {
                RockhillHitZone.Jaw or RockhillHitZone.LeftEye or RockhillHitZone.RightEye or RockhillHitZone.Neck or RockhillHitZone.Skull => RockhillHitZone.Head,
                RockhillHitZone.Stomach => RockhillHitZone.Chest,
                var zone => zone,
            };
            return broad is RockhillHitZone.Head or RockhillHitZone.Chest or RockhillHitZone.LeftArm or RockhillHitZone.RightArm
                or RockhillHitZone.LeftLeg or RockhillHitZone.RightLeg;
        }

        var leg = aim is RockhillHitZone.LeftLeg or RockhillHitZone.RightLeg;
        var foot = aim is RockhillHitZone.LeftFoot or RockhillHitZone.RightFoot;
        if (!attackerProne)
            return !foot && (!leg || length.HasValue);

        return leg || foot || length.HasValue && aim is (RockhillHitZone.LeftArm or RockhillHitZone.RightArm
            or RockhillHitZone.LeftHand or RockhillHitZone.RightHand or RockhillHitZone.Stomach);
    }
}
