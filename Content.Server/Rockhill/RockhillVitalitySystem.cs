using System.Linq;
using System.Collections.Generic;
using Content.Server.Destructible;
using Content.Shared.Damage.Components;
using Content.Shared.ActionBlocker;
using Content.Shared.Body;
using Content.Shared.Body.Systems;
using Content.Shared.Body.Events;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Humanoid;
using Content.Shared.Interaction.Events;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Systems;
using Content.Shared.Rockhill;
using Content.Shared.Standing;
using Content.Shared.Body.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server.Rockhill;

/// <summary>Projects vanilla damage and blood onto Rockhill's opt-in vitality and injury model.</summary>
public sealed partial class RockhillVitalitySystem : EntitySystem
{
    // Foot aim has no separate bodypart or replicated wound record.
    private static readonly RockhillHitZone[] Zones = Enum.GetValues<RockhillHitZone>()
        .Where(zone => zone <= RockhillHitZone.Stomach).ToArray();
    private static readonly ProtoId<DamageTypePrototype>[] Brute = ["Blunt", "Slash", "Piercing"];
    private static readonly ProtoId<DamageTypePrototype>[] Burn = ["Heat", "Shock", "Cold", "Caustic"];
    private const float CollapseBloodFraction = BloodstreamSystem.RockhillSurvivalFraction;

    [Dependency] private DamageableSystem _damage = default!;
    [Dependency] private DestructibleSystem _destructible = default!;
    [Dependency] private BloodstreamSystem _blood = default!;
    [Dependency] private SharedSolutionContainerSystem _solutions = default!;
    [Dependency] private BodySystem _body = default!;
    [Dependency] private MobThresholdSystem _thresholds = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private ActionBlockerSystem _blocker = default!;
    [Dependency] private MovementSpeedModifierSystem _movement = default!;
    [Dependency] private IGameTiming _timing = default!;

    private static readonly TimeSpan HeadTraumaKnockoutDuration = TimeSpan.FromSeconds(5);

    public override void Initialize()
    {
        SubscribeLocalEvent<RockhillCharacterStatsComponent, MapInitEvent>(OnCharacterReady, after: [typeof(BloodstreamSystem)]);
        SubscribeNetworkEvent<RockhillSelectHitZoneEvent>(OnAim);
        SubscribeLocalEvent<RockhillVitalityComponent, MobThresholdDamageEvent>(OnThresholdMetric);
        SubscribeLocalEvent<RockhillVitalityComponent, BleedRateChangedEvent>(OnBleedRateChanged);
        SubscribeLocalEvent<RockhillVitalityComponent, RockhillClottingEvent>(OnRockhillClotting);
        SubscribeLocalEvent<RockhillVitalityComponent, RockhillBloodTickEvent>(OnRockhillBloodTick);
        SubscribeLocalEvent<RockhillVitalityComponent, AttackAttemptEvent>(OnArterialArmAttack);
        SubscribeLocalEvent<RockhillVitalityComponent, UseAttemptEvent>(OnArterialArmUse);
        SubscribeLocalEvent<RockhillVitalityComponent, Content.Shared.Chat.TransformSpeechEvent>(OnJawSpeech);
#pragma warning disable CS0618 // Use the applied delta, not requested damage that the container may reject.
        SubscribeLocalEvent<RockhillCharacterStatsComponent, DamageChangedEvent>(OnPainfulImpact, after: [typeof(MobThresholdSystem)]);
#pragma warning restore CS0618
        SubscribeLocalEvent<RockhillVitalityComponent, RefreshMovementSpeedModifiersEvent>(OnRefreshMovement);
        SubscribeLocalEvent<RockhillVitalityComponent, DownedEvent>(OnRockhillDowned);
        SubscribeLocalEvent<RockhillVitalityComponent, StoodEvent>(OnRockhillStood);
    }

    private void OnRockhillDowned(EntityUid uid, RockhillVitalityComponent comp, DownedEvent args)
    {
        EntityManager.System<RockhillSprintSystem>().Disable(uid);
        EntityManager.System<RockhillSneakSystem>().Disable(uid);
        RefreshRockhillCrawlProfile(uid, comp);
    }

