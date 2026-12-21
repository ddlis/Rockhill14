using System.Numerics;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server.NPC.Systems;
using Content.Server.Rockhill;
using Content.Shared.ActionBlocker;
using Content.Shared.Armor;
using Content.Shared.Inventory;
using Content.Shared.Input;
using Content.Shared.Body.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.CombatMode;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Movement.Components;
using Content.Shared.Rockhill;
using Content.Shared.Standing;
using Content.Shared.Stunnable;
using Content.Shared.StatusEffectNew;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests.Rockhill;

public sealed class RockhillPainTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    private void Apply(EntityUid target, string type, float amount, RockhillHitZone? zone = null,
        EntityUid? origin = null, bool ignoreResistance = true)
    {
        var anatomy = SEntMan.GetComponent<RockhillVitalityComponent>(target);
        var original = anatomy.ScopedMeleeZone;
        anatomy.ScopedMeleeZone = zone;
        try
        {
            Server.System<DamageableSystem>().ChangeDamage(target,
                new DamageSpecifier { DamageDict = { [type] = FixedPoint2.New(amount) } },
                ignoreResistances: ignoreResistance, ignoreGlobalModifiers: true, origin: origin);
        }
        finally
        {
            anatomy.ScopedMeleeZone = original;
        }
    }

    [Test]
    public async Task LocalizedDamageReplicatesIndependentBruteAndBurnExamTiers()
    {
        const RockhillHitZone zone = RockhillHitZone.LeftLeg;
        byte pain = 0;
        foreach (var (amount, tier) in new[]
        {
            (10f, RockhillWoundSeverity.Minor),
            (20f, RockhillWoundSeverity.Moderate),
            (25f, RockhillWoundSeverity.Severe),
        })
        {
            await Server.WaitAssertion(() =>
            {
                Apply(SPlayer, "Slash", amount, zone);
                var anatomy = SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
                Assert.That(anatomy.GetExaminationInjury(zone), Is.EqualTo((tier, RockhillWoundSeverity.None)));
                Assert.That(anatomy.PainPercent, Is.GreaterThan(pain));
                pain = anatomy.PainPercent;
            });
            await RunTicks(3);
            await Client.WaitAssertion(() =>
            {
                var anatomy = CEntMan.GetComponent<RockhillVitalityComponent>(CPlayer);
                Assert.That(anatomy.GetExaminationInjury(zone), Is.EqualTo((tier, RockhillWoundSeverity.None)));
                Assert.That(anatomy.GetExaminationInjury(RockhillHitZone.RightLeg), Is.EqualTo(default((RockhillWoundSeverity, RockhillWoundSeverity))));
            });
        }

        foreach (var (amount, tier) in new[]
        {
            (10f, RockhillWoundSeverity.Minor),
            (20f, RockhillWoundSeverity.Moderate),
            (45f, RockhillWoundSeverity.Severe),
        })
        {
            await Server.WaitPost(() => Apply(SPlayer, "Heat", amount, zone));
            await RunTicks(3);
            await Client.WaitAssertion(() =>
                Assert.That(CEntMan.GetComponent<RockhillVitalityComponent>(CPlayer).GetExaminationInjury(zone),
                    Is.EqualTo((RockhillWoundSeverity.Severe, tier))));
        }

        await Server.WaitAssertion(() =>
        {
            var anatomy = SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
            var totalPain = anatomy.PainPercent;
            Apply(SPlayer, "Heat", -75f);
            Apply(SPlayer, "Slash", -45f);
            Assert.That(anatomy.PainPercent, Is.LessThan(totalPain));
        });
        await RunTicks(3);
        await Client.WaitAssertion(() =>
            Assert.That(CEntMan.GetComponent<RockhillVitalityComponent>(CPlayer).GetExaminationInjury(zone),
                Is.EqualTo((RockhillWoundSeverity.Minor, RockhillWoundSeverity.None))));
    }

    [Test]
    public async Task PeriodicWoundPainStunsAtSourceThresholdThenLeavesConsciousVictimProne()
    {
        await AddAtmosphere();
        await AddGravity(MapData.MapUid);
        await AddGravity();
        await RunTicks(3);
        Vector2 afterCollapse = default;
        var collapseStarted = TimeSpan.Zero;
        await Server.WaitAssertion(() =>
        {
            var anatomy = SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
            var pain = Server.System<RockhillVitalitySystem>();
            var timing = Server.ResolveDependency<IGameTiming>();
            var blocker = Server.System<ActionBlockerSystem>();
            var state = SEntMan.GetComponent<MobStateComponent>(SPlayer);
            Assert.That(RockhillVitalitySystem.PainCollapseChance(10), Is.EqualTo(20));
            Assert.That(RockhillVitalitySystem.PainCollapseChance(20), Is.EqualTo(10));

            Apply(SPlayer, "Blunt", 60, RockhillHitZone.LeftArm);
            Assert.That(anatomy.PainPercent, Is.EqualTo(85), "60% limb damage plus the authentic large bruise bonus.");
            anatomy.NextPainCheck = timing.CurTime;
            pain.EvaluatePain(SPlayer, anatomy, timing.CurTime, 0f);
            Assert.That(anatomy.PainShock, Is.EqualTo(RockhillPainShock.None), "Pain signs alone are not a fall.");

            Apply(SPlayer, "Blunt", 20, RockhillHitZone.RightArm);
            Assert.That(anatomy.PainPercent, Is.EqualTo(110));
            Assert.That(anatomy.Health.Float(), Is.EqualTo(100f));
            anatomy.NextPainCheck = timing.CurTime;
            pain.EvaluatePain(SPlayer, anatomy, timing.CurTime, 0.99f);
            Assert.That(anatomy.PainShock, Is.EqualTo(RockhillPainShock.None), "A roll outside the endurance-dependent chance does not cause a fall.");
            pain.EvaluatePain(SPlayer, anatomy, timing.CurTime, 0f);
            Assert.That(anatomy.PainShock, Is.EqualTo(RockhillPainShock.None), "The normal 10-second chance window cannot be rolled twice.");

            anatomy.NextPainCheck = timing.CurTime;
            collapseStarted = timing.CurTime;
            pain.EvaluatePain(SPlayer, anatomy, collapseStarted, 0f);
            Assert.That(anatomy.PainShock, Is.EqualTo(RockhillPainShock.Reeling));
            var standing = Server.System<StandingStateSystem>();
            Assert.That(standing.IsDown(SPlayer), Is.False, "The first second freezes the actor before they fall.");
            Assert.That(blocker.CanMove(SPlayer), Is.False);
            Assert.That(blocker.CanAttack(SPlayer), Is.False);
            Assert.That(blocker.CanInteract(SPlayer, null), Is.False);
            Assert.That(state.CurrentState, Is.EqualTo(MobState.Alive));
            Assert.That(anatomy.SoftCritical, Is.False, "Pain is not the HP critical state.");
        });
        await RunSeconds(1.2f);
        await Client.WaitAssertion(() =>
        {
            var anatomy = CEntMan.GetComponent<RockhillVitalityComponent>(CPlayer);
            Assert.That(anatomy.PainShock, Is.EqualTo(RockhillPainShock.Stunned));
            Assert.That(anatomy.PainPercent, Is.EqualTo(110));
        });
        await Server.WaitAssertion(() =>
        {
            var blocker = Server.System<ActionBlockerSystem>();
            Assert.That(SEntMan.HasComponent<StunnedComponent>(SPlayer), Is.True);
            var anatomy = SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
            Assert.That((anatomy.PainShockEnds - collapseStarted).TotalSeconds, Is.EqualTo(6d).Within(0.05d));
            Assert.That(Server.System<StandingStateSystem>().IsDown(SPlayer), Is.True);
            Assert.That(blocker.CanMove(SPlayer), Is.False);
            Assert.That(blocker.CanAttack(SPlayer), Is.False);
            Assert.That(blocker.CanInteract(SPlayer, null), Is.False);
            Assert.That(blocker.CanSpeak(SPlayer), Is.False);
            Assert.That(SEntMan.GetComponent<MobStateComponent>(SPlayer).CurrentState, Is.EqualTo(MobState.Alive));
            Assert.That(Server.System<StandingStateSystem>().Stand(SPlayer), Is.False);
            afterCollapse = SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates.Position;
        });
        await Move(DirectionFlag.East, 0.7f);
        await PressKey(ContentKeyFunctions.ToggleKnockdown);
        await Server.WaitAssertion(() =>
        {
            var pos = SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates.Position;
            Assert.That(Vector2.Distance(pos, afterCollapse), Is.LessThan(0.01f), "Movement input cannot produce a crawl while stunned.");
            Apply(SPlayer, "Blunt", -80);
            var anatomy = SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
            Assert.That(anatomy.PainPercent, Is.Zero);
            Assert.That(anatomy.PainShock, Is.EqualTo(RockhillPainShock.Stunned), "Treatment does not erase the already inflicted stun.");
        });
        await RunSeconds(3.5f);
        await Server.WaitAssertion(() =>
            Assert.That(Server.System<ActionBlockerSystem>().CanMove(SPlayer), Is.False, "Stun still blocks movement shortly before six seconds from the start."));
        await RunSeconds(0.9f);
        await Server.WaitAssertion(() =>
        {
            var anatomy = SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
            var blocker = Server.System<ActionBlockerSystem>();
            Assert.That(anatomy.PainShock, Is.EqualTo(RockhillPainShock.None));
            Assert.That(SEntMan.HasComponent<StunnedComponent>(SPlayer), Is.False);
            Assert.That(Server.System<StandingStateSystem>().IsDown(SPlayer), Is.True);
            Assert.That(blocker.CanMove(SPlayer), Is.True);
            Assert.That(blocker.CanSpeak(SPlayer, localWhisper: true), Is.True);
        });
        await Move(DirectionFlag.East, 0.3f);
        await Server.WaitAssertion(() =>
        {
            var pos = SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates.Position;
            Assert.That(Vector2.Distance(pos, afterCollapse), Is.GreaterThan(0.01f));
            Assert.That(Server.System<StandingStateSystem>().IsDown(SPlayer), Is.True);
        });
        await PressKey(ContentKeyFunctions.ToggleKnockdown);
        await RunSeconds(1.1f);
        await Server.WaitAssertion(() => Assert.That(Server.System<StandingStateSystem>().IsDown(SPlayer), Is.True));
        await RunSeconds(1.1f);
        await Server.WaitAssertion(() => Assert.That(Server.System<StandingStateSystem>().IsDown(SPlayer), Is.False));
    }

    [Test]
    public async Task PainNeverMakesAnUnconsciousHumanMoveOrSpeak()
    {
        await Server.WaitAssertion(() =>
        {
            var anatomy = SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
            var timing = Server.ResolveDependency<IGameTiming>();
            var blocker = Server.System<ActionBlockerSystem>();
            Apply(SPlayer, "Blunt", 70, RockhillHitZone.LeftArm);
            Apply(SPlayer, "Blunt", 30, RockhillHitZone.RightArm);
            anatomy.NextPainCheck = timing.CurTime;
            Server.System<RockhillVitalitySystem>().EvaluatePain(SPlayer, anatomy, timing.CurTime, 0f);
            Assert.That(anatomy.PainShock, Is.EqualTo(RockhillPainShock.Reeling));
            Apply(SPlayer, "Poison", 155);
            Assert.That(SEntMan.GetComponent<MobStateComponent>(SPlayer).CurrentState, Is.EqualTo(MobState.Critical));
            Assert.That(anatomy.SoftCritical, Is.False);
            Assert.That(anatomy.PainShock, Is.EqualTo(RockhillPainShock.None));
            Assert.That(anatomy.PainPercent, Is.GreaterThanOrEqualTo(100));
            Assert.That(blocker.CanMove(SPlayer), Is.False);
            Assert.That(blocker.CanSpeak(SPlayer, localWhisper: true), Is.False);
        });

        await RunSeconds(1.2f);
        await Server.WaitAssertion(() => Assert.That(Server.System<ActionBlockerSystem>().CanMove(SPlayer), Is.False));
    }

    [Test]
    public async Task AcutePainUsesPostArmorBluntImpactAndExpires()
    {
        await SpawnTarget("MobDwarf");
        var source = STarget!.Value;
        await Server.WaitAssertion(() =>
        {
            var damage = Server.System<DamageableSystem>();
            damage.SetDamageModifierSetId(SPlayer, "SlimePet");
            Apply(SPlayer, "Blunt", 40, RockhillHitZone.RightArm, source, ignoreResistance: false);
            var anatomy = SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
            Assert.That(anatomy.ImpactPainBlocksMovement, Is.False, "The actual 20 damage cannot trigger the heavy-impact stop.");
            var speed = SEntMan.GetComponent<MovementSpeedModifierComponent>(SPlayer);
            Assert.That(speed.CurrentWalkSpeed, Is.EqualTo(speed.BaseWalkSpeed * 0.85f).Within(0.01f));
        });

        await RunSeconds(0.45f);
        await Server.WaitAssertion(() =>
        {
            var speed = SEntMan.GetComponent<MovementSpeedModifierComponent>(SPlayer);
            Assert.That(speed.CurrentWalkSpeed, Is.EqualTo(speed.BaseWalkSpeed).Within(0.01f));
            Server.System<DamageableSystem>().SetDamageModifierSetId(SPlayer, null);
            Apply(SPlayer, "Blunt", 40, RockhillHitZone.RightArm, source);
            Assert.That(Server.System<ActionBlockerSystem>().CanMove(SPlayer), Is.False);
            Assert.That(SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer).ImpactPainBlocksMovement, Is.True);
            Assert.That(SEntMan.HasComponent<RockhillVitalityComponent>(source), Is.False);
        });
        await RunSeconds(0.95f);
        await Server.WaitAssertion(() => Assert.That(Server.System<ActionBlockerSystem>().CanMove(SPlayer), Is.True));
    }

    [Test]
    public async Task RepeatedNativeDaleBitesInjectNoAdrenalineAndRetainTheirHalfDose()
    {
        await AddAtmosphere();
        await SpawnTarget("MobXenoLonePraetorianNoGhost");
        var dale = STarget!.Value;
        await Server.WaitAssertion(() =>
        {
            Server.System<NPCSystem>().SleepNPC(dale);
            Server.System<SharedCombatModeSystem>().SetInCombatMode(dale, true);
        });

        for (var hit = 0; hit < 4; hit++)
        {
            var first = hit == 0;
            await Server.WaitAssertion(() =>
            {
                var solutions = Server.System<SharedSolutionContainerSystem>();
                var blood = SEntMan.GetComponent<BloodstreamComponent>(SPlayer);
                Assert.That(solutions.TryGetSolution(SPlayer, blood.BloodSolutionName, out _, out var solution), Is.True);
                var before = solution.GetTotalPrototypeQuantity("TranexamicAcid");
                Assert.That(SMelee.TryGetWeapon(dale, out var weapon, out var melee), Is.True);
                SMelee.AttemptLightAttack(dale, weapon, melee!, SPlayer);
                Assert.That(solution.GetTotalPrototypeQuantity("Stimulants").Float(), Is.Zero);
                Assert.That(solution.GetTotalPrototypeQuantity("TranexamicAcid").Float(),
                    Is.EqualTo(before.Float() + 0.5f).Within(0.01f), first ? "Initial bite" : "Repeated bite");
                Assert.That(Server.System<StatusEffectsSystem>().TryGetStatusEffect(SPlayer, "StatusEffectAdrenaline", out _), Is.False);
            });
            await RunSeconds(1.2f);
        }
        await Server.WaitAssertion(() =>
        {
            var statuses = Server.System<StatusEffectsSystem>();
            Assert.That(statuses.TryGetStatusEffect(SPlayer, "StatusEffectAdrenaline", out _), Is.False);
            Assert.That(statuses.TryGetStatusEffect(SPlayer, "StatusEffectStimulantsStamina", out _), Is.False);
        });
    }
    private void StrikeFrom(EntityUid attacker, RockhillHitZone zone, float blunt)
    {
        SEntMan.GetComponent<RockhillVitalityComponent>(attacker).Aim = zone;
        Server.System<SharedCombatModeSystem>().SetInCombatMode(attacker, true);
        Assert.That(SMelee.TryGetWeapon(attacker, out var weapon, out var melee), Is.True);
        var oldDamage = melee!.Damage;
        var oldStamina = melee.BluntStaminaDamageFactor;
        var boneClass = SEntMan.EnsureComponent<RockhillBoneStrikeComponent>(weapon);
        var oldClass = boneClass.Class;
        try
        {
            // This fixture isolates the pre-existing blunt-trauma track from random bone criticals.
            boneClass.Class = RockhillBoneAttack.Cut;
            // Fixed input through native melee, with no simultaneous vanilla stamina collapse.
            melee.Damage = new DamageSpecifier { DamageDict = { ["Blunt"] = FixedPoint2.New(blunt) } };
            melee.BluntStaminaDamageFactor = FixedPoint2.Zero;
            Assert.That(SMelee.AttemptLightAttack(attacker, weapon, melee, SPlayer), Is.True);
        }
        finally
        {
            melee.Damage = oldDamage;
            melee.BluntStaminaDamageFactor = oldStamina;
            boneClass.Class = oldClass;
        }
    }

    [Test]
    public async Task RepeatedSameLegMeleeProgressesFromRednessToLimpToImmediateBuckle()
    {
        await AddAtmosphere();
        await SpawnTarget("MobHuman");
        var attacker = STarget!.Value;
        var zone = RockhillHitZone.LeftLeg;
        byte firstOpacity = 0;
        float limpingSpeed = 0;
        for (var hit = 1; hit <= 3; hit++)
        {
            var count = hit;
            await Server.WaitAssertion(() =>
            {
                StrikeFrom(attacker, zone, 24);
                var anatomy = SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
                var speed = SEntMan.GetComponent<MovementSpeedModifierComponent>(SPlayer);
                Assert.That(RockhillVitalitySystem.TotalPhysical(anatomy, zone), Is.EqualTo(24 * count).Within(0.1f));
                Assert.That(anatomy.GetWoundOpacity(RockhillHitZone.RightLeg), Is.Zero);
                Assert.That(anatomy.Health.Float(), Is.EqualTo(100f));
                Assert.That(anatomy.ConcussionVision, Is.Zero);
                if (count == 1)
                {
                    firstOpacity = anatomy.GetWoundOpacity(zone);
                    Assert.That(firstOpacity, Is.GreaterThan(0));
                }
                if (count == 2)
                {
                    limpingSpeed = speed.CurrentWalkSpeed;
                    Assert.That(limpingSpeed, Is.LessThan(speed.BaseWalkSpeed));
                    Assert.That(anatomy.GetWoundOpacity(zone), Is.GreaterThan(firstOpacity));
                }
                Assert.That(anatomy.PainShock, Is.EqualTo(count < 3 ? RockhillPainShock.None : RockhillPainShock.Reeling));
            });
            if (count < 3)
                await RunSeconds(1.2f);
        }
        await RunSeconds(1.2f);
        await Server.WaitAssertion(() =>
        {
            var anatomy = SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
            Assert.That(anatomy.PainShock, Is.EqualTo(RockhillPainShock.Crawling));
            Assert.That(Server.System<StandingStateSystem>().IsDown(SPlayer), Is.True);
            Assert.That(Server.System<ActionBlockerSystem>().CanMove(SPlayer), Is.True);
        });
        await RunSeconds(3.2f);
        await Server.WaitAssertion(() =>
        {
            StrikeFrom(attacker, zone, 12);
            var anatomy = SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
            Assert.That(anatomy.PainShock, Is.EqualTo(RockhillPainShock.None), "Another blow within the cooldown cannot re-collapse the victim.");
            Assert.That(Server.System<StandingStateSystem>().IsDown(SPlayer), Is.True);
            Assert.That(SEntMan.GetComponent<MovementSpeedModifierComponent>(SPlayer).CurrentWalkSpeed, Is.LessThan(limpingSpeed));
            Apply(SPlayer, "Blunt", -84);
            Assert.That(anatomy.GetWoundOpacity(zone), Is.Zero);
        });
    }

    [Test]
    public async Task RepeatedHeavyHeadMeleeRespectsHelmetAndReplicatesTemporaryVisionAndFall()
    {
        await AddAtmosphere();
        await SpawnTarget("MobHuman");
        var attacker = STarget!.Value;
        await Server.WaitAssertion(() =>
        {
            var helm = SEntMan.SpawnEntity("ClothingHeadHelmetBasic", SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates);
            Assert.That(Server.System<InventorySystem>().TryEquip(SPlayer, helm, "head"), Is.True);
            var coefficients = SEntMan.GetComponent<ArmorComponent>(helm).Modifiers.Coefficients;
            var normalBlunt = coefficients["Blunt"];
            try
            {
                coefficients["Blunt"] = 0f;
                StrikeFrom(attacker, RockhillHitZone.Head, 80f);
                var anatomy = SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
                Assert.That(RockhillVitalitySystem.TotalPhysical(anatomy, RockhillHitZone.Head), Is.Zero);
                Assert.That(anatomy.ConcussionVision, Is.Zero);
                Assert.That(anatomy.PainShock, Is.EqualTo(RockhillPainShock.None));
            }
            finally
            {
                coefficients["Blunt"] = normalBlunt;
            }
        });
        await RunSeconds(1.2f);

        for (var hit = 1; hit <= 3; hit++)
        {
            var count = hit;
            await Server.WaitAssertion(() =>
            {
                StrikeFrom(attacker, RockhillHitZone.Head, 25f);
                var anatomy = SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
                Assert.That(RockhillVitalitySystem.TotalPhysical(anatomy, RockhillHitZone.Head), Is.EqualTo(count * 22.5f).Within(0.1f));
                Assert.That(anatomy.ConcussionVision, Is.EqualTo(count switch { 1 => 0, 2 => 45, _ => 80 }));
                Assert.That(anatomy.PainShock, Is.EqualTo(count < 3 ? RockhillPainShock.None : RockhillPainShock.Reeling));
                Assert.That(anatomy.Health.Float(), Is.EqualTo(100f));
                Assert.That(SEntMan.GetComponent<MobStateComponent>(SPlayer).CurrentState, Is.EqualTo(MobState.Alive));
            });
            if (count < 3)
                await RunSeconds(1.2f);
        }

        await RunTicks(10);
        await Client.WaitAssertion(() =>
            Assert.That(CEntMan.GetComponent<RockhillVitalityComponent>(CPlayer).ConcussionVision, Is.EqualTo(80)));
        await RunSeconds(4.3f);
        await Server.WaitAssertion(() =>
        {
            var anatomy = SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
            Assert.That(anatomy.ConcussionVision, Is.Zero);
            Assert.That(anatomy.PainShock, Is.EqualTo(RockhillPainShock.None));
            Assert.That(Server.System<StandingStateSystem>().IsDown(SPlayer), Is.True);
            Assert.That(RockhillVitalitySystem.TotalPhysical(anatomy, RockhillHitZone.Head), Is.EqualTo(67.5f).Within(0.1f));
        });
        await Client.WaitAssertion(() =>
            Assert.That(CEntMan.GetComponent<RockhillVitalityComponent>(CPlayer).ConcussionVision, Is.Zero));
    }

}
