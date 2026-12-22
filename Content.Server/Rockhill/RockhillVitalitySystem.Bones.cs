using System.Collections.Generic;
using System.Linq;
using Content.Shared.Chat;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Hands.Components;
using Content.Shared.Inventory;
using Content.Shared.Rockhill;
using Content.Shared.Stunnable;
using Content.Shared.Traits.Assorted;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server.Rockhill;

public sealed partial class RockhillVitalitySystem
{
    private static readonly TimeSpan DislocationDisable = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan BoneLifeInterval = TimeSpan.FromSeconds(2);
    [Dependency] private InventorySystem _boneInventory = default!;

    [Dependency] private RockhillArmorSystem _nativeArmor = default!;

    private static bool IsCranial(RockhillHitZone zone) =>
        zone is RockhillHitZone.Head or RockhillHitZone.Neck or RockhillHitZone.Jaw;

    internal static float BoneCriticalChance(float zoneFraction, float postArmor, bool brittle, bool cranial,
        bool strong = false, bool preciseSkull = false) =>
        Math.Clamp(MathF.Round(Math.Clamp(zoneFraction, 0f, 1f) * 20f + postArmor / 3f,
            MidpointRounding.AwayFromZero) + (brittle ? cranial ? 20f : 10f : 0f) +
            (strong ? 10f : 0f) + (preciseSkull ? 5f : 0f), 0f, 100f) / 100f;

    private static bool IsBoneDisabled(RockhillVitalityComponent anatomy, RockhillHitZone zone, TimeSpan now) =>
        anatomy.BoneInjuries.TryGetValue(zone, out var wound) &&
        (wound.Fracture > 0f || wound.Dislocation > 0f && wound.DisabledUntil > now);

    internal bool HasBoneCriticalGuard(EntityUid uid, RockhillHitZone zone, RockhillBoneAttack attack)
    {
        if (_nativeArmor.PreventsCritical(uid, zone, attack))
            return true;

        var slots = _boneInventory.GetSlotEnumerator(uid, SlotFlags.WITHOUT_POCKET);
        while (slots.MoveNext(out var slot))
        {
            if (TryComp<RockhillBoneGuardComponent>(slot.ContainedEntity, out var guard) &&
                guard.Zones.Contains(zone) && guard.Classes.Contains(attack))
                return true;
        }
        return false;
    }

