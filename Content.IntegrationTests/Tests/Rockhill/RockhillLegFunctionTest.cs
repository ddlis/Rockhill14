using System;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.ActionBlocker;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Input;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Rockhill;
using Content.Shared.Standing;
using Content.Shared.Stunnable;
using Robust.Shared.GameObjects;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests.Rockhill;

public sealed class RockhillLegFunctionTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";
    private RockhillVitalityComponent Body => SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);

    [Test]
    public async Task RawFootAndLegDamageShareAThresholdAndCaneWorksUntilDropped()
    {
        await AddAtmosphere();
        await AddGravity(MapData.MapUid);
        await AddGravity();
        await Server.WaitAssertion(() =>
        {
            Apply(RockhillHitZone.LeftLeg, "Blunt", 50);
            Apply(RockhillHitZone.LeftFoot, "Heat", 49);
            Assert.That(Body.BoneCrawl, Is.False, "99 damage on that side is still functional.");
            Apply(RockhillHitZone.LeftFoot, "Heat", 1);
            Assert.That(Body.LocalDamage.ContainsKey(RockhillHitZone.LeftFoot), Is.False);
            Assert.That(Body.LocalDamage.ContainsKey(RockhillHitZone.LeftLeg), Is.True);
            Assert.That(Body.ImpairedLeg && Body.BoneCrawl, Is.True, "Exactly 100 is disabled without a fracture.");
            Assert.That(Body.HasFracture(RockhillHitZone.LeftLeg), Is.False);
            Assert.That(Body.HasFracture(RockhillHitZone.RightLeg), Is.False);
            Assert.That(SEntMan.GetComponent<MobStateComponent>(SPlayer).CurrentState, Is.EqualTo(MobState.Alive));
            Assert.That(Server.System<StandingStateSystem>().IsDown(SPlayer), Is.True);
        });

        var cane = await PlaceInHands("Cane");
        await RunTicks(8);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Body.ImpairedLeg, Is.True);
            Assert.That(Body.BoneCrawl, Is.False);
            Assert.That(Server.System<StandingStateSystem>().IsDown(SPlayer), Is.True, "Cane enables standing, not automatic standing.");
        });
        await PressKey(ContentKeyFunctions.ToggleKnockdown);
        await RunSeconds(2.2f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Server.System<StandingStateSystem>().IsDown(SPlayer), Is.False);
            Assert.That(HandSys.TryDrop(SPlayer, ToServer(cane)), Is.True);
        });
        await RunTicks(8);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Body.BoneCrawl, Is.True);
            Assert.That(Server.System<StandingStateSystem>().IsDown(SPlayer), Is.True);
            Apply(RockhillHitZone.LeftLeg, "Heat", -1);
            Assert.That(Body.ImpairedLeg || Body.BoneCrawl, Is.False);
            Assert.That(Server.System<StandingStateSystem>().IsDown(SPlayer), Is.True, "Treatment restores ability, not posture.");
        });
    }

    [Test]
    public async Task BothLegsAndArmsUseOneCrawlRouteAndOtherWoundsRemainAfterTreatment()
    {
        await AddAtmosphere();
        await AddGravity(MapData.MapUid);
        await AddGravity();
        var cane = await PlaceInHands("Cane");
        await Server.WaitAssertion(() =>
        {
            var blocker = Server.System<ActionBlockerSystem>();
            Apply(RockhillHitZone.LeftLeg, "Heat", 100);
            Apply(RockhillHitZone.RightFoot, "Shock", 100);
            Assert.That(Body.BoneCrawl, Is.True, "A cane cannot support both failed legs.");
            Assert.That(Body.NoWorkingLimbs, Is.False);
            Assert.That(blocker.CanMove(SPlayer), Is.True, "Working hands still allow crawling.");

            Apply(RockhillHitZone.LeftArm, "Cold", 100);
            Apply(RockhillHitZone.RightHand, "Caustic", 100);
            Assert.That(Body.NoWorkingLimbs, Is.True);
            Assert.That(blocker.CanMove(SPlayer), Is.False);

            var now = Server.ResolveDependency<IGameTiming>().CurTime;
            Body.BoneInjuries[RockhillHitZone.LeftLeg] = new(0f, default, 40f, "Blunt", now + TimeSpan.FromSeconds(20));
            Apply(RockhillHitZone.LeftLeg, "Heat", -100);
            Assert.That(Body.NoWorkingLimbs, Is.True, "Restoring tissue cannot bypass a live dislocation.");
            Apply(RockhillHitZone.RightArm, "Caustic", -1);
            Assert.That(Body.NoWorkingLimbs, Is.False);
            Assert.That(Body.BoneCrawl, Is.True);
            Assert.That(blocker.CanMove(SPlayer), Is.True);
        });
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
