using System.Collections.Generic;
using System.Linq;
using Content.Client.Guidebook.Controls;
using Content.Client.Guidebook.Richtext;
using Content.Client.UserInterface.Systems.Guidebook;
using Content.Client.UserInterface.Systems.Info;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.Guidebook;
using Content.Shared.Rockhill;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Configuration;
using Robust.Shared.Localization;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests.Rockhill;

public sealed class RockhillGuidebookTest : InteractionTest
{
    [Test]
    public async Task GuidebookRoutesToAnEmptyRockhillBookWithoutReplacingRulesOrDev()
    {
        var serverCfg = Server.ResolveDependency<IConfigurationManager>();
        var oldMode = false;
        await Server.WaitPost(() =>
        {
            oldMode = serverCfg.GetCVar(RockhillGameplayCVars.MedievalMode);
            serverCfg.SetCVar(RockhillGameplayCVars.MedievalMode, true);
        });
        try
        {
            await RunTicks(8);
            await Client.WaitAssertion(() =>
            {
                var ui = Client.ResolveDependency<IUserInterfaceManager>();
                var guide = ui.GetUIController<GuidebookUIController>();
                var rules = ui.GetUIController<InfoUIController>();
                var rulesId = rules.GetCoreRuleEntry().Id;
                Assert.That(rulesId, Is.Not.EqualTo(GuidebookUIController.MedievalGuide.Id));
                Assert.That(GuidebookUIController.ShouldAutoOpen(true, TimeSpan.Zero), Is.False);
                Assert.That(GuidebookUIController.ShouldAutoOpen(false, TimeSpan.Zero), Is.True);

                guide.OpenGuidebook();
                var window = ui.WindowRoot.Children.OfType<GuidebookWindow>().Single();
                Assert.That(window.Title, Is.EqualTo(Loc.GetString("rockhill-guidebook-title")));
                Assert.That(window.Selected, Is.EqualTo(GuidebookUIController.MedievalGuide));
                Assert.That(window.FindControl<BoxContainer>("TreeBox").Visible, Is.False);
                var document = window.FindControl<BoxContainer>("EntryContainer").Children.OfType<Document>().Single();
                Assert.That(document.Children, Is.Empty);
                window.Close();

                // The setup/item help path also cannot reintroduce the inherited tree.
                ProtoId<GuideEntryPrototype> stock = "SS14";
                guide.OpenGuidebook(new List<ProtoId<GuideEntryPrototype>> { stock }, selected: stock);
                window = ui.WindowRoot.Children.OfType<GuidebookWindow>().Single();
                Assert.That(window.Selected, Is.EqualTo(GuidebookUIController.MedievalGuide));
                Assert.That(rules.GetCoreRuleEntry().Id, Is.EqualTo(rulesId));
                window.Close();
            });

            await Server.WaitPost(() => serverCfg.SetCVar(RockhillGameplayCVars.MedievalMode, false));
            await RunTicks(8);
            await Client.WaitAssertion(() =>
            {
                var ui = Client.ResolveDependency<IUserInterfaceManager>();
                ProtoId<GuideEntryPrototype> stock = "SS14";
                ui.GetUIController<GuidebookUIController>().OpenGuidebook(selected: stock);
                var window = ui.WindowRoot.Children.OfType<GuidebookWindow>().Single();
                Assert.That(window.Title, Is.EqualTo(Loc.GetString("guidebook-window-title")));
                Assert.That(window.Selected, Is.EqualTo(stock));
                Assert.That(window.FindControl<BoxContainer>("TreeBox").Visible, Is.True);
                window.Close();
            });
        }
        finally
        {
            await Server.WaitPost(() => serverCfg.SetCVar(RockhillGameplayCVars.MedievalMode, oldMode));
        }
    }
}