    private void TryInjureBone(EntityUid uid, RockhillVitalityComponent anatomy, RockhillHitZone zone,
        RockhillBoneAttack attack, DamageSpecifier damage, int constitution, TimeSpan now)
    {
        if (anatomy.ScopedMeleeZone == RockhillHitZone.Stomach || zone == RockhillHitZone.Stomach)
            return; // Redmoon excludes the precise abdomen from the torso rib roll.

        ProtoId<DamageTypePrototype> damageType;
        switch (attack)
        {
            case RockhillBoneAttack.Chop: damageType = "Slash"; break;
            case RockhillBoneAttack.Pick: damageType = "Piercing"; break;
            case RockhillBoneAttack.Blunt:
            case RockhillBoneAttack.Smash:
            case RockhillBoneAttack.Punch:
            case RockhillBoneAttack.Twist:
                damageType = "Blunt";
                break;
            default:
                return; // CUT (including Volf), STAB, and BITE are not bone-critical classes.
        }

        var actual = Amount(damage, damageType).Float();
        if (actual <= 0f || HasBoneCriticalGuard(uid, zone, attack))
            return;

        var cranial = IsCranial(zone);
        // Native SKULL aim favors the same cranial fracture, never a separate body part or KO.
        var preciseSkull = zone == RockhillHitZone.Head && anatomy.ScopedMeleeZone == RockhillHitZone.Skull &&
                           attack != RockhillBoneAttack.Twist;
        var local = cranial
            ? TotalPhysical(anatomy, RockhillHitZone.Head) + TotalPhysical(anatomy, RockhillHitZone.Neck) +
              TotalPhysical(anatomy, RockhillHitZone.Jaw)
            : zone == RockhillHitZone.Chest
                ? (LocalTotal(anatomy, zone, Brute) + LocalTotal(anatomy, zone, Burn)).Float()
                : TotalPhysical(anatomy, zone);
        var capacity = (cranial || zone == RockhillHitZone.Chest ? 200f : 100f) * MathF.Max(0.1f, constitution / 10f);
        var fraction = local / capacity;
        var minimum = attack == RockhillBoneAttack.Twist && cranial ? 1f :
            zone == RockhillHitZone.Jaw ? 0.6f : preciseSkull ? 0.8f : cranial ? 0.9f : 0f;
        if (fraction < minimum || attack == RockhillBoneAttack.Twist && zone == RockhillHitZone.Chest)
            return;

        if (attack == RockhillBoneAttack.Twist && cranial)
            zone = RockhillHitZone.Neck;
        var wound = anatomy.BoneInjuries.GetValueOrDefault(zone);
        var brittle = wound.Dislocation > 0f || IsArteriallyImpaired(anatomy, zone, now);
        var fracture = attack != RockhillBoneAttack.Twist || brittle;
        var dislocate = attack == RockhillBoneAttack.Twist && !brittle || attack != RockhillBoneAttack.Twist &&
            zone is RockhillHitZone.Neck or RockhillHitZone.LeftArm or RockhillHitZone.RightArm or RockhillHitZone.LeftLeg or RockhillHitZone.RightLeg;
        fracture &= wound.Fracture <= 0f;
        dislocate &= wound.Dislocation <= 0f;
        var criticalChance = BoneCriticalChance(fraction, actual, brittle, cranial, anatomy.ScopedStrongStrike, preciseSkull) *
            anatomy.ScopedLocalizedCriticalMultiplier;
        if ((!fracture && !dislocate) || !_painRandom.Prob(criticalChance))
            return;

        // BYOND shuffles candidates and applies only the first viable critical wound.
        if (fracture && (!dislocate || _painRandom.Prob(0.5f)))
        {
            var reserve = zone switch
            {
                RockhillHitZone.Head => 150f,
                RockhillHitZone.Neck => 100f,
                                RockhillHitZone.Jaw => 80f,
                RockhillHitZone.Chest => 50f,
                _ => 40f,
            };
            wound = wound with { Fracture = reserve, FractureType = damageType };
            if (zone == RockhillHitZone.Chest && _mobState.IsAlive(uid))
                EntityManager.System<SharedStunSystem>().TryUpdateStunDuration(uid, ArterialSlowDuration);
            _painPopup.PopupEntity(Loc.GetString("rockhill-bone-break"), uid, uid);
            _woundAudio.PlayFracture(uid, zone);
        }
        else
        {
            wound = wound with
            {
                Dislocation = zone == RockhillHitZone.Neck ? 80f : 40f,
                DislocationType = damageType,
                DisabledUntil = now + DislocationDisable,
            };
            if (anatomy.NextBoneHeal <= now)
                anatomy.NextBoneHeal = now + BoneLifeInterval;
            _painPopup.PopupEntity(Loc.GetString("rockhill-bone-dislocation"), uid, uid);
            _woundAudio.PlayDislocation(uid);
        }

        anatomy.BoneInjuries[zone] = wound;
        if (_mobState.IsAlive(uid) && anatomy.BoneImpactEnds <= now)
        {
            anatomy.BoneImpactEnds = now + ArterialSlowDuration;
            _woundAudio.PlayVoice(uid, RockhillWoundAudioSystem.VoiceCue.Scream);
            EntityManager.System<RockhillImpactFeedbackSystem>().ShowArterialTrauma(uid);
        }
        RefreshBoneState(uid, anatomy, now);
        RefreshPainAfterBoneChange(uid, anatomy);
        _movement.RefreshMovementSpeedModifiers(uid);
    }