    private void OnCharacterReady(Entity<RockhillCharacterStatsComponent> ent, ref MapInitEvent args)
    {
        // Dwarves inherit MobHuman, so prototype inheritance alone is not a valid species check.
        if (!TryComp<HumanoidProfileComponent>(ent, out var profile) || profile.Species != "Human")
            return;

        EnsureComp<RockhillVitalityComponent>(ent);
        // The Rockhill green/blue pools are authoritative; remove the inherited SS14 stun pool.
        RemComp<StaminaComponent>(ent);
        EntityManager.System<RockhillNutritionSystem>().InitializeHuman(ent);
        _destructible.RemoveDamageGibBehavior(ent);
        _blood.ConfigureRockhillBloodCycle(ent.Owner);
        _thresholds.SetAuthoritativeChecks(ent, true);
    }

    private void OnAim(RockhillSelectHitZoneEvent msg, EntitySessionEventArgs args)
    {
        if (args.SenderSession.AttachedEntity is {} actor &&
            TryComp<RockhillVitalityComponent>(actor, out var anatomy) && Enum.IsDefined(msg.Zone))
            anatomy.Aim = msg.Zone;
    }

    public override void Update(float frameTime)
    {
        // Transfusions and blood loss can change the collapse condition without changing a damage counter.
        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<RockhillVitalityComponent, BloodstreamComponent>();
        while (query.MoveNext(out var uid, out var anatomy, out var bloodstream))
        {
            UpdatePain(uid, anatomy, now);
            RefreshArmFunction(uid, anatomy, now);
            UpdateBones(uid, anatomy, now);
            RefreshRockhillCrawlProfile(uid, anatomy);
            if (anatomy.HeadTraumaKnockoutEnds != TimeSpan.Zero && now >= anatomy.HeadTraumaKnockoutEnds)
            {
                anatomy.HeadTraumaKnockoutEnds = TimeSpan.Zero;
                if (!_mobState.IsDead(uid))
                    _thresholds.VerifyThresholds(uid);
            }

            if (anatomy.NextBloodCheck > now)
                continue;

            anatomy.NextBloodCheck = now + TimeSpan.FromSeconds(0.5);
            var blood = GetUsableBloodLevel(uid);
            if ((blood <= CollapseBloodFraction || anatomy.BloodFaintEnds > now) != anatomy.BloodCollapse)
                _thresholds.VerifyThresholds(uid);
            else if (UpdateHeart(anatomy, blood) | RefreshBleedingVisuals(anatomy, bloodstream.BleedAmount))
                Dirty(uid, anatomy);
        }
    }

