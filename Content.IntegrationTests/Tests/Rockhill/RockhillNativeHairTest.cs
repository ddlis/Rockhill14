using System.Collections.Generic;
using System.Linq;
using Content.Client.Body;
using Content.Client.Humanoid;
using Content.Client.Lobby;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server.Preferences.Managers;
using Content.Shared.Body;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Markings;
using Content.Shared.Humanoid.Prototypes;
using Content.Shared.Preferences;
using Content.Shared.Rockhill;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Shared.Graphics.RSI;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests.Rockhill;

public sealed class RockhillNativeHairTest : GameTest
{
    private static readonly ProtoId<OrganCategoryPrototype> Head = "Head";
    private static readonly ProtoId<SpeciesPrototype> Human = HumanoidCharacterProfile.DefaultSpecies;
    private static readonly ProtoId<MarkingPrototype> OldAfro = "HumanHairAfro";
    private static readonly ProtoId<MarkingPrototype> OldCube = "HumanHairCube";
    private static readonly ProtoId<MarkingPrototype> NewAfro = "RockhillRedmoonHair_afro";
    private static readonly Color Tint = Color.FromHex("#A46B35");

    public override PoolSettings PoolSettings => new()
    {
        DummyTicker = false,
        InLobby = true,
        Connected = true,
        Dirty = true,
        Map = string.Empty,
    };

    [Test]
    [RunOnSide(Side.Server)]
    public void OldNamesProjectExactlyAndKeepTintWithoutMutatingTheStoredCopy()
    {
        var original = WithHair(OldAfro);
        var projected = RockhillMedievalCharacter.ForPlay(original);
        Assert.That(GetHair(original).MarkingId, Is.EqualTo(OldAfro));
        Assert.That(GetHair(projected).MarkingId, Is.EqualTo(NewAfro));
        Assert.That(GetHair(projected).MarkingColors.Single(), Is.EqualTo(Tint));
        Assert.That(projected.Appearance.Markings[Head][HumanoidVisualLayers.FacialHair].Single().MarkingId.Id,
            Is.EqualTo("HumanFacialHairAbe"));
        Assert.That(RockhillMedievalCharacter.ForPlay(projected), Is.SameAs(projected));

        var unmatched = RockhillMedievalCharacter.ForPlay(WithHair(OldCube));
        Assert.That(GetHair(unmatched).MarkingId.Id, Is.EqualTo(RockhillMedievalHair.NeutralHair));
        Assert.That(GetHair(unmatched).MarkingColors.Single(), Is.EqualTo(Tint));

        var genuinelyBald = RockhillMedievalCharacter.ForPlay(WithHair(null));
        Assert.That(genuinelyBald.Appearance.Markings[Head].ContainsKey(HumanoidVisualLayers.Hair), Is.False);
    }

    [Test]
    [RunOnSide(Side.Client)]
    public void NativeCatalogLoadsAllFourDirectionsAndThePreviewKeepsTintAndOffsets()
    {
        var prototypes = Client.ResolveDependency<IPrototypeManager>();
        var rsi = Client.ResolveDependency<IResourceCache>()
            .GetResource<RSIResource>("/Textures/Rockhill/Mobs/Species/RedmoonHuman/hair.rsi").RSI;
        var stock = prototypes.Index(OldAfro);
        var newAfro = prototypes.Index(NewAfro);
        var native = prototypes.EnumeratePrototypes<MarkingPrototype>().Where(p => RockhillMedievalHair.IsNative(p.ID)).ToArray();
        Assert.That(native.Length, Is.EqualTo(263));
        foreach (var prototype in native)
        {
            Assert.That(prototype.BodyPart, Is.EqualTo(HumanoidVisualLayers.Hair), prototype.ID);
            Assert.That(RockhillMedievalHair.IsVisibleInEditor(prototype, medieval: false), Is.False);
            var state = prototype.Sprites.Single().Sprite.RsiState;
            Assert.That(rsi.TryGetState(state, out var frame), Is.True, prototype.ID);
            Assert.That(frame!.RsiDirections, Is.EqualTo(RsiDirectionType.Dir4), prototype.ID);
        }
        Assert.That(RockhillMedievalHair.IsVisibleInEditor(stock, medieval: true), Is.False);
        Assert.That(RockhillMedievalHair.IsVisibleInEditor(stock, medieval: false), Is.True);
        Assert.That(native.Select(p => p.Sprites.Single().Sprite.RsiState), Does.Contain("gloomylong"));
        Assert.That(native.Select(p => p.Sprites.Single().Sprite.RsiState), Does.Contain("gloomy_long"));

        var model = new MarkingsViewModel();
        var options = new Dictionary<string, MarkingPrototype> { [stock.ID] = stock, [newAfro.ID] = newAfro };
        model.SetOptionFilter(static p => RockhillMedievalHair.IsVisibleInEditor(p, medieval: true));
        Assert.That(model.FilterOptions(options).Keys, Is.EquivalentTo(new[] { newAfro.ID }));
        model.SetOptionFilter(static p => RockhillMedievalHair.IsVisibleInEditor(p, medieval: false));
        Assert.That(model.FilterOptions(options).Keys, Is.EquivalentTo(new[] { stock.ID }));

        var doll = prototypes.Index(Human).DollPrototype;
        var visuals = Client.System<VisualBodySystem>();
        var sprite = Client.System<SpriteSystem>();
        foreach (var sex in new[] { Sex.Male, Sex.Female })
        {
            var dummy = CEntMan.SpawnEntity(doll, MapCoordinates.Nullspace);
            try
            {
                visuals.ApplyProfileTo(dummy, RockhillMedievalCharacter.ForPlay(WithHair(OldAfro, sex)));
                var layerId = newAfro.Sprites.Single().GetLayerID(newAfro.ID);
                Assert.That(sprite.TryGetLayer(dummy, layerId, out var hair, false), Is.True);
                Assert.That(hair!.Color, Is.EqualTo(Tint));
                Assert.That(hair.Offset.Y, Is.EqualTo((sex == Sex.Female ? -1 : 1) / (float) EyeManager.PixelsPerMeter));
            }
            finally
            {
                CEntMan.DeleteEntity(dummy);
            }
        }
    }