    private void HealBoneDamage(EntityUid uid, RockhillVitalityComponent anatomy, RockhillHitZone zone,
        ProtoId<DamageTypePrototype> healedType, float amount, bool fullyHealed)
    {
        if (!anatomy.BoneInjuries.TryGetValue(zone, out var injury))
            return;

        var updated = injury;
        if (injury.Fracture > 0 && injury.FractureType == healedType)
            updated = updated with { Fracture = fullyHealed ? 0f : MathF.Max(0f, injury.Fracture - amount) };
        if (injury.Dislocation > 0 && injury.DislocationType == healedType)
            updated = updated with { Dislocation = fullyHealed ? 0f : MathF.Max(0f, injury.Dislocation - amount) };
        if (updated == injury)
            return;

        if (updated.Fracture <= 0 && updated.Dislocation <= 0)
            anatomy.BoneInjuries.Remove(zone);
        else
            anatomy.BoneInjuries[zone] = updated;
        RefreshBoneState(uid, anatomy, _timing.CurTime);
    }

    private void UpdateBones(EntityUid uid, RockhillVitalityComponent anatomy, TimeSpan now)
    {
        if (anatomy.BoneImpactEnds != TimeSpan.Zero && anatomy.BoneImpactEnds <= now)
        {
            anatomy.BoneImpactEnds = TimeSpan.Zero;
            _movement.RefreshMovementSpeedModifiers(uid);
        }

        // Track a tissue-disabled leg even while a cane permits standing. Hunger and thirst
        // can also change effective CON between hits, so revisit wounded legs after stat changes.
        if (anatomy.BoneInjuries.Count == 0 && anatomy.LocalArterialBleeding.Count == 0 && !anatomy.BoneCrawl &&
            !anatomy.ImpairedLeg && !anatomy.LocalDamage.ContainsKey(RockhillHitZone.LeftLeg) &&
            !anatomy.LocalDamage.ContainsKey(RockhillHitZone.RightLeg))
            return;

        var recovered = false;
        if (anatomy.NextBoneHeal <= now && anatomy.Dislocations != 0 && !_mobState.IsDead(uid))
        {
            anatomy.NextBoneHeal = now + BoneLifeInterval;
            foreach (var zone in Zones)
            {
                if (!anatomy.BoneInjuries.TryGetValue(zone, out var bone) || bone.Dislocation <= 0f)
                    continue;
                bone = bone with { Dislocation = MathF.Max(0f, bone.Dislocation - 0.25f) };
                recovered |= bone.Dislocation <= 0f;
                if (bone.Fracture <= 0f && bone.Dislocation <= 0f)
                    anatomy.BoneInjuries.Remove(zone);
                else
                    anatomy.BoneInjuries[zone] = bone;
            }
        }

        RefreshBoneState(uid, anatomy, now);
        if (recovered)
            RefreshPainAfterBoneChange(uid, anatomy);
    }

    private void RefreshPainAfterBoneChange(EntityUid uid, RockhillVitalityComponent anatomy)
    {
        var stats = CompOrNull<RockhillCharacterStatsComponent>(uid);
        var capacity = 200f * MathF.Max(0.1f, (stats?.Constitution ?? 10) / 10f);
        if (RefreshPain(anatomy, capacity, stats?.Endurance ?? 10))
            Dirty(uid, anatomy);
    }

    private static bool IsLegFunctionDisabled(RockhillVitalityComponent anatomy, RockhillHitZone leg, float capacity, TimeSpan now) =>
        TotalPhysical(anatomy, leg) >= capacity || IsBoneDisabled(anatomy, leg, now) ||
        IsArteriallyImpaired(anatomy, leg, now);

