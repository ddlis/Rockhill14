using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Client.DamageOverlay;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks.Operators.Combat.Melee;
using Content.Server.NPC.Systems;
using Content.Server.Rockhill;
using Content.Shared.ActionBlocker;
using Content.Shared.Body.Components;
using Content.Shared.Body.Systems;
using Content.Shared.Damage.Systems;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Components;
using Content.Shared.Rockhill;
using Content.Shared.Standing;
using Content.Shared.Stunnable;
using Content.Shared.Input;
using Robust.Shared.GameObjects;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests.Rockhill;

public sealed class RockhillBloodCycleTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    private BloodstreamSystem Blood => Server.System<BloodstreamSystem>();
    private RockhillVitalityComponent Anatomy => SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
    private BloodstreamComponent Bloodstream => SEntMan.GetComponent<BloodstreamComponent>(SPlayer);
    private MobState State => SEntMan.GetComponent<MobStateComponent>(SPlayer).CurrentState;

    private float SourceUnits() => Blood.GetRockhillBloodFraction(SPlayer) * 560f;

    private RockhillHitZone StrikeRealVolf(bool arterialChest, EntityUid? victim = null, RockhillHitZone? arteryAt = null)
    {
        var target = victim ?? SPlayer;
        var anatomy = SEntMan.GetComponent<RockhillVitalityComponent>(target);
        var blood = SEntMan.GetComponent<BloodstreamComponent>(target);
        var damage = Server.System<DamageableSystem>();
        var random = Server.ResolveDependency<IRobustRandom>();
        var ai = Server.System<NPCSystem>();
        var nextPainCheck = anatomy.NextPainCheck;
        var originallyDown = Server.System<StandingStateSystem>().IsDown(target);
        var wanted = arteryAt ?? RockhillHitZone.Chest;
        for (var seed = 0; seed < 800; seed++)
        {
            var attackCoords = SEntMan.GetCoordinates(victim == null ? TargetCoords : PlayerCoords);
            var attacker = SEntMan.SpawnEntity("MobRockhillVolf", attackCoords);
            ai.WakeNPC(attacker);
            var blackboard = new NPCBlackboard();
            blackboard.SetValue(NPCBlackboard.Owner, attacker);
            blackboard.SetValue("BloodTestVictim", target);
            var attack = new MeleeAttackOperator { TargetKey = "BloodTestVictim" };
            attack.Initialize(SEntMan.EntitySysManager.DependencyCollection);
            random.SetSeed(seed);
            Assert.That(attack.Update(blackboard, 0), Is.EqualTo(HTNOperatorStatus.Finished));
            SEntMan.DeleteEntity(attacker);
            var hit = anatomy.LocalDamage.Single(kv => kv.Value.DamageDict.GetValueOrDefault("Slash").Float() > 0f).Key;
            if (arterialChest ? hit == wanted && blood.ArterialBleedAmount > 0f
                              : blood.ArterialBleedAmount == 0f && MathF.Abs(blood.BleedAmount - 0.4f) < 0.001f)
            {
                Blood.ConfigureRockhillBloodCycle(target);
                return hit;
            }

            damage.ClearAllDamage(target);
            // This was a rejected trial, not part of the measured fight. A different
            // seeded bite can disable a leg, and healing no longer auto-stands it.
            if (!originallyDown)
                SEntMan.RemoveComponent<KnockedDownComponent>(target);
            anatomy.ArterialSlowEnds = TimeSpan.Zero;
            anatomy.AcutePainEnds = TimeSpan.Zero;
            anatomy.NextPainCheck = nextPainCheck;
        }

        Assert.Fail("The native operator did not produce the required bite from the deterministic seed range.");
        return default;
    }

    [Test]
    public async Task OrdinaryVolfCutClotsSlowlyWithoutCausingCollapse()
    {
        await AddAtmosphere();
        var part = default(RockhillHitZone);
        await Server.WaitAssertion(() =>
        {
            part = StrikeRealVolf(arterialChest: false);
            Assert.That(Bloodstream.UpdateInterval, Is.EqualTo(TimeSpan.FromSeconds(2)));
            var reference = Bloodstream.BloodReferenceSolution;
            Assert.That(reference.Volume.Float(), Is.EqualTo(600f));
            Assert.That(Bloodstream.MaxVolumeModifier, Is.EqualTo(1.2f));
            Assert.That(SourceUnits(), Is.EqualTo(560f).Within(0.05f));
        });

        await RunSeconds(18.2f);
        await Server.WaitAssertion(() =>
        {
            TestContext.Out.WriteLine($"Normal at 18s: {SourceUnits():F2}/560; rate {Bloodstream.BleedAmount:F2}");
            Assert.That(SourceUnits(), Is.GreaterThan(559f));
            Assert.That(Bloodstream.BleedAmount, Is.EqualTo(0.22f).Within(0.005f));
            Assert.That(State, Is.EqualTo(MobState.Alive));
            Assert.That(Anatomy.IsBleedingAt(part), Is.True);
        });

        await RunSeconds(6);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Bloodstream.BleedAmount, Is.EqualTo(0.2f).Within(0.005f));
            Assert.That(Anatomy.BloodSymptoms, Is.Zero);
            Assert.That(Anatomy.GetWoundOpacity(part), Is.GreaterThan(0));
        });
    }

    [Test]
    public async Task CriticalVolfChestCutBleedsThroughStagesAndRecoversAfterBloodRestoration()
    {
        await AddAtmosphere();
        await Server.WaitAssertion(() =>
        {
            StrikeRealVolf(arterialChest: true);
            Assert.That(Bloodstream.BleedAmount, Is.GreaterThan(50f));
            Assert.That(Anatomy.IsBleedingAt(RockhillHitZone.Chest), Is.True);
            Assert.That(Anatomy.GetWoundOpacity(RockhillHitZone.Chest), Is.GreaterThan(0));
        });

        await RunSeconds(4.2f);
        await Server.WaitAssertion(() =>
        {
            TestContext.Out.WriteLine($"Chest at 4s: {SourceUnits():F2}/560");
            Assert.That(SourceUnits(), Is.InRange(457f, 461f));
            Assert.That(Anatomy.BloodSymptoms, Is.EqualTo(1));
        });
        await RunSeconds(6);
        await Server.WaitAssertion(() =>
        {
            TestContext.Out.WriteLine($"Chest at 10s: {SourceUnits():F2}/560");
            Assert.That(SourceUnits(), Is.InRange(306f, 313f));
            Assert.That(Anatomy.BloodSymptoms, Is.EqualTo(2));
        });
        await RunSeconds(4);
        await Server.WaitAssertion(() =>
        {
            TestContext.Out.WriteLine($"Chest at 14s: {SourceUnits():F2}/560");
            Assert.That(SourceUnits(), Is.InRange(205f, 215f));
            Assert.That(Anatomy.BloodSymptoms, Is.EqualTo(3));
            Assert.That(Bloodstream.ArterialBleedAmount, Is.EqualTo(50f), "No passive arterial clotting.");
        });
        await RunSeconds(4);
        await Server.WaitAssertion(() =>
        {
            TestContext.Out.WriteLine($"Chest at 18s: {SourceUnits():F2}/560");
            Assert.That(SourceUnits(), Is.InRange(105f, 116f));
            Assert.That(State, Is.EqualTo(MobState.Critical));
            Assert.That(Anatomy.BloodCollapse, Is.True);
            Assert.That(Anatomy.Health.Float(), Is.GreaterThan(90f));
            Assert.That(Anatomy.IsBleedingAt(RockhillHitZone.Chest), Is.True);
            Assert.That(Anatomy.BleedingZones, Is.EqualTo(1 << (int) RockhillHitZone.Chest));
        });

        await Server.WaitAssertion(() =>
        {
            Blood.TryModifyBleedAmount(SPlayer, -Bloodstream.BleedAmount);
            Blood.TryRegulateBloodLevel(SPlayer, 600);
        });
        await RunSeconds(10.7f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(State, Is.EqualTo(MobState.Alive));
            Assert.That(Anatomy.BloodSymptoms, Is.Zero);
            Assert.That(Anatomy.IsBleedingAt(RockhillHitZone.Chest), Is.False);
            Assert.That(Anatomy.GetWoundOpacity(RockhillHitZone.Chest), Is.GreaterThan(0));
        });
    }

    [Test]
    public async Task ChestArteryImmediatelyHurtsAndSlowsAtFullBloodWithoutForcingFullCritical()
    {
        await AddAtmosphere();
        await AddGravity();
        await RunTicks(8);
        var down = false;
        await Server.WaitAssertion(() => down = Server.System<StandingStateSystem>().IsDown(SPlayer));
        if (down)
        {
            // The fixture attaches before air is installed. Transient critical recovery no
            // longer stands a Human automatically; compare arterial speed upright.
            await PressKey(ContentKeyFunctions.ToggleKnockdown);
            await RunSeconds(2.2f);
        }
        await Server.WaitAssertion(() =>
        {
            Assert.That(Server.System<StandingStateSystem>().IsDown(SPlayer), Is.False);
        });
        await Server.WaitAssertion(() =>
        {
            var now = Server.ResolveDependency<IGameTiming>().CurTime;
            // Exercise the guaranteed wound response separately from the ordinary probabilistic pain collapse.
            Anatomy.NextPainCheck = now + TimeSpan.FromSeconds(16);
            StrikeRealVolf(arterialChest: true);

            var speed = SEntMan.GetComponent<MovementSpeedModifierComponent>(SPlayer);
            Assert.That(Anatomy.PainPercent, Is.EqualTo(100), "The chest's open arterial wound immediately hits the local pain cap.");
            Assert.That(SourceUnits(), Is.GreaterThan(559f));
            Assert.That(Anatomy.Health.Float(), Is.EqualTo(100f));
            Assert.That(Anatomy.ConcussionVision, Is.Zero);
            Assert.That(State, Is.EqualTo(MobState.Alive));
            Assert.That(Server.System<ActionBlockerSystem>().CanMove(SPlayer), Is.True);
            Assert.That(Anatomy.PainShock, Is.EqualTo(RockhillPainShock.None));
            Assert.That(Anatomy.ArterialSlowEnds - now, Is.EqualTo(TimeSpan.FromSeconds(2)));
            Assert.That(speed.CurrentWalkSpeed, Is.EqualTo(speed.BaseWalkSpeed * 0.5f).Within(0.01f));

            // One native bleed-reduction dose (the amount delivered by Gauze) is not a repaired artery.
            Blood.TryModifyBleedAmount(SPlayer, -10f);
            Assert.That(Bloodstream.ArterialBleedAmount, Is.GreaterThan(39f));
            Assert.That(Anatomy.PainPercent, Is.EqualTo(100));
        });

        await RunSeconds(2.3f);
        await Server.WaitAssertion(() =>
        {
            var speed = SEntMan.GetComponent<MovementSpeedModifierComponent>(SPlayer);
            Assert.That(Anatomy.ArterialSlowEnds, Is.EqualTo(TimeSpan.Zero));
            Assert.That(speed.CurrentWalkSpeed, Is.EqualTo(speed.BaseWalkSpeed).Within(0.01f));
            Assert.That(Anatomy.PainPercent, Is.EqualTo(100));
            Assert.That(Anatomy.GetWoundOpacity(RockhillHitZone.Chest), Is.GreaterThan(0));

            Blood.TryModifyBleedAmount(SPlayer, -Bloodstream.BleedAmount);
            Assert.That(Anatomy.PainPercent, Is.InRange(7, 10), "Closing the artery removes its pain, not the underlying cut.");
            Assert.That(Anatomy.GetWoundOpacity(RockhillHitZone.Chest), Is.GreaterThan(0));
            Assert.That(State, Is.EqualTo(MobState.Alive));
        });
    }

    [Test]
    public void ArteryCueUpgradesTheSameBiteWithoutFlashingAgain()
    {
        var state = new RockhillImpactPresentation();
        var now = TimeSpan.FromSeconds(30);
        state.Begin(new RockhillImpactFeedbackEvent(default, 2, 1, Vector2.UnitX), now, true);
        Assert.That(state.ScreenShake(now, 1f, false, Matrix3x2.Identity).Length(), Is.EqualTo(15f));
        var flash = state.Flash(now).Alpha;
        state.Begin(new RockhillImpactFeedbackEvent(default, 0, 2, Vector2.UnitX), now, true);
        Assert.That(state.ScreenShake(now, 1f, false, Matrix3x2.Identity).Length(), Is.EqualTo(20f));
        Assert.That(state.Flash(now).Alpha, Is.EqualTo(flash));
        Assert.That(state.ScreenShake(now + TimeSpan.FromSeconds(0.41), 1f, false, Matrix3x2.Identity), Is.EqualTo(Vector2.Zero));
    }

    [Test]
    public async Task NativeVolfArterialLegForcesConsciousCrawlThenExpiresWithoutClosingTheWound()
    {
        await AddAtmosphere();
        await Server.WaitAssertion(() =>
        {
            StrikeRealVolf(arterialChest: true, arteryAt: RockhillHitZone.LeftLeg);
            Assert.That(Anatomy.ArterialLegImpaired, Is.True);
            Assert.That(Anatomy.BoneCrawl, Is.True);
            Assert.That(State, Is.EqualTo(MobState.Alive));
            Assert.That(SourceUnits(), Is.GreaterThan(559f));
        });
        await RunSeconds(2.3f);
        await Server.WaitAssertion(() =>
        {
            var mover = SEntMan.GetComponent<MovementSpeedModifierComponent>(SPlayer);
            Assert.That(Anatomy.ArterialSlowEnds, Is.EqualTo(TimeSpan.Zero));
            Assert.That(mover.CurrentWalkSpeed, Is.LessThan(mover.BaseWalkSpeed * 0.3f));
            var blocker = Server.System<ActionBlockerSystem>();
            Assert.That(blocker.CanMove(SPlayer), Is.True);
            Assert.That(blocker.CanSpeak(SPlayer, localWhisper: true), Is.True);
            var standing = Server.System<StandingStateSystem>();
            Assert.That(standing.IsDown(SPlayer), Is.True);
            Assert.That(standing.Stand(SPlayer), Is.False);
            Blood.TryRegulateBloodLevel(SPlayer, 600);
        });
        await RunSeconds(8);
        await Server.WaitAssertion(() =>
        {
            var mover = SEntMan.GetComponent<MovementSpeedModifierComponent>(SPlayer);
            Assert.That(Anatomy.ArterialLegImpaired, Is.False);
            Assert.That(Anatomy.BoneCrawl, Is.False);
            Assert.That(Server.System<StandingStateSystem>().IsDown(SPlayer), Is.True);
            Assert.That(mover.CurrentWalkSpeed, Is.LessThan(mover.BaseWalkSpeed));
            Assert.That(Anatomy.IsBleedingAt(RockhillHitZone.LeftLeg), Is.True);
        });
        await PressKey(ContentKeyFunctions.ToggleKnockdown);
        await RunSeconds(2.2f);
        await Server.WaitAssertion(() =>
            Assert.That(Server.System<StandingStateSystem>().IsDown(SPlayer), Is.False));
    }

    [Test]
    public async Task ArterialArmOnlyPreventsAttackingWithThatHandUntilItsTimerExpires()
    {
        await AddAtmosphere();
        await Server.WaitAssertion(() =>
        {
            var now = Server.ResolveDependency<IGameTiming>().CurTime;
            Anatomy.NextPainCheck = now + TimeSpan.FromSeconds(16);
            StrikeRealVolf(arterialChest: true, arteryAt: RockhillHitZone.LeftArm);
            Assert.That(Anatomy.LocalArterialBleeding[RockhillHitZone.LeftArm].ImpairedUntil - now,
                Is.EqualTo(TimeSpan.FromSeconds(10)));
            Assert.That(Anatomy.PainPercent, Is.InRange(65, 70));
            var hands = Server.System<SharedHandsSystem>();
            var left = hands.EnumerateHands(SPlayer).First(id =>
                hands.TryGetHand(SPlayer, id, out var hand) && hand.Value.Location == HandLocation.Left);
            var right = hands.EnumerateHands(SPlayer).First(id =>
                hands.TryGetHand(SPlayer, id, out var hand) && hand.Value.Location == HandLocation.Right);
            var blocker = Server.System<ActionBlockerSystem>();
            hands.TrySetActiveHand(SPlayer, left);
            Assert.That(blocker.CanAttack(SPlayer), Is.False);
            hands.TrySetActiveHand(SPlayer, right);
            Assert.That(blocker.CanAttack(SPlayer), Is.True);
            Assert.That(blocker.CanMove(SPlayer), Is.True);
            hands.TrySetActiveHand(SPlayer, left);
        });
        await RunSeconds(10.2f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Server.System<ActionBlockerSystem>().CanAttack(SPlayer), Is.True);
            Assert.That(State, Is.EqualTo(MobState.Alive));
            Assert.That(Anatomy.IsBleedingAt(RockhillHitZone.LeftArm), Is.True);
            Assert.That(Anatomy.PainPercent, Is.InRange(65, 70), "Ten seconds impair the arm, not the life of its wound.");
        });
    }

    [Test]
    public async Task RealGauzeReducesCriticalBleedingWithoutErasingTheInjury()
    {
        await AddAtmosphere();
        await SpawnTarget("MobHuman");
        await PlaceInHands("Gauze1");
        await Server.WaitAssertion(() => StrikeRealVolf(arterialChest: true, STarget!.Value));

        await Interact();
        await RunSeconds(3);
        await Server.WaitAssertion(() =>
        {
            var target = STarget!.Value;
            var blood = SEntMan.GetComponent<BloodstreamComponent>(target);
            var anatomy = SEntMan.GetComponent<RockhillVitalityComponent>(target);
            Assert.That(blood.ArterialBleedAmount, Is.InRange(39f, 41f));
            Assert.That(anatomy.IsBleedingAt(RockhillHitZone.Chest), Is.True);
            Assert.That(anatomy.GetWoundOpacity(RockhillHitZone.Chest), Is.GreaterThan(0));
        });
    }

    [Test]
    public async Task BriefLowBloodFaintExpiresWithoutOverridingAnotherCauseOfCritical()
    {
        await AddAtmosphere();
        await Server.WaitAssertion(() =>
        {
            Blood.TryRegulateBloodLevel(SPlayer, 600, referenceFactor: 0.35f);
            Assert.That(State, Is.EqualTo(MobState.Alive));
            var vitality = Server.System<RockhillVitalitySystem>();
            vitality.FaintFromBloodLoss(SPlayer, Anatomy, Blood.GetRockhillBloodFraction(SPlayer), 5);
            Assert.That(State, Is.EqualTo(MobState.Critical));
            Assert.That(Anatomy.Health.Float(), Is.EqualTo(100f));
            // Prevent a second random faint later in the check.
            Blood.TryRegulateBloodLevel(SPlayer, 600);
        });
        await RunSeconds(5.7f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(State, Is.EqualTo(MobState.Alive));
            Blood.TryRegulateBloodLevel(SPlayer, 600, referenceFactor: 0.35f);
            Server.System<RockhillVitalitySystem>().FaintFromBloodLoss(SPlayer, Anatomy, Blood.GetRockhillBloodFraction(SPlayer), 5);
            Blood.TryRegulateBloodLevel(SPlayer, 600, referenceFactor: 0.1f);
        });
        await RunSeconds(5.7f);
        await Server.WaitAssertion(() => Assert.That(State, Is.EqualTo(MobState.Critical),
            "The transient faint expired, but the survival-threshold collapse remains."));
    }

    [Test]
    public async Task DwarfRetainsItsNativeBloodCycle()
    {
        await Server.WaitAssertion(() =>
        {
            var dwarf = SEntMan.SpawnEntity("MobDwarf", SEntMan.GetCoordinates(TargetCoords));
            var blood = SEntMan.GetComponent<BloodstreamComponent>(dwarf);
            Assert.That(blood.RockhillBloodCycle, Is.False);
            Assert.That(blood.UpdateInterval, Is.EqualTo(TimeSpan.FromSeconds(3)));
            Assert.That(blood.BloodlossThreshold, Is.EqualTo(0.9f));
            Assert.That(blood.BleedReductionAmount, Is.EqualTo(0.33f));
        });
    }
}