    private void OnThresholdMetric(EntityUid uid, RockhillVitalityComponent comp, ref MobThresholdDamageEvent args)
    {
        var actual = _damage.GetAllDamage((uid, args.Damageable));
        var previousHeadBrute = HeadAndEyeTotal(comp, Brute).Float();
        var closedArterial = 0f;
        var closedBleeding = Reconcile(uid, comp, actual, Brute, ref closedArterial)
            + Reconcile(uid, comp, actual, Burn, ref closedArterial);
        if (closedBleeding > 0f || closedArterial > 0f)
        {
            comp.ApplyingLocalBleedClosure = true;
            try
            {
                _blood.TryModifyBleedAmount(uid, -closedBleeding, arterialChange: -closedArterial, localClosure: true);
            }
            finally
            {
                comp.ApplyingLocalBleedClosure = false;
            }
        }

        var constitution = TryComp<RockhillCharacterStatsComponent>(uid, out var stats) ? stats.EffectiveConstitution : 10;
        var vitalCapacity = 200f * Math.Max(0.1f, constitution / 10f);
        var legCapacity = vitalCapacity / 2f;
        var headBurn = HeadAndEyeTotal(comp, Burn).Float();
        var worstBurn = MathF.Max(headBurn,
            LocalTotal(comp, RockhillHitZone.Chest, Burn).Float());
        var burnPressure = FixedPoint2.New(MathF.Min(worstBurn / vitalCapacity, 1f) * 150f);
        var toxin = Amount(actual, "Poison") + Amount(actual, "Radiation");
        var oxygen = Amount(actual, "Asphyxiation") + Amount(actual, "Bloodloss");
        var pressure = FixedPoint2.Max(burnPressure, FixedPoint2.Max(toxin, oxygen));
        var health = (FixedPoint2) 100 - pressure;

        var headBrute = HeadAndEyeTotal(comp, Brute).Float();
        var blood = GetUsableBloodLevel(uid);
        comp.BloodCollapse = blood <= CollapseBloodFraction || comp.BloodFaintEnds > _timing.CurTime;
        comp.HeartDamageWithoutBlood = MathF.Max(MathF.Max(headBrute,
            headBurn) * 100f / vitalCapacity,
            MathF.Max(toxin.Float(), oxygen.Float()));
        var heartChanged = UpdateHeart(comp, blood);
        // A fresh nonlethal threshold crossing causes a finite knockout, not coma until the
        // damage is healed. Redmoon head criticals use a five-second ordinary knockout.
        var headKnockoutThreshold = vitalCapacity * 0.70f;
        if (previousHeadBrute < headKnockoutThreshold && headBrute >= headKnockoutThreshold &&
            headBrute < vitalCapacity && !_mobState.IsDead(uid))
            comp.HeadTraumaKnockoutEnds = _timing.CurTime + HeadTraumaKnockoutDuration;

        // Blunt torso trauma can cause pain shock and rib fracture, not an independent hard KO.
        var losesConsciousness = oxygen > 75 || comp.BloodCollapse || comp.HeadTraumaKnockoutEnds > _timing.CurTime;
        // Redmoon's default Crit and FullCrit thresholds are both zero. The earlier
        // Rockhill crawl/whisper health band is available only as a no-hardcrit adaptation.
        var softCritical = comp.AllowSoftCriticalHealth && !losesConsciousness &&
            health <= 0 && health > -50 && !_mobState.IsDead(uid);
        var softCriticalChanged = comp.SoftCritical != softCritical;
        comp.SoftCritical = softCritical;
        // Damage to the neck has its own ledger. Severe mechanical neck trauma only prevents crawling
        // if the Human is already in soft critical; it does not apply the head's lethal threshold.
        var neckTrauma = LocalTotal(comp, RockhillHitZone.Neck, Brute).Float() >= vitalCapacity * 0.90f;
        var neckTraumaChanged = comp.NeckTraumaPreventsCrawl != neckTrauma;
        comp.NeckTraumaPreventsCrawl = neckTrauma;

        // Deliberately deterministic first-pass vital trauma, not a random reproduction of every Redmoon wound.
        if (headBrute >= vitalCapacity)
            pressure = FixedPoint2.Max(pressure, 200);
        else if (losesConsciousness)
            pressure = FixedPoint2.Max(pressure, 100);

        RefreshArmFunction(uid, comp, _timing.CurTime);

        var impaired = TotalPhysical(comp, RockhillHitZone.LeftLeg) >= legCapacity ||
            TotalPhysical(comp, RockhillHitZone.RightLeg) >= legCapacity;
        var oldLegSeverity = LegSeverity(comp);
        var wounds = 0UL;
        var examination = 0UL;
        var opacity = 0UL;
        ushort eyeOpacity = 0;
        foreach (var zone in Zones)
        {
            if (zone == RockhillHitZone.Stomach)
                continue; // The torso holds stomach tissue; the precise abdomen has a separate rupture flag.
            var capacity = RockhillVitalityComponent.IsEye(zone) || zone is RockhillHitZone.Head or RockhillHitZone.Neck or RockhillHitZone.Jaw or RockhillHitZone.Chest
                ? vitalCapacity : legCapacity;
            wounds |= ResolveWound(comp, zone, capacity).Pack(zone);
            var bruteTier = ExaminationTier(LocalTotal(comp, zone, Brute).Float() / capacity, 0.50f);
            var burnTier = ExaminationTier(LocalTotal(comp, zone, Burn).Float() / capacity, 0.75f);
            examination |= (((ulong) burnTier << 2) | (ulong) bruteTier) << ((int) zone * 4);
            var alpha = (byte) Math.Clamp(MathF.Floor(510f * TotalPhysical(comp, zone) / capacity), 0f, 255f);
            if (RockhillVitalityComponent.IsEye(zone))
                eyeOpacity |= (ushort) (alpha << ((int) (zone - RockhillHitZone.LeftEye) * 8));
            else
                opacity |= (ulong) alpha << ((int) zone * 8);
        }

        var painChanged = RefreshPain(comp, vitalCapacity, stats?.Endurance ?? 10);
        if (comp.PainShock != RockhillPainShock.None)
        {
            if (pressure >= 100 || _mobState.IsDead(uid))
                SetPainShock(uid, comp, RockhillPainShock.None, _timing.CurTime);
            else if (comp.LocalPainShockZone is { } shockZone && !HasSevereLocalBluntTrauma(comp, shockZone, constitution))
                SetPainShock(uid, comp, RockhillPainShock.None, _timing.CurTime);
        }

        var woundsChanged = comp.WoundVisuals != wounds || comp.WoundOpacity != opacity || comp.EyeWoundOpacity != eyeOpacity ||
            comp.ExaminationInjuries != examination;
        comp.ExaminationInjuries = examination;
        comp.EyeWoundOpacity = eyeOpacity;
        comp.WoundOpacity = opacity;
        comp.WoundVisuals = wounds;
        var refreshMovement = comp.Health != health || softCriticalChanged ||
            comp.ImpairedLeg != impaired || oldLegSeverity != LegSeverity(comp);
        if (refreshMovement || woundsChanged || heartChanged || neckTraumaChanged || painChanged)
        {
            comp.Health = health;
            comp.ImpairedLeg = impaired;
            Dirty(uid, comp);
        }

        if (comp.ImpairedLeg || comp.BoneCrawl || comp.NoWorkingLimbs)
            RefreshBoneState(uid, comp, _timing.CurTime);
        RefreshRockhillCrawlProfile(uid, comp);
        if (refreshMovement)
            _movement.RefreshMovementSpeedModifiers(uid);

        if (softCriticalChanged && softCritical)
        {
            EntityManager.System<RockhillSprintSystem>().Disable(uid);
            EntityManager.System<RockhillSneakSystem>().Disable(uid);
        }

        // Hard and soft critical share MobState.Critical. Neck wounds can also change crawl permission
        // without changing the mob state; always run the native blocker on either transition.
        if (softCriticalChanged || softCritical && neckTraumaChanged)
            _blocker.UpdateCanMove(uid);

        EntityManager.System<RockhillSurrenderSystem>().RefreshEpisode(uid, comp);
        args.Damage = pressure;
    }

