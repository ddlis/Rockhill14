using System.Linq;
using Content.Client.Inventory;
using Content.IntegrationTests.Tests.Interaction;
using Content.Client.UserInterface.Systems.Rockhill;
using Content.Shared.Hands.Components;
using Robust.Client.UserInterface.Controls;
using Content.Shared.Hands.EntitySystems;
using Robust.Client.GameObjects;
using Content.Shared.Inventory;
using Content.Shared.Storage;
using Content.Shared.Rockhill;
using Robust.Shared.GameObjects;
using Robust.Shared.Containers;

namespace Content.IntegrationTests.Tests.Rockhill;

public sealed class RockhillAdventurerBackpackTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    [Test]
    public async Task BackpackOpensStoresItemsAndEquips()
    {
        await SpawnTarget("RockhillAdventurerBackpack");
        var backpack = STarget!.Value;
        await Server.WaitAssertion(() => AssertAppearance(backpack, false));
        await Activate();
        Assert.That(IsUiOpen(StorageComponent.StorageUiKey.Key), Is.True);

        var pen = ToServer(await PlaceInHands("Pen"));
        await Interact();
        await Server.WaitAssertion(() =>
        {
            var containers = Server.System<SharedContainerSystem>();
            Assert.That(containers.TryGetContainingContainer((pen, null), out var storage));
            Assert.That(storage!.Owner, Is.EqualTo(backpack));
            Assert.That(Server.System<InventorySystem>().TryEquip(SPlayer, backpack, "back", silent: true));
            AssertAppearance(backpack, true);
        });
        await RunTicks(5);
        await Client.WaitAssertion(() =>
        {
            using var rail = new RockhillRail();
            rail.RefreshStableEquipmentIcons(CPlayer);
            // XAML namescopes do not include children created dynamically by the rail.
            var view = rail.FindControl<GridContainer>("Equipment").Children
                .SelectMany(cell => cell.Children)
                .OfType<TextureRect>()
                .Single(control => control.Name == "BackItemIcon");
            var bag = CTarget!.Value;
            Assert.That(view.Visible, Is.True);
            Assert.That(view.Texture, Is.SameAs(Client.System<SpriteSystem>().GetIcon(CEntMan.GetComponent<IconComponent>(bag))));
        });
    }

    [Test]
    public async Task PredictedDropUsesSmallSpriteBeforeServerUpdate()
    {
        var netBag = await PlaceInHands("RockhillAdventurerBackpack");
        await RunTicks(5);
        await Client.WaitAssertion(() =>
        {
            var bag = ToClient(netBag);
            var sprites = Client.System<SpriteSystem>();
            Assert.That(sprites.LayerGetRsiState(bag, RockhillBackpackVisuals.Bag, default).Name, Is.EqualTo("icon"));

            // No frame or server ack between TryDrop and checking the visual layer.
            Assert.That(Client.System<SharedHandsSystem>().TryDrop(CPlayer, bag), Is.True);
            Assert.That(Client.System<SharedContainerSystem>().IsEntityInContainer(bag), Is.False);
            Assert.That(sprites.LayerGetRsiState(bag, RockhillBackpackVisuals.Bag, default).Name, Is.EqualTo("ground"));
        });

        await Server.WaitAssertion(() =>
            Assert.That(HandSys.TryDrop(SPlayer, ToServer(netBag)), Is.True));
        await RunTicks(5);
        await Client.WaitAssertion(() =>
            Assert.That(Client.System<SpriteSystem>().LayerGetRsiState(ToClient(netBag),
                RockhillBackpackVisuals.Bag, default).Name, Is.EqualTo("ground")));
    }

    [Test]
    public async Task PredictedPickupUsesStableRightHandIconImmediately()
    {
        await SpawnTarget("RockhillAdventurerBackpack");
        await Client.WaitAssertion(() =>
        {
            var bag = CTarget!.Value;
            var hands = Client.System<SharedHandsSystem>();
            var sprites = Client.System<SpriteSystem>();
            var rightHand = hands.EnumerateHands(CPlayer)
                .Single(id => hands.TryGetHand(CPlayer, id, out var hand) && hand.Value.Location == HandLocation.Right);
            using var rail = new RockhillRail();
            var view = rail.FindControl<LayoutContainer>("Modes").Children
                .Single(control => control.Name == "Hand_r").Children
                .OfType<TextureRect>()
                .Single(control => control.Name == "HandItemIcon_r");
            rail.RefreshHands(CPlayer);
            Assert.That(view.Visible, Is.False);
            Assert.That(sprites.LayerGetRsiState(bag, RockhillBackpackVisuals.Bag, default).Name, Is.EqualTo("ground"));
            Assert.That(hands.TryPickup(CPlayer, bag, rightHand, animate: false), Is.True);

            // Force the stale world art to prove the first HUD update does not sample it.
            // No frame or server response has occurred since pickup.
            sprites.LayerSetRsiState((bag, CEntMan.GetComponent<SpriteComponent>(bag)), RockhillBackpackVisuals.Bag, "ground");
            rail.RefreshHands(CPlayer);
            Assert.That(view.Visible, Is.True);
            Assert.That(view.Texture, Is.SameAs(sprites.GetIcon(CEntMan.GetComponent<IconComponent>(bag))));
            Assert.That(hands.TryDrop(CPlayer, bag), Is.True);
            rail.RefreshHands(CPlayer);
            Assert.That(view.Visible, Is.False);
        });
    }

    [TestCase("RockhillCivilianTunicTrousers", "jumpsuit", "JumpsuitItemIcon",
        "RockhillCivilianShortboots", "shoes", "ShoesItemIcon")]
    [TestCase("RockhillArmorHalfPlate", "outerClothing", "OuterClothingItemIcon",
        "RockhillNasalHelmet", "head", "HeadItemIcon")]
    public async Task EquipmentSlotsDisplayStableIconsAndClearWhenRemoved(string outfitPrototype, string outfitSlot, string outfitIconName,
        string bootsPrototype, string bootsSlot, string bootsIconName)
    {
        RockhillRail rail = null!;
        TextureRect outfitIcon = null!;
        TextureRect bootsIcon = null!;
        await Client.WaitAssertion(() =>
        {
            rail = new RockhillRail();
            var icons = rail.FindControl<GridContainer>("Equipment").Children.Concat(rail.FindControl<BoxContainer>("EquipmentBottom").Children)
                .SelectMany(cell => cell.Children)
                .OfType<TextureRect>()
                .ToArray();
            outfitIcon = icons.Single(control => control.Name == outfitIconName);
            bootsIcon = icons.Single(control => control.Name == bootsIconName);
            rail.RefreshStableEquipmentIcons(CPlayer);
            Assert.That(outfitIcon.Visible, Is.False);
            Assert.That(bootsIcon.Visible, Is.False);
        });

        try
        {
            await Server.WaitAssertion(() =>
            {
                var coordinates = SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates;
                var outfit = SEntMan.SpawnAttachedTo(outfitPrototype, coordinates);
                var boots = SEntMan.SpawnAttachedTo(bootsPrototype, coordinates);
                var inventory = Server.System<InventorySystem>();
                Assert.That(inventory.TryEquip(SPlayer, outfit, outfitSlot, silent: true), Is.True);
                Assert.That(inventory.TryEquip(SPlayer, boots, bootsSlot, silent: true), Is.True);
            });
            await RunTicks(10);
            await Client.WaitAssertion(() =>
            {
                var inventory = Client.System<ClientInventorySystem>();
                var sprites = Client.System<SpriteSystem>();
                Assert.That(inventory.TryGetSlotEntity(CPlayer, outfitSlot, out var outfit), Is.True);
                Assert.That(inventory.TryGetSlotEntity(CPlayer, bootsSlot, out var boots), Is.True);
                rail.RefreshStableEquipmentIcons(CPlayer);
                Assert.That(outfitIcon.Visible, Is.True);
                Assert.That(bootsIcon.Visible, Is.True);
                Assert.That(outfitIcon.Texture, Is.SameAs(sprites.GetIcon(CEntMan.GetComponent<IconComponent>(outfit.Value))));
                Assert.That(bootsIcon.Texture, Is.SameAs(sprites.GetIcon(CEntMan.GetComponent<IconComponent>(boots.Value))));
            });

            await Server.WaitAssertion(() =>
            {
                var inventory = Server.System<InventorySystem>();
                Assert.That(inventory.TryUnequip(SPlayer, outfitSlot, out _, force: true), Is.True);
                Assert.That(inventory.TryUnequip(SPlayer, bootsSlot, out _, force: true), Is.True);
            });
            await RunTicks(8);
            await Client.WaitAssertion(() =>
            {
                rail.RefreshStableEquipmentIcons(CPlayer);
                Assert.That(outfitIcon.Visible, Is.False);
                Assert.That(bootsIcon.Visible, Is.False);
                Assert.That(outfitIcon.Texture, Is.Null);
                Assert.That(bootsIcon.Texture, Is.Null);
            });
        }
        finally
        {
            await Client.WaitAssertion(() => rail.Dispose());
        }
    }

    private void AssertAppearance(EntityUid backpack, bool expected)
    {
        var appearance = Server.System<SharedAppearanceSystem>();
        Assert.That(appearance.TryGetData<bool>(backpack, RockhillBackpackVisuals.InContainer, out var contained), Is.True);
        Assert.That(contained, Is.EqualTo(expected));
    }
}
