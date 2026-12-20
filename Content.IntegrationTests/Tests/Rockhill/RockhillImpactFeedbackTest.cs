using System.Numerics;
using Content.Client.DamageOverlay;
using Content.Client.Viewport;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server.NPC.Systems;
using Content.Server.Rockhill;
using Content.Shared.CCVar;
using Content.Shared.Body.Systems;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.CombatMode;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Rockhill;
using Robust.Client.Graphics;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests.Rockhill;

public sealed class RockhillImpactFeedbackTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    [TestPrototypes]
    private const string Prototypes = """
- type: damageModifierSet
  id: RockhillImpactFullBlock
  coefficients:
    Slash: 0
- type: damageModifierSet
  id: RockhillImpactHalfBlock
  coefficients:
    Slash: 0.5
""";

    [Test]
    public void UsesOriginalDamageBandsAndBoundedMotionWithoutRestrobing()
    {
        Assert.That(RockhillImpactFeedbackSystem.Classify(0f, 0f, 10), Is.EqualTo(((byte) 0, (byte) 0)));
        Assert.That(RockhillImpactFeedbackSystem.Classify(9f, 0f, 10), Is.EqualTo(((byte) 1, (byte) 0)));
        Assert.That(RockhillImpactFeedbackSystem.Classify(10f, 0f, 10), Is.EqualTo(((byte) 2, (byte) 0)));
        Assert.That(RockhillImpactFeedbackSystem.Classify(17f, 0f, 10), Is.EqualTo(((byte) 2, (byte) 1)));
        Assert.That(RockhillImpactFeedbackSystem.Classify(20f, 0f, 10), Is.EqualTo(((byte) 3, (byte) 1)));
        Assert.That(RockhillImpactFeedbackSystem.Classify(35f, 0f, 10), Is.EqualTo(((byte) 3, (byte) 2)));
        Assert.That(RockhillImpactFeedbackSystem.Classify(0f, 35f, 10), Is.EqualTo(((byte) 3, (byte) 0)));
        Assert.That(RockhillImpactPresentation.PainBand(20), Is.EqualTo(2));
        Assert.That(RockhillImpactPresentation.PainBand(80), Is.EqualTo(5));
        Assert.That(RockhillImpactPresentation.PainBand(99), Is.EqualTo(6));

        var state = new RockhillImpactPresentation();
        var hit = new RockhillImpactFeedbackEvent(default, 3, 2, Vector2.UnitX);
        var now = TimeSpan.FromSeconds(10);
        state.Begin(hit, now, true);
        Assert.That(state.ScreenShake(now, 1f, false, Matrix3x2.Identity).Length(), Is.EqualTo(20f));
        Assert.That(state.ScreenShake(now, 0f, false, Matrix3x2.Identity).Length(), Is.EqualTo(6.6f).Within(0.001f));
        Assert.That(state.ScreenShake(now, 1f, true, Matrix3x2.Identity), Is.EqualTo(Vector2.Zero));
        Assert.That(state.Flash(now, true).Alpha, Is.LessThan(state.Flash(now).Alpha));
        Assert.That(state.HeavyImpactShade(now), Is.EqualTo(0.30f));
        Assert.That(state.HeavyImpactShade(now.Add(TimeSpan.FromSeconds(0.49))), Is.Zero);

        var later = now.Add(TimeSpan.FromSeconds(0.15));
        var faded = state.Flash(later).Alpha;
        state.Begin(hit, later, true);
        Assert.That(state.Flash(later).Alpha, Is.EqualTo(faded), "Repeated hits do not restart the same red flash.");
        Assert.That(state.ScreenShake(now.Add(TimeSpan.FromSeconds(0.41)), 1f, false, Matrix3x2.Identity), Is.EqualTo(Vector2.Zero));
        Assert.That(state.Flash(now.Add(TimeSpan.FromSeconds(0.48))).Alpha, Is.Zero);
        state.Clear();
        Assert.That(state.Flash(now).Alpha, Is.Zero);
    }

    [Test]
    public void SevenBitesFadeIndependentlyOfPredictionTime()
    {
        var state = new RockhillImpactPresentation();
        var actualTime = TimeSpan.FromSeconds(1);
        var predictedTime = TimeSpan.FromSeconds(100);
        var cue = new RockhillImpactFeedbackEvent(default, 2, 1, Vector2.UnitX);
        for (var bite = 0; bite < 7; bite++)
        {
            state.Begin(cue, predictedTime, true, actualTime);
            Assert.That(state.Flash(actualTime).Alpha, Is.EqualTo(0.70f));
            Assert.That(state.Flash(actualTime + TimeSpan.FromSeconds(0.16)).Alpha, Is.InRange(0.15f, 0.27f));
            Assert.That(state.Flash(actualTime + TimeSpan.FromSeconds(0.35)).Alpha, Is.Zero);
            // Simulate prediction jumping backward between otherwise normally spaced bites.
            predictedTime -= TimeSpan.FromSeconds(3);
            actualTime += TimeSpan.FromSeconds(0.77);
        }
    }

    private void ApplySlash(EntityUid target, float damage) => Server.System<DamageableSystem>().ChangeDamage(target,
        new DamageSpecifier { DamageDict = { ["Slash"] = FixedPoint2.New(damage) } });

    private void AssertLocalFeedback(int band, bool shake)
    {
        var client = Client.System<DamageOverlaySystem>().RockhillImpact;
        var clock = Client.ResolveDependency<IGameTiming>();
        var now = clock.CurTime;
        var visual = client.Flash(clock.RealTime);
        Assert.That(visual.Band, Is.EqualTo(band));
        if (band > 0)
            Assert.That(visual.Alpha, Is.GreaterThan(0f));
        var shakes = client.ScreenShake(now, 1f, false, Matrix3x2.Identity).LengthSquared() > 0f;
        Assert.That(shakes, Is.EqualTo(shake));
    }

    private float FinalViewportTextureShift()
    {
        var eyes = Client.ResolveDependency<IEyeManager>();
        var eye = CEntMan.GetComponent<EyeComponent>(CPlayer).Eye;
        Assert.That(eyes.CurrentEye, Is.SameAs(eye));
        Assert.That(eye.Offset.Length(), Is.EqualTo(0f).Within(0.002f), "Injury shake must not move the actual eye.");

        Assert.That(eyes.MainViewport, Is.TypeOf<ScalingViewport>());
        var viewport = (ScalingViewport) eyes.MainViewport;
        // Headless Clyde does not draw the control, so bind the same eye the viewport UI controller sets on a frame.
        viewport.Eye = eye;
        var original = UIBox2i.FromDimensions(0, 0, 960, 540);
        var blit = viewport.GetImpactDrawBox(original);
        Assert.That(blit.Left, Is.LessThanOrEqualTo(original.Left + 0.002f));
        Assert.That(blit.Top, Is.LessThanOrEqualTo(original.Top + 0.002f));
        Assert.That(blit.Right, Is.GreaterThanOrEqualTo(original.Right - 0.002f));
        Assert.That(blit.Bottom, Is.GreaterThanOrEqualTo(original.Bottom - 0.002f));
        var offset = (blit.TopLeft + blit.BottomRight - (Vector2) original.TopLeft - (Vector2) original.BottomRight) / 2f;
        return offset.Length();
    }

    [Test]
    public async Task AuthenticatedOwnerGetsNativeWolfCueAfterArmorButNotOtherBodies()
    {
        await AddAtmosphere();
        await SpawnTarget("MobHuman");
        await Server.WaitAssertion(() =>
        {
            ApplySlash(STarget!.Value, 35f);
            SEntMan.DeleteEntity(STarget.Value);
        });
        await RunTicks(3);
        await Client.WaitAssertion(() =>
        {
            AssertLocalFeedback(0, false);
            Assert.That(FinalViewportTextureShift(), Is.EqualTo(0f).Within(0.002f));
        });

        EntityUid wolf = default;
        await Server.WaitAssertion(() =>
        {
            wolf = SEntMan.SpawnAtPosition("MobRockhillVolf", SEntMan.GetCoordinates(TargetCoords));
            Server.System<NPCSystem>().SleepNPC(wolf);
        });
        void Strike(string? armor)
        {
            Server.System<NPCSystem>().SleepNPC(wolf);
            Server.System<SharedCombatModeSystem>().SetInCombatMode(wolf, true);
            Server.System<DamageableSystem>().SetDamageModifierSetId(SPlayer, armor);
            Assert.That(SMelee.TryGetWeapon(wolf, out var weapon, out var melee), Is.True);
            Assert.That(SMelee.AttemptLightAttack(wolf, weapon, melee!, SPlayer), Is.True);
        }

        await Server.WaitAssertion(() => Strike("RockhillImpactFullBlock"));
        await RunTicks(3);
        await Client.WaitAssertion(() =>
        {
            AssertLocalFeedback(0, false);
            Assert.That(FinalViewportTextureShift(), Is.EqualTo(0f).Within(0.002f));
        });

        await RunSeconds(1.25f);
        await Task.Delay(490); // Visual fade uses a monotonic real clock; simulated test ticks do not advance it.
        await Server.WaitAssertion(() => Strike("RockhillImpactHalfBlock"));
        await RunTicks(3);
        await Client.WaitAssertion(() =>
        {
            var client = Client.System<DamageOverlaySystem>().RockhillImpact;
            var now = Client.ResolveDependency<IGameTiming>().CurTime;
            // A native 15..20 bite is only 7.5..10 after this padding: still red, never shakes.
            Assert.That(client.Flash(Client.ResolveDependency<IGameTiming>().RealTime).Band, Is.InRange(1, 2));
            Assert.That(client.Flash(Client.ResolveDependency<IGameTiming>().RealTime).Alpha, Is.GreaterThan(0f));
            Assert.That(client.ScreenShake(now, 1f, false, Matrix3x2.Identity), Is.EqualTo(Vector2.Zero));
        });

        await RunSeconds(1.25f);
        await Task.Delay(490); // Visual fade uses a monotonic real clock; simulated test ticks do not advance it.
        await Server.WaitAssertion(() => Strike(null));
        await RunTicks(3);
        await Client.WaitAssertion(() =>
        {
            var client = Client.System<DamageOverlaySystem>().RockhillImpact;
            var now = Client.ResolveDependency<IGameTiming>().CurTime;
            Assert.That(client.Flash(Client.ResolveDependency<IGameTiming>().RealTime).Band, Is.InRange(2, 3));
            Assert.That(client.Flash(Client.ResolveDependency<IGameTiming>().RealTime).Alpha, Is.GreaterThan(0f));
            Assert.That(client.ScreenShake(now, 1f, false, Matrix3x2.Identity), Is.Not.EqualTo(Vector2.Zero));
            Assert.That(FinalViewportTextureShift(), Is.GreaterThan(7f));

            var config = Client.ResolveDependency<IConfigurationManager>();
            config.SetCVar(CCVars.ReducedMotion, true);
            Assert.That(client.ScreenShake(now, 1f, false, Matrix3x2.Identity), Is.EqualTo(Vector2.Zero), "It clears an active Rockhill shake immediately.");
        });

        await RunSeconds(1.25f);
        await Task.Delay(490); // Visual fade uses a monotonic real clock; simulated test ticks do not advance it.
        await Server.WaitAssertion(() => Strike(null));
        await RunTicks(3);
        await Client.WaitAssertion(() =>
        {
            var client = Client.System<DamageOverlaySystem>().RockhillImpact;
            var now = Client.ResolveDependency<IGameTiming>().CurTime;
            Assert.That(client.Flash(Client.ResolveDependency<IGameTiming>().RealTime).Alpha, Is.GreaterThan(0f));
            Assert.That(client.ScreenShake(now, 1f, false, Matrix3x2.Identity), Is.EqualTo(Vector2.Zero));
            Assert.That(FinalViewportTextureShift(), Is.EqualTo(0f).Within(0.002f));
            var config = Client.ResolveDependency<IConfigurationManager>();
            config.SetCVar(CCVars.ReducedMotion, false);
            config.SetCVar(CCVars.ScreenShakeIntensity, 0f);
        });

        await RunSeconds(1.25f);
        await Task.Delay(490); // Visual fade uses a monotonic real clock; simulated test ticks do not advance it.
        await Server.WaitAssertion(() => Strike(null));
        await RunTicks(3);
        await Client.WaitAssertion(() =>
            Assert.That(FinalViewportTextureShift(), Is.InRange(2.5f, 5.2f), "Even zero generic shake keeps a small Rockhill injury kick."));
        await RunSeconds(0.5f);
        await Client.WaitAssertion(() =>
        {
            Assert.That(FinalViewportTextureShift(), Is.EqualTo(0f).Within(0.002f));
            Client.ResolveDependency<IConfigurationManager>().SetCVar(CCVars.ScreenShakeIntensity, 1f);
        });
    }

    [Test]
    public async Task OwnerVisionTracksBloodVolumeWithoutRequiringHeadTraumaOrVitalityLoss()
    {
        await AddAtmosphere();
        await Server.WaitAssertion(() => Server.System<BloodstreamSystem>().TryRegulateBloodLevel(SPlayer, 600, referenceFactor: 0.58f));
        await RunSeconds(0.7f);
        await Client.WaitAssertion(() =>
        {
            var body = CEntMan.GetComponent<RockhillVitalityComponent>(CPlayer);
            Assert.That(body.BloodPercent, Is.InRange(56, 59));
            Assert.That(body.ConcussionVision, Is.Zero);
            Assert.That(body.Health.Float(), Is.EqualTo(100f));
            Assert.That(CEntMan.GetComponent<MobStateComponent>(CPlayer).CurrentState, Is.EqualTo(MobState.Alive));
            var shade = DamageOverlay.BloodVision(body.BloodPercent, false);
            Assert.That(shade.Rim, Is.GreaterThan(0.3f));
            Assert.That(shade.Center, Is.GreaterThan(0.1f).And.LessThan(0.25f));
        });

        await Server.WaitAssertion(() => Server.System<BloodstreamSystem>().TryRegulateBloodLevel(SPlayer, 600, referenceFactor: 0.15f));
        await RunSeconds(0.7f);
        await Client.WaitAssertion(() =>
        {
            var body = CEntMan.GetComponent<RockhillVitalityComponent>(CPlayer);
            Assert.That(body.BloodPercent, Is.InRange(13, 16));
            Assert.That(CEntMan.GetComponent<MobStateComponent>(CPlayer).CurrentState, Is.EqualTo(MobState.Critical));
            Assert.That(DamageOverlay.BloodVision(body.BloodPercent, true).Center, Is.GreaterThan(0.4f));
            Assert.That(DamageOverlay.BloodVision(body.BloodPercent, true).Center, Is.LessThan(1f));
        });

        await Server.WaitAssertion(() => Server.System<BloodstreamSystem>().TryRegulateBloodLevel(SPlayer, 600));
        await RunSeconds(0.7f);
        await Client.WaitAssertion(() =>
        {
            var body = CEntMan.GetComponent<RockhillVitalityComponent>(CPlayer);
            Assert.That(body.BloodPercent, Is.EqualTo(100));
            Assert.That(DamageOverlay.BloodVision(body.BloodPercent, false), Is.EqualTo((0f, 0f)));
        });
    }
}
