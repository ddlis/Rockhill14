using System;
using System.Numerics;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server.Rockhill;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Rockhill;
using Content.Shared.Standing;
using Content.Shared.Stunnable;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Maths;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests.Rockhill;

public sealed class RockhillCrawlSpeedTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";
    private RockhillVitalityComponent Body => SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
    private MovementSpeedModifierComponent Speed => SEntMan.GetComponent<MovementSpeedModifierComponent>(SPlayer);

    [Test]
    public void NativeDelayMathKeepsProneStateAndLimbPenaltiesSeparate()
    {
        Assert.That(RockhillVitalitySystem.NativeCrawlSpeed(10, 0, 0, 2, 0, false), Is.EqualTo(10f / 10.2f).Within(0.0001f));
        Assert.That(RockhillVitalitySystem.NativeCrawlSpeed(10, 0, 0, 2, 0, true), Is.EqualTo(10f / 11.2f).Within(0.0001f));
        Assert.That(RockhillVitalitySystem.NativeCrawlSpeed(10, 0, 1, 2, 0, false), Is.EqualTo(10f / 13.2f).Within(0.0001f));
        Assert.That(RockhillVitalitySystem.NativeCrawlSpeed(10, 0, 2, 2, 0, false), Is.EqualTo(10f / 16.2f).Within(0.0001f));
        Assert.That(RockhillVitalitySystem.NativeCrawlSpeed(10, 0, 2, 1, 0, false), Is.EqualTo(10f / 19.2f).Within(0.0001f));
        Assert.That(RockhillVitalitySystem.NativeCrawlSpeed(10, 0, 2, 2, 2, false), Is.EqualTo(10f / 20.2f).Within(0.0001f));
        Assert.That(RockhillVitalitySystem.NativeCrawlSpeed(15, 3, 0, 2, 0, false), Is.EqualTo(10f / 9.6f).Within(0.0001f));
    }

    [Test]
    public async Task MovementProfileUsesOneProneRateAndPreservesStandingAndVanilla()
    {
        await AddAtmosphere();
        await AddGravity(MapData.MapUid);
        await AddGravity();
        await Server.WaitAssertion(() =>
        {
            var standing = Server.System<StandingStateSystem>();
            var speedSystem = Server.System<MovementSpeedModifierSystem>();
            var stun = Server.System<SharedStunSystem>();
            Assert.That(Speed.CurrentWalkSpeed, Is.EqualTo(2.5f));
            Assert.That(Speed.CurrentSprintSpeed, Is.EqualTo(3.125f));
            Apply(RockhillHitZone.LeftLeg, "Heat", 90);
            Assert.That(Speed.CurrentWalkSpeed, Is.EqualTo(2.5f * 0.75f).Within(0.0001f));
            Assert.That(Speed.CurrentSprintSpeed, Is.EqualTo(3.125f * 0.65f).Within(0.0001f));
            Apply(RockhillHitZone.LeftLeg, "Heat", -90);

            Assert.That(stun.TryRockhillRest(SPlayer), Is.True);
            Assert.That(standing.IsDown(SPlayer), Is.True);
            CheckCrawl(10f / 10.2f);
            Body.SoftCritical = true;
            speedSystem.RefreshMovementSpeedModifiers(SPlayer);
            CheckCrawl(10f / 11.2f);
            Body.SoftCritical = false;
            speedSystem.RefreshMovementSpeedModifiers(SPlayer);
            CheckCrawl(10f / 10.2f);

            Apply(RockhillHitZone.LeftLeg, "Heat", 100);
            CheckCrawl(10f / 13.2f);
            Apply(RockhillHitZone.RightLeg, "Cold", 100);
            CheckCrawl(10f / 16.2f);
            Apply(RockhillHitZone.RightArm, "Shock", 100);
            CheckCrawl(10f / 19.2f);
            Assert.That(Body.NoWorkingLimbs, Is.False);

            var now = Server.ResolveDependency<IGameTiming>().CurTime;
            Body.BoneInjuries[RockhillHitZone.LeftLeg] = new(0, default, 40f, "Blunt", now + TimeSpan.FromSeconds(20));

            var dwarf = SEntMan.SpawnAttachedTo("MobDwarf", SEntMan.GetCoordinates(TargetCoords));
            var vanilla = SEntMan.GetComponent<MovementSpeedModifierComponent>(dwarf);
            Assert.That(SEntMan.HasComponent<RockhillVitalityComponent>(dwarf), Is.False);
            var oldWalk = vanilla.CurrentWalkSpeed;
            Assert.That(stun.TryKnockdown(dwarf, TimeSpan.FromSeconds(3), autoStand: false, drop: false), Is.True);
            Assert.That(vanilla.CurrentWalkSpeed, Is.EqualTo(oldWalk * 0.4f).Within(0.0001f));
        });
        await RunTicks(4);
        await Server.WaitAssertion(() => CheckCrawl(10f / 21.2f));
    }

    [Test]
    public async Task VoluntaryCrawlMovesWithoutSprintDistanceCost()
    {
        await AddAtmosphere();
        await AddGravity(MapData.MapUid);
        await AddGravity();
        var start = Vector2.Zero;
        var energy = 0f;
        var stamina = 0f;
        await Server.WaitAssertion(() =>
        {
            Assert.That(Server.System<SharedStunSystem>().TryRockhillRest(SPlayer), Is.True);
            var pools = SEntMan.GetComponent<RockhillSprintComponent>(SPlayer);
            // Simulate a stale held sprint input; neither speed nor resources should change.
            pools.Active = true;
            Server.System<MovementSpeedModifierSystem>().RefreshMovementSpeedModifiers(SPlayer);
            CheckCrawl(10f / 10.2f);
            stamina = pools.Current;
            energy = pools.Energy;
            start = SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates.Position;
        });
        await Move(DirectionFlag.West, 0.8f);
        await Server.WaitAssertion(() =>
        {
            var pools = SEntMan.GetComponent<RockhillSprintComponent>(SPlayer);
            Assert.That(Vector2.Distance(SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates.Position, start), Is.GreaterThan(0.08f));
            Assert.That(pools.Current, Is.GreaterThanOrEqualTo(stamina));
            Assert.That(pools.Energy, Is.GreaterThanOrEqualTo(energy));
        });
    }

    [Test]
    public async Task ClientRefreshRetainsServerInjurySpeedsAndContinuousMotion()
    {
        await AddAtmosphere();
        await AddGravity(MapData.MapUid);
        await AddGravity();
        await Server.WaitAssertion(() => Apply(RockhillHitZone.LeftLeg, "Heat", 90));
        await CheckPredictedMotion(2.5f * 0.75f, 3.125f * 0.65f);
        await Server.WaitAssertion(() =>
        {
            Apply(RockhillHitZone.LeftLeg, "Heat", 10);
            Assert.That(Server.System<SharedStunSystem>().TryRockhillRest(SPlayer), Is.True);
            CheckCrawl(10f / 13.2f);
        });
        await CheckPredictedMotion(10f / 13.2f, 10f / 13.2f);
    }

    private async Task CheckPredictedMotion(float walk, float sprint)
    {
        await RunTicks(8);

        void RefreshAndCheckClient()
        {
            var speed = CEntMan.GetComponent<MovementSpeedModifierComponent>(CPlayer);
            Assert.That(speed.CurrentSprintSpeed, Is.EqualTo(sprint).Within(0.0001f));
            Client.System<MovementSpeedModifierSystem>().RefreshMovementSpeedModifiers(CPlayer);
            Assert.That(speed.CurrentSprintSpeed, Is.EqualTo(sprint).Within(0.0001f));
            Assert.That(speed.CurrentWalkSpeed, Is.EqualTo(walk).Within(0.0001f));
        }

        await Client.WaitAssertion(RefreshAndCheckClient);
        await SetMovementKey(DirectionFlag.West, BoundKeyState.Down);
        await RunSeconds(0.4f);
        var sx = 0f;
        var cx = 0f;
        await Server.WaitAssertion(() => sx = SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates.Position.X);
        await Client.WaitAssertion(() => cx = CEntMan.GetComponent<TransformComponent>(CPlayer).Coordinates.Position.X);
        for (var i = 0; i < 3; i++)
        {
            await Client.WaitAssertion(RefreshAndCheckClient);
            await RunSeconds(0.2f);
            var ds = 0f;
            await Server.WaitAssertion(() =>
            {
                var next = SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates.Position.X;
                ds = sx - next;
                Assert.That(ds, Is.GreaterThan(0.02f));
                sx = next;
            });
            await Client.WaitAssertion(() =>
            {
                var next = CEntMan.GetComponent<TransformComponent>(CPlayer).Coordinates.Position.X;
                Assert.That(cx - next, Is.EqualTo(ds).Within(0.07f));
                cx = next;
            });
        }

        await SetMovementKey(DirectionFlag.West, BoundKeyState.Up);
        await RunSeconds(1f);
        await Server.WaitAssertion(() => sx = SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates.Position.X);
        await Client.WaitAssertion(() => cx = CEntMan.GetComponent<TransformComponent>(CPlayer).Coordinates.Position.X);
        await RunSeconds(0.2f);
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates.Position.X, Is.EqualTo(sx).Within(0.01f)));
        await Client.WaitAssertion(() =>
            Assert.That(CEntMan.GetComponent<TransformComponent>(CPlayer).Coordinates.Position.X, Is.EqualTo(cx).Within(0.01f)));
    }

    private void CheckCrawl(float expected)
    {
        Assert.That(Speed.CurrentWalkSpeed, Is.EqualTo(expected).Within(0.0001f));
        Assert.That(Speed.CurrentSprintSpeed, Is.EqualTo(expected).Within(0.0001f));
    }

    private void Apply(RockhillHitZone zone, string damage, int amount)
    {
        Body.ScopedMeleeZone = zone;
        try
        {
            Server.System<DamageableSystem>().ChangeDamage(SPlayer,
                new DamageSpecifier { DamageDict = { [damage] = FixedPoint2.New(amount) } },
                ignoreResistances: true, ignoreGlobalModifiers: true);
        }
        finally
        {
            Body.ScopedMeleeZone = null;
        }
    }
}