    private float GetUsableBloodLevel(EntityUid uid)
    {
        // Before a body has a bloodstream solution, there is no reported deficit.
        if (!TryComp<BloodstreamComponent>(uid, out var blood) ||
            !_solutions.TryGetSolution(uid, blood.BloodSolutionName, out _))
            return 1f;

        return _blood.GetRockhillBloodFraction((uid, blood));
    }

    private static bool UpdateHeart(RockhillVitalityComponent comp, float blood)
    {
        var worst = MathF.Max(comp.HeartDamageWithoutBlood, (1f - blood) * 100f);
        // The original heart art steps down, rather than jumping early to the next ten-percent frame.
        var value = (byte) Math.Clamp(MathF.Floor(worst), 0f, 100f);
        var bloodPercent = (byte) Math.Clamp(MathF.Floor(blood * 100f), 0f, 100f);
        var bloodAtSurvivalLimit = blood <= CollapseBloodFraction;
        var updated = value != comp.HeartDamage || bloodPercent != comp.BloodPercent ||
            bloodAtSurvivalLimit != comp.BloodAtSurvivalLimit;
        comp.BloodAtSurvivalLimit = bloodAtSurvivalLimit;
        comp.HeartDamage = value;
        comp.BloodPercent = bloodPercent;
        return updated;
    }

    private static RockhillWoundSeverity LegSeverity(RockhillVitalityComponent comp) =>
        (RockhillWoundSeverity) Math.Max((byte) comp.GetWoundVisual(RockhillHitZone.LeftLeg).Severity,
            (byte) comp.GetWoundVisual(RockhillHitZone.RightLeg).Severity);

    private void OnRefreshMovement(EntityUid uid, RockhillVitalityComponent comp, RefreshMovementSpeedModifiersEvent args)
    {
        var bloodSpeed = comp.BloodSymptoms switch
        {
            1 => 0.9f,
            2 => 0.8f,
            3 => 0.6f,
            _ => 1f,
        };
        var rawLegCrawl = comp.BoneCrawl && comp.ImpairedLeg;
        var (walk, sprint) = (1f, 1f);
        if (!comp.SoftCritical && !comp.BoneCrawl &&
            (comp.ArterialSlowEnds > _timing.CurTime || comp.BoneImpactEnds > _timing.CurTime ||
                comp.AbdominalImpactEnds > _timing.CurTime))
            (walk, sprint) = (0.5f, 0.5f);
        else if (!rawLegCrawl && comp.ImpairedLeg || comp.ArterialLegImpaired)
            (walk, sprint) = (0.65f, 0.55f);
        else if (!rawLegCrawl && LegSeverity(comp) >= RockhillWoundSeverity.Severe)
            (walk, sprint) = (0.75f, 0.65f);
        else if (!rawLegCrawl && LegSeverity(comp) >= RockhillWoundSeverity.Moderate ||
            comp.HasDislocation(RockhillHitZone.LeftLeg) || comp.HasDislocation(RockhillHitZone.RightLeg))
            (walk, sprint) = (0.85f, 0.75f);
        else if (!comp.SoftCritical && comp.AcutePainEnds > _timing.CurTime)
            (walk, sprint) = (0.85f, 0.75f);

        walk *= bloodSpeed;
        sprint *= bloodSpeed;
        if (!MathHelper.CloseTo(comp.InjuryWalkPrediction, walk) || !MathHelper.CloseTo(comp.InjurySprintPrediction, sprint))
        {
            comp.InjuryWalkPrediction = walk;
            comp.InjurySprintPrediction = sprint;
            Dirty(uid, comp);
        }

        if (TryRefreshRockhillCrawlSpeed(uid, comp, args, bloodSpeed))
            return; // The native crawl profile already includes the existing blood and limb penalties.
        args.ModifySpeed(walk, sprint);
    }