    [Test]
    public async Task ServerNormalizesLegacyHairSentByClientOnlyInMedievalProfile()
    {
        await Server.WaitPost(() => Server.CfgMan.SetCVar(RockhillGameplayCVars.MedievalMode, true));
        await RunTicksSync(12);
        int slot = 0;
        await Client.WaitAssertion(() =>
        {
            var preferences = Client.ResolveDependency<IClientPreferencesManager>();
            Assert.That(preferences.ServerDataLoaded, Is.True);
            slot = preferences.Preferences!.SelectedCharacterIndex;
            preferences.UpdateCharacter(WithHair(OldAfro), slot);
        });
        await RunTicksSync(12);
        await Pair.RunUntilSynced();
        await Server.WaitAssertion(() =>
        {
            var preferences = Server.ResolveDependency<IServerPreferencesManager>().GetPreferences(ServerSession!.UserId);
            var hair = GetHair(preferences.Characters[slot]);
            Assert.That(hair.MarkingId, Is.EqualTo(NewAfro));
            Assert.That(hair.MarkingColors.Single(), Is.EqualTo(Tint));
            Server.CfgMan.SetCVar(RockhillGameplayCVars.MedievalMode, false);
        });

        await RunTicksSync(8);
        await Client.WaitPost(() => Client.ResolveDependency<IClientPreferencesManager>().UpdateCharacter(WithHair(OldAfro), slot));
        await RunTicksSync(12);
        await Pair.RunUntilSynced();
        await Server.WaitAssertion(() =>
        {
            var preferences = Server.ResolveDependency<IServerPreferencesManager>().GetPreferences(ServerSession!.UserId);
            Assert.That(GetHair(preferences.Characters[slot]).MarkingId, Is.EqualTo(OldAfro));
        });
    }

    private static HumanoidCharacterProfile WithHair(ProtoId<MarkingPrototype>? id, Sex sex = Sex.Male)
    {
        var profile = HumanoidCharacterProfile.DefaultWithSpecies(sex: sex);
        var layers = new Dictionary<HumanoidVisualLayers, List<Marking>>
        {
            [HumanoidVisualLayers.FacialHair] = new List<Marking> { new("HumanFacialHairAbe", new[] { Tint }) },
        };
        if (id is {} style)
            layers[HumanoidVisualLayers.Hair] = new List<Marking> { new(style, new[] { Tint }) };
        var markings = new Dictionary<ProtoId<OrganCategoryPrototype>, Dictionary<HumanoidVisualLayers, List<Marking>>>
        {
            [Head] = layers,
        };
        return profile.WithCharacterAppearance(profile.Appearance.WithMarkings(markings));
    }

    private static Marking GetHair(HumanoidCharacterProfile profile)
        => profile.Appearance.Markings[Head][HumanoidVisualLayers.Hair].Single();
}
