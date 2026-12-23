using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.Armor;
using Content.Shared.Body;
using Content.Shared.Humanoid;
using Content.Shared.Inventory;
using Content.Shared.Preferences;
using Content.Shared.Rockhill;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Shared.GameObjects;
using Robust.Shared.Graphics.RSI;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests.Rockhill;

public sealed class RockhillStrawHatTest : InteractionTest
{
    private static readonly EntProtoId StrawHat = "RockhillCivilianStrawHat";
    private const string HatLayer = "rockhill-civilian-strawhat";
    protected override string PlayerPrototype => "MobHuman";

    [TestCase(Sex.Male)]
    [TestCase(Sex.Female)]
    public async Task StrawHatEquipsAndUnequipsWithNativeSprite(Sex sex)
    {
        await Server.WaitAssertion(() =>
        {
            var profile = HumanoidCharacterProfile.DefaultWithSpecies(sex: sex);
            Server.System<SharedVisualBodySystem>().ApplyProfileTo(SPlayer, profile);
            Server.System<HumanoidProfileSystem>().ApplyProfileTo(SPlayer, profile);
        });
        await RunTicks(6);
        await Server.WaitAssertion(() =>
        {
            var coordinates = SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates;
            var hat = SEntMan.SpawnAttachedTo(StrawHat, coordinates);
            var inventory = Server.System<InventorySystem>();
            Assert.That(inventory.TryEquip(SPlayer, hat, "head", silent: true), Is.True);
            Assert.That(SEntMan.HasComponent<ArmorComponent>(hat), Is.False);
        });
        await RunTicks(10);
        await Client.WaitAssertion(() =>
        {
            var sprites = Client.System<SpriteSystem>();
            var state = sprites.LayerGetRsiState(CPlayer, HatLayer, default);
            Assert.That(state.Name, Is.EqualTo("equipped-HELMET"));

            var cache = Client.ResolveDependency<IResourceCache>();
            var rsi = cache.GetResource<RSIResource>($"/Textures/Clothing/Head/Hats/straw_hat_rockhill.rsi").RSI;
            Assert.That(rsi.TryGetState(new RSI.StateId("equipped-HELMET"), out var equippedState), Is.True);
            Assert.That(equippedState!.RsiDirections, Is.EqualTo(RsiDirectionType.Dir4));

            foreach (var variant in new[] { "inhand-left", "inhand-right" })
            {
                Assert.That(rsi.TryGetState(new RSI.StateId(variant), out var stateOut), Is.True);
                Assert.That(stateOut!.RsiDirections, Is.EqualTo(RsiDirectionType.Dir4));
            }
        });

        await Server.WaitAssertion(() =>
        {
            var inventory = Server.System<InventorySystem>();
            Assert.That(inventory.TryUnequip(SPlayer, "head", out var unequippedItem, force: true), Is.True);
            Assert.That(unequippedItem, Is.Not.Null);
        });
        await RunTicks(8);
        await Client.WaitAssertion(() =>
        {
            var sprites = Client.System<SpriteSystem>();
            Assert.That(sprites.LayerMapTryGet((CPlayer, CEntMan.GetComponent<SpriteComponent>(CPlayer)), HatLayer, out _, false), Is.False);
        });
    }
}