    private static RockhillWoundSeverity ExaminationTier(float fraction, float severe) => fraction switch
    {
        _ when fraction >= severe => RockhillWoundSeverity.Severe,
        >= 0.25f => RockhillWoundSeverity.Moderate,
        > 0f => RockhillWoundSeverity.Minor,
        _ => RockhillWoundSeverity.None,
    };

    private static RockhillWoundVisual ResolveWound(RockhillVitalityComponent anatomy, RockhillHitZone zone, float capacity)
    {
        if (!anatomy.LocalDamage.TryGetValue(zone, out var ledger))
            return default;

        var blunt = Amount(ledger, "Blunt").Float();
        var cut = Amount(ledger, "Slash").Float();
        var puncture = Amount(ledger, "Piercing").Float();
        var burn = LocalTotal(anatomy, zone, Burn).Float();
        var fraction = (blunt + cut + puncture + burn) / capacity;
        var severity = fraction switch
        {
            >= 0.60f => RockhillWoundSeverity.Severe,
            >= 0.25f => RockhillWoundSeverity.Moderate,
            >= 0.05f => RockhillWoundSeverity.Minor,
            _ => RockhillWoundSeverity.None,
        };
        if (severity == RockhillWoundSeverity.None)
            return default;

        var kind = blunt >= cut && blunt >= puncture && blunt >= burn ? RockhillWoundKind.Bruise
            : cut >= puncture && cut >= burn ? RockhillWoundKind.Cut
            : puncture >= burn ? RockhillWoundKind.Puncture
            : RockhillWoundKind.Burn;
        return new(kind, severity);
    }
    private float Reconcile(EntityUid uid, RockhillVitalityComponent anatomy, DamageSpecifier current,
        ProtoId<DamageTypePrototype>[] types, ref float closedArterial)
    {
        var closedBleeding = 0f;
        foreach (var type in types)
        {
            var recorded = FixedPoint2.Zero;
            foreach (var zoneDamage in anatomy.LocalDamage.Values)
                recorded += Amount(zoneDamage, type);

            var delta = Amount(current, type) - recorded;
            if (delta > 0)
            {
                var part = ResolveZone(uid, anatomy.ScopedMeleeZone ?? RockhillHitZone.Chest);
                if (!anatomy.LocalDamage.TryGetValue(part, out var ledger))
                    anatomy.LocalDamage[part] = ledger = new DamageSpecifier();
                ledger.DamageDict[type] = Amount(ledger, type) + delta;
            }
            else if (delta < 0)
            {
                // Ordinary medicine heals its own damage type, starting at the worst affected region.
                var remaining = -delta;
                while (remaining > 0)
                {
                    DamageSpecifier? mostDamaged = null;
                    var mostDamagedZone = RockhillHitZone.Chest;
                    var highest = FixedPoint2.Zero;
                    foreach (var part in Zones)
                    {
                        if (!anatomy.LocalDamage.TryGetValue(part, out var ledger))
                            continue;

                        var amount = Amount(ledger, type);
                        if (amount <= highest)
                            continue;

                        highest = amount;
                        mostDamaged = ledger;
                        mostDamagedZone = part;
                    }

                    if (mostDamaged == null)
                        break;

                    var healed = FixedPoint2.Min(remaining, highest);
                    HealBoneDamage(uid, anatomy, mostDamagedZone, type, healed.Float(), highest == healed);
                    HealAbdominalDamage(uid, anatomy, mostDamagedZone, type, healed.Float(), highest == healed);
                    if (highest == healed)
                    {
                        mostDamaged.DamageDict.Remove(type);
                        if (anatomy.LocalBleeding.TryGetValue(mostDamagedZone, out var rates) &&
                            rates.Remove(type, out var closed))
                        {
                            closedBleeding += closed.Rate;
                            if (rates.Count == 0)
                                anatomy.LocalBleeding.Remove(mostDamagedZone);
                        }

                        if (anatomy.LocalArterialBleeding.TryGetValue(mostDamagedZone, out var artery) &&
                            artery.InjuryType == type)
                        {
                            closedArterial += artery.Rate;
                            anatomy.LocalArterialBleeding.Remove(mostDamagedZone);
                        }
                    }
                    else
                        mostDamaged.DamageDict[type] = highest - healed;
                    remaining -= healed;
                }
            }
        }
        return closedBleeding;
    }

