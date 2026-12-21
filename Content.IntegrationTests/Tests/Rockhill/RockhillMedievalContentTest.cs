using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.Inventory;
using Content.Shared.Rockhill;
using Content.Shared.Station.Systems;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests.Rockhill;

public sealed class RockhillMedievalContentTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    [Test]
    public async Task MedievalStationKitReplacesModernGearAndDevKeepsIt()
    {
        await Server.WaitAssertion(() =>
        {
            var cfg = Server.ResolveDependency<IConfigurationManager>();
            var previous = cfg.GetCVar(RockhillGameplayCVars.MedievalMode);
            var inv = SEntMan.System<InventorySystem>();
            var spawn = SEntMan.System<StationSpawningSystem>();
            var coords = SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates;
            var station = SEntMan.SpawnAttachedTo("TestStation", coords);
            EntityUid? character = null;
            try
            {
                cfg.SetCVar(RockhillGameplayCVars.MedievalMode, true);
                character = spawn.SpawnPlayerMob(coords, "Passenger", null, station);
                Assert.That(inv.TryGetSlotEntity(character.Value, "id", out _), Is.False);
                Assert.That(inv.TryGetSlotEntity(character.Value, "ears", out _), Is.False);
                Assert.That(inv.TryGetSlotEntity(character.Value, "back", out var backpack), Is.True);
                Assert.That(SEntMan.GetComponent<MetaDataComponent>(backpack!.Value).EntityPrototype?.ID,
                    Is.EqualTo("RockhillAdventurerBackpack"));
                Assert.That(inv.TryGetSlotEntity(character.Value, "jumpsuit", out var outfit), Is.True);
                Assert.That(SEntMan.GetComponent<MetaDataComponent>(outfit!.Value).EntityPrototype?.ID,
                    Is.EqualTo("RockhillCivilianTunicTrousers"));
                Assert.That(inv.TryGetSlotEntity(character.Value, "shoes", out var boots), Is.True);
                Assert.That(SEntMan.GetComponent<MetaDataComponent>(boots!.Value).EntityPrototype?.ID,
                    Is.EqualTo("RockhillCivilianShortboots"));
                SEntMan.DeleteEntity(character.Value);
                character = null;

                cfg.SetCVar(RockhillGameplayCVars.MedievalMode, false);
                character = spawn.SpawnPlayerMob(coords, "Passenger", null, station);
                Assert.That(inv.TryGetSlotEntity(character.Value, "id", out var id), Is.True);
                Assert.That(SEntMan.GetComponent<MetaDataComponent>(id!.Value).EntityPrototype?.ID, Is.EqualTo("PassengerPDA"));
                Assert.That(inv.TryGetSlotEntity(character.Value, "ears", out _), Is.True);
                if (inv.TryGetSlotEntity(character.Value, "jumpsuit", out outfit))
                    Assert.That(SEntMan.GetComponent<MetaDataComponent>(outfit.Value).EntityPrototype?.ID,
                        Is.Not.EqualTo("RockhillCivilianTunicTrousers"));
            }
            finally
            {
                cfg.SetCVar(RockhillGameplayCVars.MedievalMode, previous);
                if (character != null)
                    SEntMan.DeleteEntity(character.Value);
                SEntMan.DeleteEntity(station);
            }
        });
    }

    [Test]
    public async Task ServerRejectsModernCraftingButKeepsTorchAndDevRecipes()
    {
        var cfg = Server.ResolveDependency<IConfigurationManager>();
        bool previous = false;
        await Server.WaitPost(() =>
        {
            previous = cfg.GetCVar(RockhillGameplayCVars.MedievalMode);
            cfg.SetCVar(RockhillGameplayCVars.MedievalMode, true);
        });
        try
        {
            Assert.That(RockhillMedievalContent.AllowsConstruction(true, "WoodDoor"), Is.True);
            Assert.That(RockhillMedievalContent.AllowsConstruction(true, "ModularGrenadeRecipe"), Is.False);
            Assert.That(RockhillMedievalContent.AllowsConstruction(false, "ModularGrenadeRecipe"), Is.True);

            await PlaceInHands(Steel, 5);
            await CraftItem("ModularGrenadeRecipe", shouldSucceed: false);
            await FindEntity("ModularGrenade", shouldSucceed: false);
            await Server.WaitPost(() => cfg.SetCVar(RockhillGameplayCVars.MedievalMode, false));
            await CraftItem("ModularGrenadeRecipe");
            await FindEntity("ModularGrenade");

            await Server.WaitPost(() => cfg.SetCVar(RockhillGameplayCVars.MedievalMode, true));
            await SpawnEntity(("MaterialWoodPlank", 2), SEntMan.GetCoordinates(PlayerCoords));
            await CraftItem("LightTorch");
            await FindEntity("Torch");
        }
        finally
        {
            await Server.WaitPost(() => cfg.SetCVar(RockhillGameplayCVars.MedievalMode, previous));
        }
    }
}
