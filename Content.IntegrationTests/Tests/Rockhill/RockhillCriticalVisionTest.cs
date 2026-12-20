using Content.Client.DamageOverlay;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.Body.Systems;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Rockhill;

namespace Content.IntegrationTests.Tests.Rockhill;

public sealed class RockhillCriticalVisionTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    [Test]
    public void PassageUsesVitalityWhileCirculationOnlyClosesTheAperture()
    {
        var body = new RockhillVitalityComponent { Health = 70, BloodPercent = 21, BloodAtSurvivalLimit = true };
        var first = RockhillCriticalVision.Describe(MobState.Critical, body);
        body.BloodPercent = 5;
        var deeper = RockhillCriticalVision.Describe(MobState.Critical, body);
        Assert.That(first.Passage, Is.Zero);
        Assert.That(deeper.Passage, Is.Zero);
        Assert.That(deeper.AperturePressure, Is.GreaterThan(first.AperturePressure));
        Assert.That(deeper.Unconscious, Is.EqualTo(1f));

        body.BloodAtSurvivalLimit = false;
        body.BloodPercent = 100;
        Assert.That(RockhillCriticalVision.Describe(MobState.Critical, body).Strength, Is.Zero,
            "An independent high-vitality knockout has no Dying passage.");
        body.Health = -20;
        body.SoftCritical = true;
        var soft = RockhillCriticalVision.Describe(MobState.Critical, body);
        Assert.That(soft.Passage, Is.EqualTo(2f));
        Assert.That(soft.Unconscious, Is.Zero);
        Assert.That(RockhillCriticalVision.Describe(MobState.Critical, body, sleeping: true).Unconscious, Is.EqualTo(1f));
        body.Health = -50;
        body.SoftCritical = false;
        var hard = RockhillCriticalVision.Describe(MobState.Critical, body);
        Assert.That(hard.Passage, Is.EqualTo(6f));
        Assert.That(hard.AperturePressure, Is.GreaterThan(soft.AperturePressure));
        body.Health = -99;
        Assert.That(RockhillCriticalVision.Describe(MobState.Critical, body).Passage, Is.EqualTo(10f));
        Assert.That(RockhillCriticalVision.Describe(MobState.Dead, body), Is.EqualTo(default(RockhillCriticalVision)));

        var opening = first.Approach(deeper, 0.1f);
        Assert.That(opening.AperturePressure, Is.InRange(first.AperturePressure + 0.01f, deeper.AperturePressure - 0.01f));
        var recovering = opening.Approach(default, 0.1f);
        Assert.That(recovering.Strength, Is.GreaterThan(0f).And.LessThan(opening.Strength));
        Assert.That(recovering.AperturePressure, Is.GreaterThan(0f).And.LessThan(opening.AperturePressure));
    }

    [TestCase(0f, 0)]
    [TestCase(9.99f, 0)]
    [TestCase(10f, 1)]
    [TestCase(19.99f, 1)]
    [TestCase(20f, 2)]
    [TestCase(25f, 3)]
    [TestCase(30f, 4)]
    [TestCase(35f, 5)]
    [TestCase(40f, 6)]
    [TestCase(45f, 7)]
    [TestCase(76f, 7)]
    public void OxygenMatchesOriginalBands(float airloss, int stage) =>
        Assert.That(RockhillCriticalVision.OxygenStage(airloss), Is.EqualTo(stage));

    [Test]
    public void OnlyActualUnconsciousnessCanCloseTheWorldToFullBlack()
    {
        Assert.That(RockhillCriticalVision.ShouldBlackOut(MobState.Alive, false), Is.False,
            "Lying down, a faint warning, ordinary stun, and conscious blood loss do not change this state.");
        Assert.That(RockhillCriticalVision.ShouldBlackOut(MobState.Critical, true), Is.False);
        Assert.That(RockhillCriticalVision.ShouldBlackOut(MobState.Critical, true, sleeping: true), Is.True);
        Assert.That(RockhillCriticalVision.ShouldBlackOut(MobState.Critical, false), Is.True);
        Assert.That(RockhillCriticalVision.ShouldBlackOut(MobState.Dead, false), Is.False, "Death has its own card.");
        var opacity = RockhillCriticalVision.AdvanceBlackout(0f, true, 0.1f);
        Assert.That(opacity, Is.GreaterThan(0f).And.LessThan(1f));
        for (var i = 0; i < 8; i++)
            opacity = RockhillCriticalVision.AdvanceBlackout(opacity, true, 0.1f);
        Assert.That(opacity, Is.EqualTo(1f), "No residual world visibility at a stable blackout.");
        opacity = RockhillCriticalVision.AdvanceBlackout(opacity, false, 0.1f);
        Assert.That(opacity, Is.GreaterThan(0f).And.LessThan(1f));
        for (var i = 0; i < 9; i++)
            opacity = RockhillCriticalVision.AdvanceBlackout(opacity, false, 0.1f);
        Assert.That(opacity, Is.Zero);
    }

    [Test]
    public async Task OwnedAirlossUpdatesEveryStageThenTrueOxygenCollapseRecoversWithTreatment()
    {
        await AddAtmosphere();
        foreach (var (target, stage, state) in new[]
        {
            (5f, 0, MobState.Alive), (15f, 1, MobState.Alive), (23f, 2, MobState.Alive),
            (50f, 7, MobState.Alive), (82f, 7, MobState.Critical), (33f, 4, MobState.Alive),
            (0f, 0, MobState.Alive),
        })
        {
            await Server.WaitAssertion(() =>
            {
                var system = Server.System<DamageableSystem>();
                // Native breathing may heal asphyxiation between steps; target the next
                // band from the actual damage, while the separate table tests exact cutoffs.
                var current = RockhillCriticalVision.OwnerAirloss(system, SPlayer);
                system.ChangeDamage(SPlayer,
                    new DamageSpecifier { DamageDict = { ["Asphyxiation"] = FixedPoint2.New(target - current) } },
                    ignoreResistances: true, ignoreGlobalModifiers: true);
            });
            await RunTicks(8);
            await Client.WaitAssertion(() =>
            {
                var anatomy = CEntMan.GetComponent<RockhillVitalityComponent>(CPlayer);
                var visibleState = CEntMan.GetComponent<MobStateComponent>(CPlayer).CurrentState;
                var oxygen = RockhillCriticalVision.OwnerAirloss(Client.System<DamageableSystem>(), CPlayer);
                Assert.That(visibleState, Is.EqualTo(state));
                Assert.That(RockhillCriticalVision.OxygenStage(oxygen), Is.EqualTo(stage));
                Assert.That(RockhillCriticalVision.ShouldBlackOut(visibleState, anatomy.SoftCritical),
                    Is.EqualTo(state == MobState.Critical));
                if (state == MobState.Critical)
                    Assert.That(RockhillCriticalOverlay.Describe(visibleState, anatomy).Dying, Is.False,
                        "A genuine oxygen knockout above zero vitality can black out without labeling the player dying.");
            });
        }
    }

    [Test]
    public async Task RealOwnerIrisRespondsToBloodDrainAndRecoveryAndEndsAtDeath()
    {
        await AddAtmosphere();
        void SetBlood(float ratio)
        {
            Assert.That(Server.System<BloodstreamSystem>().TryRegulateBloodLevel(SPlayer, 600, referenceFactor: ratio), Is.True);
            Server.System<MobThresholdSystem>().VerifyThresholds(SPlayer);
        }
        RockhillCriticalVision Target()
        {
            var state = CEntMan.GetComponent<MobStateComponent>(CPlayer).CurrentState;
            return RockhillCriticalVision.Describe(state, CEntMan.GetComponent<RockhillVitalityComponent>(CPlayer));
        }

        await Server.WaitAssertion(() => SetBlood(0.20f));
        await RunTicks(8);
        var shallow = default(RockhillCriticalVision);
        await Client.WaitAssertion(() =>
        {
            shallow = Target();
            Assert.That(shallow.Strength, Is.EqualTo(1f));
            Assert.That(shallow.Passage, Is.Zero, "Low blood is a separate trigger while HP is still positive.");
        });

        await Server.WaitAssertion(() => SetBlood(0.05f));
        await RunTicks(8);
        await Client.WaitAssertion(() =>
        {
            Assert.That(Target().AperturePressure, Is.GreaterThan(shallow.AperturePressure));
            Assert.That(Target().Passage, Is.Zero);
        });

        await Server.WaitAssertion(() => SetBlood(1f));
        await RunTicks(8);
        await Client.WaitAssertion(() => Assert.That(Target().Strength, Is.Zero));

        await Server.WaitAssertion(() => Server.System<DamageableSystem>().ChangeDamage(SPlayer,
            new DamageSpecifier { DamageDict = { ["Poison"] = FixedPoint2.New(200) } },
            ignoreResistances: true, ignoreGlobalModifiers: true));
        await RunTicks(8);
        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.GetComponent<MobStateComponent>(CPlayer).CurrentState, Is.EqualTo(MobState.Dead));
            Assert.That(Target().Strength, Is.Zero);
        });
    }
}