    internal RockhillHitZone ResolveZone(EntityUid uid, RockhillHitZone chosen)
    {
        chosen = RockhillVitalityComponent.HandToArm(RockhillVitalityComponent.FootToLeg(
            RockhillVitalityComponent.SkullToHead(chosen)));
        // Redmoon's precise stomach target resolves to its shared torso bodypart for tissue damage.
        if (chosen == RockhillHitZone.Stomach)
            return RockhillHitZone.Chest;
        if (chosen == RockhillHitZone.Neck)
        {
            // There is no standalone Neck organ in the native Human: it is a surface hit area
            // over the connection of the head and torso. A missing socket falls back to the torso.
            var hasHead = false;
            var hasTorso = false;
            foreach (var part in _body.EnumerateOrgans<OrganComponent>(uid))
            {
                hasHead |= part.Comp1.Category == "Head";
                hasTorso |= part.Comp1.Category == "Torso";
                if (hasHead && hasTorso)
                    return RockhillHitZone.Neck;
            }
            return RockhillHitZone.Chest;
        }

        if (RockhillVitalityComponent.IsEye(chosen))
        {
            // The native Human has one paired Eyes organ, not two independently installed organs.
            // Preserve left/right aim when it exists; striking an empty socket is a Head hit.
            var hasHead = false;
            var hasEyes = false;
            foreach (var organ in _body.EnumerateOrgans<OrganComponent>(uid))
            {
                hasHead |= organ.Comp1.Category == "Head";
                hasEyes |= organ.Comp1.Category == "Eyes";
            }
            return hasHead ? hasEyes ? chosen : RockhillHitZone.Head : RockhillHitZone.Chest;
        }

        ProtoId<OrganCategoryPrototype> category = chosen switch
        {
            RockhillHitZone.Head or RockhillHitZone.Jaw => "Head",
            RockhillHitZone.LeftArm => "ArmLeft",
            RockhillHitZone.RightArm => "ArmRight",
            RockhillHitZone.LeftLeg => "LegLeft",
            RockhillHitZone.RightLeg => "LegRight",
            _ => "Torso",
        };
        foreach (var organ in _body.EnumerateOrgans<OrganComponent>(uid))
        {
            if (organ.Comp1.Category == category)
                return chosen;
        }

        return RockhillHitZone.Chest;
    }

    private static FixedPoint2 Amount(DamageSpecifier spec, ProtoId<DamageTypePrototype> type) =>
        spec.DamageDict.GetValueOrDefault(type);

    private static FixedPoint2 LocalTotal(RockhillVitalityComponent anatomy, RockhillHitZone zone,
        ProtoId<DamageTypePrototype>[] types)
    {
        var total = FixedPoint2.Zero;
        if (!anatomy.LocalDamage.TryGetValue(zone, out var damage))
            return total;

        foreach (var type in types)
            total += Amount(damage, type);

        return total;
    }

    private static FixedPoint2 HeadAndEyeTotal(RockhillVitalityComponent anatomy, ProtoId<DamageTypePrototype>[] types) =>
        LocalTotal(anatomy, RockhillHitZone.Head, types) +
        LocalTotal(anatomy, RockhillHitZone.LeftEye, types) +
        LocalTotal(anatomy, RockhillHitZone.RightEye, types);

    public static float TotalPhysical(RockhillVitalityComponent anatomy, RockhillHitZone zone) =>
        (LocalTotal(anatomy, zone, Brute) + LocalTotal(anatomy, zone, Burn)).Float();
}
