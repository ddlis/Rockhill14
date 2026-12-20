using System.Collections.Generic;
using System.Linq;
using Content.Client.Alerts;
using Content.Client.UserInterface.Screens;
using Content.Client.UserInterface.Systems.Actions.Controls;
using Content.Client.UserInterface.Systems.Actions.Widgets;
using Content.Client.UserInterface.Systems.Alerts.Controls;
using Content.Client.UserInterface.Systems.Alerts.Widgets;
using Content.Client.UserInterface.Systems.Rockhill;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.Actions;
using Content.Shared.Body.Systems;
using Content.Shared.CCVar;
using Content.Shared.CombatMode;
using Content.Shared.Input;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests.Rockhill;

public sealed class RockhillHudDuplicatesTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    private static readonly string[] DuplicateAlerts = ["HumanHealth", "Stamina", "Internals", "Bleed"];
    private static readonly string[] DuplicateActions =
        ["ActionCombatModeToggle", "ActionScream", "ActionRockhillSprint", "ActionRockhillSneak"];
    private const string AddedSpell = "ActionBlink";
    private const string AddedEyeAction = "ActionToggleEyes";

    [TestCase("Default", typeof(DefaultGameScreen))]
    [TestCase("Separated", typeof(SeparatedChatGameScreen))]
    public async Task RockhillConcealsOnlyItsDuplicatesAndPreservesCombatHotkey(string layout, Type screenType)
    {
        await Client.WaitPost(() => Client.ResolveDependency<IConfigurationManager>().SetCVar(CCVars.UILayout, layout));
        await Server.WaitAssertion(() =>
        {
            var actions = Server.System<SharedActionsSystem>();
            Assert.That(actions.AddAction(SPlayer, AddedSpell), Is.Not.Null);
            Assert.That(actions.AddAction(SPlayer, AddedEyeAction), Is.Not.Null);
            Assert.That(Server.System<BloodstreamSystem>().TryModifyBleedAmount(SPlayer, 6f), Is.True);
        });
        await RunTicks(12);

        var alertControls = new Dictionary<string, AlertControl>();
        var hiddenActions = new Dictionary<string, ActionButton>();
        Button toggle = default!;
        ScrollContainer panel = default!;
        await Client.WaitAssertion(() =>
        {
            var screen = Client.ResolveDependency<IUserInterfaceManager>().ActiveScreen!;
            Assert.That(screen.GetType(), Is.EqualTo(screenType));
            var host = layout == "Separated" ? screen.FindControl<LayoutContainer>("WorldAndRail") : screen;
            var rail = host.Children.OfType<RockhillRail>().Single();
            toggle = rail.FindControl<Button>("RailToggle");
            panel = rail.FindControl<ScrollContainer>("RailPanel");
            Assert.That(panel.VisibleInTree, Is.True);
            rail.UpdateHealth(CPlayer);
            var wounds = rail.FindControl<RockhillWoundMarks>("BodyWounds");
            Assert.That(wounds.ShowsUnlocalizedBleeding, Is.True);

            var system = Client.System<ClientAlertsSystem>();
            system.ShowAlert(CPlayer, "HumanHealth", severity: 0);
            system.ShowAlert(CPlayer, "Stamina", severity: 0);
            system.ShowAlert(CPlayer, "Internals", severity: 0);
            system.ShowAlert(CPlayer, "LowOxygen");
            system.ShowAlert(CPlayer, "Fire");
            var alerts = screen.GetWidget<AlertsUI>()!.AlertContainer;
            foreach (var id in DuplicateAlerts)
            {
                var alert = alerts.Children.OfType<AlertControl>().Single(control => control.Alert.ID == id);
                Assert.That(alert.Visible, Is.False, id);
                Assert.That(system.IsShowingAlert(CPlayer, id), Is.True, id);
                alertControls.Add(id, alert);
            }
            foreach (var id in new[] { "LowOxygen", "Fire" })
                Assert.That(alerts.Children.OfType<AlertControl>().Single(control => control.Alert.ID == id).Visible,
                    Is.True, id);

            var actions = screen.GetWidget<ActionsBar>()!.ActionsContainer;
            var actualIds = actions.GetButtons().Select(GetActionId).ToArray();
            Assert.That(actualIds, Is.SupersetOf(DuplicateActions));
            foreach (var id in DuplicateActions)
            {
                var button = actions.GetButtons().Single(candidate => GetActionId(candidate) == id);
                Assert.That(button.Visible, Is.False, id);
                Assert.That(button.Action, Is.Not.Null, id);
                hiddenActions.Add(id, button);
            }

            Assert.That(GetActionId(actions[0]), Is.EqualTo("ActionCombatModeToggle"));
            foreach (var id in new[] { AddedSpell, AddedEyeAction })
                Assert.That(actions.GetButtons().Single(button => GetActionId(button) == id).Visible, Is.True, id);
        });

        var combat = Server.System<SharedCombatModeSystem>();
        var wasInCombat = false;
        await Server.WaitAssertion(() => wasInCombat = combat.IsInCombatMode(SPlayer));
        await PressKey(ContentKeyFunctions.Hotbar1);
        await RunTicks(6);
        await Server.WaitAssertion(() => Assert.That(combat.IsInCombatMode(SPlayer), Is.Not.EqualTo(wasInCombat)));

        // Restore the same already-populated widgets without an alert update or new action assignment.
        await Client.WaitPost(() =>
        {
            toggle.Pressed = false;
            panel.Visible = false;
        });
        await RunTicks(8);
        await Client.WaitAssertion(() =>
        {
            foreach (var (id, alert) in alertControls)
                Assert.That(alert.Visible, Is.True, id);
            foreach (var (id, action) in hiddenActions)
                Assert.That(action.Visible, Is.True, id);
        });
    }

    private string? GetActionId(ActionButton button) =>
        button.Action is { } action && CEntMan.TryGetComponent<MetaDataComponent>(action.Owner, out var metadata)
            ? metadata.EntityPrototype?.ID
            : null;
}
