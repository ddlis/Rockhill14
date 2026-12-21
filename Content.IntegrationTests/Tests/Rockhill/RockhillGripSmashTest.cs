using System.Numerics;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server.Rockhill;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Rockhill;
using Content.Shared.Standing;
using Robust.Shared.Audio.Components;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests.Rockhill;

public sealed class RockhillGripSmashTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    [TestCase(8, 9.6f)]
    [TestCase(10, 12f)]
    [TestCase(12, 19.2f)]
    public void LimbSmashUsesNativePunchFormulaWithoutChangingOtherAttacks(int strength, float expected)
    {
        Assert.That(RockhillGrappleSystem.LimbSmashDamage(strength), Is.EqualTo(expected).Within(0.001f));
    }

    [Test]
    public async Task OpenFloorRequiresDownedVictimAndWallRequiresUprightVictim()
    {
        await AddAtmosphere();
        await SpawnTarget("MobHuman");
        await SetTile(Plating, TargetCoords, MapData.Grid);
        var floor = SEntMan.GetCoordinates(TargetCoords);
        var wallCoords = floor.Offset(new Vector2(0f, 1f));
        await SetTile(Plating, SEntMan.GetNetCoordinates(wallCoords), MapData.Grid);
        var wall = EntityUid.Invalid;
        var item = EntityUid.Invalid;
        await Server.WaitAssertion(() =>
        {
            wall = SEntMan.SpawnAtPosition("WallSolid", wallCoords);
            var hands = Server.System<SharedHandsSystem>();
            Assert.That(hands.TryGetHand(SPlayer, hands.GetActiveHand(SPlayer), out var hand), Is.True);
            SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer).Aim = RockhillHitZone.LeftHand;
            Assert.That(Server.System<RockhillGrappleSystem>().TryGrab(SPlayer, STarget!.Value, hand!.Value.Location), Is.True);
            item = hands.GetActiveItem(SPlayer)!.Value;
        });

        await RunSeconds(1.6f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Server.System<RockhillGrappleSystem>().TryUpgrade(SPlayer, item, noise: 0, roll: 0f), Is.True);
            Assert.That(Server.System<RockhillHandIntentSystem>().TrySelectGripMode(SPlayer, item, RockhillGripAction.Smash), Is.True);
        });

        await RunSeconds(1.6f);
        await Server.WaitAssertion(() =>
        {
            var victim = STarget!.Value;
            var damage = Server.System<DamageableSystem>();
            var transform = Server.System<SharedTransformSystem>();
            var interaction = Server.System<SharedInteractionSystem>();
            var before = transform.GetMapCoordinates(victim);
            interaction.UserInteraction(SPlayer, floor, null);
            Assert.That(damage.GetAllDamage(victim).GetTotal(), Is.EqualTo(FixedPoint2.Zero), "An upright target cannot be smashed onto the floor.");
            Assert.That(transform.GetMapCoordinates(victim), Is.EqualTo(before));
            Assert.That(SmashAudioCount(), Is.Zero);
            var wallDamage = damage.GetAllDamage(wall).GetTotal();
            interaction.UserInteraction(SPlayer, SEntMan.GetComponent<TransformComponent>(wall).Coordinates, wall);
            Assert.That(damage.GetAllDamage(victim).GetTotal(), Is.EqualTo(FixedPoint2.New(12)));
            Assert.That(damage.GetAllDamage(wall).GetTotal(), Is.EqualTo(wallDamage));
            Assert.That(SmashAudioCount(), Is.EqualTo(1));
            Assert.That(transform.GetMapCoordinates(victim), Is.EqualTo(before), "The action must not move the body.");
            Assert.That(Server.System<StandingStateSystem>().Down(victim, playSound: false, dropHeldItems: false, force: true), Is.True);
        });

        await RunSeconds(1.6f);
        await Server.WaitAssertion(() =>
        {
            var victim = STarget!.Value;
            var body = SEntMan.GetComponent<RockhillVitalityComponent>(victim);
            var damage = Server.System<DamageableSystem>();
            var interaction = Server.System<SharedInteractionSystem>();
            var beforeSound = SmashAudioCount();
            interaction.UserInteraction(SPlayer, SEntMan.GetComponent<TransformComponent>(wall).Coordinates, wall);
            Assert.That(damage.GetAllDamage(victim).GetTotal(), Is.EqualTo(FixedPoint2.New(12)), "A prone target cannot be smashed into a wall.");
            Assert.That(SmashAudioCount(), Is.EqualTo(beforeSound));
            interaction.UserInteraction(SPlayer, floor, null);
            Assert.That(damage.GetAllDamage(victim).GetTotal(), Is.EqualTo(FixedPoint2.New(24)));
            Assert.That(SmashAudioCount(), Is.EqualTo(beforeSound + 1));
            Assert.That(body.LocalDamage[RockhillHitZone.LeftArm].DamageDict["Blunt"], Is.EqualTo(FixedPoint2.New(24)));
            Assert.That(body.LocalDamage.ContainsKey(RockhillHitZone.LeftHand), Is.False);
        });
    }

    private int SmashAudioCount()
    {
        var query = SEntMan.EntityQueryEnumerator<AudioComponent>();
        var count = 0;
        while (query.MoveNext(out var uid, out _))
        {
            if (SEntMan.GetComponent<MetaDataComponent>(uid).EntityName.StartsWith("Audio (/Audio/Rockhill/grip-limb-smash-", StringComparison.Ordinal))
                count++;
        }
        return count;
    }
}
