using Content.Client.Lobby.UI.ProfileEditorControls;
using Content.Client.Rockhill;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.Armor;
using Content.Shared.Body;
using Content.Shared.Humanoid;
using Content.Shared.Inventory;
using Content.Shared.Medical.SuitSensors;
using Content.Shared.Preferences;
using Content.Shared.Rockhill;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Shared.Configuration;
using Robust.Shared.Enums;
using Robust.Shared.GameObjects;
using Robust.Shared.Graphics.RSI;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests.Rockhill;

public sealed class RockhillCivilianAttireTest : InteractionTest
{
    private static readonly EntProtoId Outfit = "RockhillCivilianTunicTrousers";
    private static readonly EntProtoId Boots = "RockhillCivilianShortboots";
    private const string OutfitLayer = "rockhill-civilian-outfit";
    private const string BootsLayer = "rockhill-civilian-boots";
    protected override string PlayerPrototype => "MobHuman";

    [TestCase(Sex.Male)]
    [TestCase(Sex.Female)]
    public async Task ActualWearersReceiveBothNativeLayersAndCanRemoveThem(Sex sex)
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
            var coords = SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates;
            var outfit = SEntMan.SpawnAttachedTo(Outfit, coords);
            var boots = SEntMan.SpawnAttachedTo(Boots, coords);
            var inventory = SEntMan.System<InventorySystem>();
            Assert.That(inventory.TryEquip(SPlayer, outfit, "jumpsuit", silent: true), Is.True);
            Assert.That(inventory.TryEquip(SPlayer, boots, "shoes", silent: true), Is.True);
            Assert.That(SEntMan.HasComponent<SuitSensorComponent>(outfit), Is.False);
            Assert.That(SEntMan.HasComponent<ArmorComponent>(outfit), Is.False);
            Assert.That(SEntMan.HasComponent<ArmorComponent>(boots), Is.False);
        });
        await RunTicks(10);
        await Client.WaitAssertion(() => AssertWorn(CPlayer, sex));

        await Server.WaitAssertion(() =>
        {
            var inventory = SEntMan.System<InventorySystem>();
            Assert.That(inventory.TryUnequip(SPlayer, "jumpsuit", out _, force: true), Is.True);
            Assert.That(inventory.TryUnequip(SPlayer, "shoes", out _, force: true), Is.True);
        });
        await RunTicks(8);
        await Client.WaitAssertion(() =>
        {
            var sprites = Client.System<SpriteSystem>();
            var sprite = CEntMan.GetComponent<SpriteComponent>(CPlayer);
            Assert.That(sprites.LayerMapTryGet((CPlayer, sprite), OutfitLayer, out _, false), Is.False);
            Assert.That(sprites.LayerMapTryGet((CPlayer, sprite), BootsLayer, out _, false), Is.False);
        });
    }

    [Test]
    public async Task MedievalPreviewUsesTheNativeFemaleWornSprite()
    {
        var config = Server.ResolveDependency<IConfigurationManager>();
        var oldMode = false;
        await Server.WaitPost(() =>
        {
            oldMode = config.GetCVar(RockhillGameplayCVars.MedievalMode);
            config.SetCVar(RockhillGameplayCVars.MedievalMode, true);
        });
        try
        {
            await RunTicks(8);
            await Client.WaitAssertion(() =>
            {
                using var preview = new ProfilePreviewSpriteView();
                var profile = HumanoidCharacterProfile.DefaultWithSpecies(sex: Sex.Female);
                preview.LoadPreview(profile, showClothes: true);
                AssertWorn(preview.PreviewDummy, Sex.Female);
                preview.ClearPreview();

                var cache = Client.ResolveDependency<IResourceCache>();
                foreach (var name in new[] { "tunic-trousers", "shortboots" })
                {
                    var rsi = cache.GetResource<RSIResource>($"/Textures/Rockhill/Clothing/Civilian/{name}.rsi").RSI;
                    foreach (var variant in new[] { RockhillNativeClothingSystem.MaleState, RockhillNativeClothingSystem.FemaleState })
                    {
                        Assert.That(rsi.TryGetState(new RSI.StateId(variant), out var state), Is.True);
                        Assert.That(state!.RsiDirections, Is.EqualTo(RsiDirectionType.Dir4));
                    }
                }
            });
        }
        finally
        {
            await Server.WaitPost(() => config.SetCVar(RockhillGameplayCVars.MedievalMode, oldMode));
        }
    }

    private void AssertWorn(EntityUid wearer, Sex sex)
    {
        var expected = sex == Sex.Female ? RockhillNativeClothingSystem.FemaleState : RockhillNativeClothingSystem.MaleState;
        var sprites = Client.System<SpriteSystem>();
        Assert.That(sprites.LayerGetRsiState(wearer, OutfitLayer, default).Name, Is.EqualTo(expected));
        Assert.That(sprites.LayerGetRsiState(wearer, BootsLayer, default).Name, Is.EqualTo(expected));
    }
}
