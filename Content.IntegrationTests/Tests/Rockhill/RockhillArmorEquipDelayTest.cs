using System.Linq;
using System.Numerics;
using Content.Client.Inventory;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.Clothing.Components;
using Content.Shared.Inventory;
using Content.Shared.Rockhill;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests.Rockhill;

public sealed class RockhillArmorEquipDelayTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    [Test]
    public async Task HudEquipAndRemoveHalfPlateWaitThreeSeconds()
    {
        await AddAtmosphere();
        await SetSpeed(10);
        var armor = await PlaceInHands("RockhillArmorHalfPlate");
        var inventory = Server.System<InventorySystem>();

        await Client.WaitPost(() => Client.System<ClientInventorySystem>().UIInventoryActivate("outerClothing"));
        await RunSeconds(0.25f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(inventory.TryGetSlotEntity(SPlayer, "outerClothing", out _), Is.False);
            Assert.That(HandSys.IsHolding(SPlayer, ToServer(armor)), Is.True);
            Assert.That(ActiveDoAfters.Single().Args.Delay.TotalSeconds, Is.EqualTo(3).Within(0.001));
        });
        await RunSeconds(2.0f);
        await Server.WaitAssertion(() => Assert.That(inventory.TryGetSlotEntity(SPlayer, "outerClothing", out _), Is.False));
        await RunSeconds(1.0f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(inventory.TryGetSlotEntity(SPlayer, "outerClothing", out var equipped), Is.True);
            Assert.That(equipped, Is.EqualTo(ToServer(armor)));
        });

        await Client.WaitPost(() => Client.System<ClientInventorySystem>().UIInventoryActivate("outerClothing"));
        await RunSeconds(0.25f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(inventory.TryGetSlotEntity(SPlayer, "outerClothing", out _), Is.True);
            Assert.That(ActiveDoAfters.Single().Args.Delay.TotalSeconds, Is.EqualTo(3).Within(0.001));
        });
        await RunSeconds(2.0f);
        await Server.WaitAssertion(() => Assert.That(inventory.TryGetSlotEntity(SPlayer, "outerClothing", out _), Is.True));
        await RunSeconds(1.0f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(inventory.TryGetSlotEntity(SPlayer, "outerClothing", out _), Is.False);
            Assert.That(HandSys.IsHolding(SPlayer, ToServer(armor)), Is.True);
        });
    }

    [TestCase("RockhillArmorHalfPlate", "outerClothing", 20, 4d, 2d)]
    [TestCase("RockhillNasalHelmet", "head", 10, 0.1d, 0.1d)]
    public async Task QuickEquipHonorsSpeedAndNativeMinimum(string prototype, string slot, int speed, double nominalSeconds, double actualSeconds)
    {
        await AddAtmosphere();
        await SetSpeed(speed);
        var held = await PlaceInHands(prototype);
        var inventory = Server.System<InventorySystem>();

        await Server.WaitAssertion(() =>
        {
            var clothing = SEntMan.GetComponent<ClothingComponent>(ToServer(held));
            Assert.That(clothing.EquipDelay.TotalSeconds, Is.EqualTo(nominalSeconds).Within(0.001));
            Assert.That(clothing.UnequipDelay.TotalSeconds, Is.EqualTo(nominalSeconds).Within(0.001));
            HandSys.TryUseItemInHand(SPlayer);
            Assert.That(inventory.TryGetSlotEntity(SPlayer, slot, out _), Is.False);
            Assert.That(ActiveDoAfters.Single().Args.Delay.TotalSeconds, Is.EqualTo(actualSeconds).Within(0.001));
        });
        await RunSeconds((float) actualSeconds + 0.25f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(inventory.TryGetSlotEntity(SPlayer, slot, out var equipped), Is.True);
            Assert.That(equipped, Is.EqualTo(ToServer(held)));
            Assert.That(inventory.TryUnequip(SPlayer, slot, checkDoafter: true), Is.False);
            Assert.That(inventory.TryGetSlotEntity(SPlayer, slot, out _), Is.True);
            Assert.That(ActiveDoAfters.Single().Args.Delay.TotalSeconds, Is.EqualTo(actualSeconds).Within(0.001));
        });
        await RunSeconds((float) actualSeconds + 0.25f);
        await Server.WaitAssertion(() => Assert.That(inventory.TryGetSlotEntity(SPlayer, slot, out _), Is.False));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task MovingOrDroppingCancelsHalfPlateEquip(bool drop)
    {
        await AddAtmosphere();
        await SetSpeed(10);
        var held = await PlaceInHands("RockhillArmorHalfPlate");
        var inventory = Server.System<InventorySystem>();
        await Server.WaitAssertion(() =>
        {
            HandSys.TryUseItemInHand(SPlayer);
            Assert.That(ActiveDoAfters.Count(), Is.EqualTo(1));
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            if (drop)
                Assert.That(HandSys.TryDrop(SPlayer, ToServer(held)), Is.True);
            else
            {
                var origin = SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates;
                Server.System<SharedTransformSystem>().SetCoordinates(SPlayer, origin.Offset(new Vector2(1f, 0)));
            }
        });
        await RunSeconds(3.2f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(inventory.TryGetSlotEntity(SPlayer, "outerClothing", out _), Is.False);
            Assert.That(ActiveDoAfters.Count(), Is.Zero);
            Assert.That(HandSys.IsHolding(SPlayer, ToServer(held)), Is.EqualTo(!drop));
        });
    }

    private Task SetSpeed(int speed) => Server.WaitAssertion(() =>
    {
        var stats = SEntMan.GetComponent<RockhillCharacterStatsComponent>(SPlayer);
        stats.Speed = speed;
        SEntMan.Dirty(SPlayer, stats);
        Assert.That(stats.EffectiveSpeed, Is.EqualTo(speed));
    });
}
