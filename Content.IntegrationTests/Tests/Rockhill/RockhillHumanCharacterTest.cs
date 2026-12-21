using System.Linq;
using Content.Client.Lobby;
using Content.Client.Lobby.UI;
using Content.Client.Lobby.UI.ProfileEditorControls;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Shared.Body;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Markings;
using Content.Shared.Preferences;
using Content.Shared.Rockhill;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests.Rockhill;

public sealed class RockhillHumanCharacterTest : GameTest
{
    public override PoolSettings PoolSettings => new() { InLobby = true, Dirty = true };

    [Test]
    public async Task MedievalEditorAndRosterPreviewOnlyOfferHumanWithoutChangingOldSlot()
    {
        await OverrideCVar(Side.Server, RockhillGameplayCVars.MedievalMode, true);
        await Client.WaitAssertion(() =>
        {
            var ui = Client.ResolveDependency<IUserInterfaceManager>();
            var setup = ui.GetUIController<LobbyUIController>().ReloadCharacterSetup();
            var editor = setup.FindControl<Control>("CharEditor").Children.OfType<HumanoidProfileEditor>().Single();
            var old = HumanoidCharacterProfile.DefaultWithSpecies("Dwarf").WithName("Eirik");
            editor.SetProfile(old, 0);
            Assert.That(editor.Profile!.Species.Id, Is.EqualTo("Human"));
            Assert.That(editor.Profile.Name, Is.EqualTo(old.Name));
            Assert.That(old.Species.Id, Is.EqualTo("Dwarf"));
            var species = editor.FindControl<OptionButton>("SpeciesButton");
            Assert.That(species.ItemCount, Is.EqualTo(1));
            Assert.That(species.Disabled, Is.True);
            Assert.That(editor.FindControl<RandomizeLockButton>("RandomizeSpeciesLock").Visible, Is.False);

            using var preview = new ProfilePreviewSpriteView();
            preview.LoadPreview(old, showClothes: false);
            var expected = CProtoMan.Index(HumanoidCharacterProfile.DefaultSpecies).DollPrototype;
            Assert.That(CEntMan.GetComponent<MetaDataComponent>(preview.PreviewDummy).EntityPrototype!.ID, Is.EqualTo(expected.Id));
            preview.ClearPreview();
        });

        await OverrideCVar(Side.Server, RockhillGameplayCVars.MedievalMode, false);
        await Client.WaitAssertion(() =>
        {
            var setup = Client.ResolveDependency<IUserInterfaceManager>().GetUIController<LobbyUIController>().ReloadCharacterSetup();
            var editor = setup.FindControl<Control>("CharEditor").Children.OfType<HumanoidProfileEditor>().Single();
            Assert.That(editor.FindControl<OptionButton>("SpeciesButton").ItemCount, Is.GreaterThan(1));
            Assert.That(editor.FindControl<RandomizeLockButton>("RandomizeSpeciesLock").Visible, Is.True);
        });
    }

    [Test]
    public async Task MedievalVisualsSuppressStockUndergarmentsButKeepOrdinaryMarkingsAndDev()
    {
        var doll = EntityUid.Invalid;
        await Client.WaitAssertion(() =>
        {
            var profile = HumanoidCharacterProfile.DefaultWithSpecies();
            profile.Appearance.Markings["Torso"] = new()
            {
                [HumanoidVisualLayers.UndergarmentBottom] = [new Marking("UndergarmentBottomBriefs", 1)],
            };
            profile.Appearance.Markings["Head"] = new()
            {
                [HumanoidVisualLayers.Hair] = [new Marking("HumanHairShorthair2", 1)],
            };
            var body = CEntMan.System<SharedVisualBodySystem>();
            doll = CEntMan.SpawnEntity(CProtoMan.Index(HumanoidCharacterProfile.DefaultSpecies).DollPrototype, MapCoordinates.Nullspace);
            body.ApplyProfileTo(doll, profile);
            Assert.That(Applied(doll), Does.Contain("UndergarmentBottomBriefs"));
            Assert.That(Applied(doll), Does.Contain("HumanHairShorthair2"));
            var effective = RockhillMedievalCharacter.ForPlay(profile);
            Assert.That(effective.Appearance.Markings["Torso"].ContainsKey(HumanoidVisualLayers.UndergarmentBottom), Is.False);
            Assert.That(profile.Appearance.Markings["Torso"].ContainsKey(HumanoidVisualLayers.UndergarmentBottom), Is.True);
        });
        await OverrideCVar(Side.Server, RockhillGameplayCVars.MedievalMode, true);
        await Client.WaitAssertion(() =>
        {
            Assert.That(Applied(doll), Does.Not.Contain("UndergarmentBottomBriefs"));
            Assert.That(Applied(doll), Does.Contain("HumanHairShorthair2"));
        });
        await OverrideCVar(Side.Server, RockhillGameplayCVars.MedievalMode, false);
        await Client.WaitAssertion(() =>
        {
            Assert.That(Applied(doll), Does.Contain("UndergarmentBottomBriefs"));
            CEntMan.DeleteEntity(doll);
        });
    }

    private string[] Applied(EntityUid body) => CEntMan.System<BodySystem>()
        .EnumerateOrgans<VisualOrganMarkingsComponent>(body)
        .SelectMany(organ => organ.Comp2.AppliedMarkings)
        .Select(marking => marking.MarkingId.Id).ToArray();
}