    private void RefreshBoneState(EntityUid uid, RockhillVitalityComponent anatomy, TimeSpan now)
    {
        byte fractures = 0;
        byte dislocations = 0;
        foreach (var (zone, bone) in anatomy.BoneInjuries)
        {
            if (bone.Fracture > 0f)
                fractures |= (byte) (1 << (int) zone);
            if (bone.Dislocation > 0f)
                dislocations |= (byte) (1 << (int) zone);
        }

        // The pinned artery datum temporarily disables its actual body part, just as
        // dislocation does. In a leg this is a conscious crawl, not blood-based criticality.
        var constitution = CompOrNull<RockhillCharacterStatsComponent>(uid)?.EffectiveConstitution ?? 10;
        var legCapacity = 100f * MathF.Max(0.1f, constitution / 10f);
        var leftTissue = TotalPhysical(anatomy, RockhillHitZone.LeftLeg) >= legCapacity;
        var rightTissue = TotalPhysical(anatomy, RockhillHitZone.RightLeg) >= legCapacity;
        var tissueImpaired = leftTissue || rightTissue;
        var leftLeg = IsLegFunctionDisabled(anatomy, RockhillHitZone.LeftLeg, legCapacity, now);
        var rightLeg = IsLegFunctionDisabled(anatomy, RockhillHitZone.RightLeg, legCapacity, now);
        var leftArm = IsArmDisabled(uid, anatomy, RockhillHitZone.LeftArm, now);
        var rightArm = IsArmDisabled(uid, anatomy, RockhillHitZone.RightArm, now);
        var canSupport = leftLeg != rightLeg && HasWorkingCaneHand(uid, leftArm, rightArm);
        var crawl = (leftLeg || rightLeg) && !canSupport;
        var noLimbs = leftLeg && rightLeg && leftArm && rightArm;
        var paralyzed = (fractures & ((1 << (int) RockhillHitZone.Head) | (1 << (int) RockhillHitZone.Neck))) != 0 ||
            (dislocations & (1 << (int) RockhillHitZone.Neck)) != 0;
        if (anatomy.Fractures == fractures && anatomy.Dislocations == dislocations && anatomy.BoneCrawl == crawl &&
            anatomy.NoWorkingLimbs == noLimbs && anatomy.SkeletalParalysis == paralyzed && anatomy.ImpairedLeg == tissueImpaired)
            return;

        anatomy.Fractures = fractures;
        anatomy.Dislocations = dislocations;
        anatomy.BoneCrawl = crawl;
        anatomy.ImpairedLeg = tissueImpaired;
        anatomy.NoWorkingLimbs = noLimbs;
        anatomy.SkeletalParalysis = paralyzed;
        Dirty(uid, anatomy);
        if ((crawl || paralyzed) && _mobState.IsAlive(uid))
        {
            if (!EntityManager.System<SharedStunSystem>().TryRockhillRest(uid))
                _standing.Down(uid);
        }
        _blocker.UpdateCanMove(uid);
        _movement.RefreshMovementSpeedModifiers(uid);
    }

    private bool HasWorkingCaneHand(EntityUid uid, bool leftDisabled, bool rightDisabled)
    {
        foreach (var handId in _painHands.EnumerateHands(uid))
        {
            if (!_painHands.TryGetHand(uid, handId, out var hand) ||
                hand.Value.Location == HandLocation.Left && leftDisabled ||
                hand.Value.Location == HandLocation.Right && rightDisabled)
                continue;
            if (HasComp<MobilityAidComponent>(_painHands.GetHeldItem(uid, handId)))
                return true;
        }
        return false;
    }

    private void OnJawSpeech(EntityUid uid, RockhillVitalityComponent anatomy, TransformSpeechEvent args)
    {
        if (args.Sender != uid || !anatomy.HasFracture(RockhillHitZone.Jaw))
            return;

        args.Message = string.Concat(args.Message.Select(c => c switch
        {
            't' or 'd' or 'k' or 'g' => 'h',
            'T' or 'D' or 'K' or 'G' => 'H',
            'т' or 'д' or 'к' or 'г' => 'х',
            'Т' or 'Д' or 'К' or 'Г' => 'Х',
            _ => c,
        }));
    }
}