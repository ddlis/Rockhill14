using System.Linq;
using System.Collections.Generic;
using Content.Client.Alerts;
using Content.Client.UserInterface.Systems.Alerts.Controls;
using Content.Client.UserInterface.Systems.Alerts.Widgets;
using Content.Shared.Alert;
using System.Numerics;
using System.Reflection;
using Robust.Client.Graphics;
using Robust.Client.UserInterface.RichText;
using Robust.Shared.Utility;
using Content.Client.Options.UI;
using Content.Client.UserInterface.Systems.Chat;
using Content.Shared.Chat;
using Content.Shared.Rockhill;
using Robust.Shared.Localization;
using Robust.Shared.GameObjects;
using Content.Client.UserInterface.Controls;
using Content.Client.UserInterface.Screens;
using Content.Client.UserInterface.Systems.MenuBar.Widgets;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.CCVar;
using Robust.Client.Console;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Configuration;
using Robust.Shared.Input;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests.Rockhill;

public sealed class RockhillRightPanelTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    [TestCase("Default", 300)]
    [TestCase("Separated", 480)]
    public async Task NativeChatAndTabsRemainUsable(string layout, int width)
    {
        await Client.WaitPost(() => Client.ResolveDependency<IConfigurationManager>().SetCVar(CCVars.UILayout, layout));
        await RunTicks(6);
        await Client.WaitAssertion(() =>
        {
            var ui = Client.ResolveDependency<IUserInterfaceManager>();
            var screen = (InGameScreen) ui.ActiveScreen!;
            var bar = screen.GetWidget<GameTopMenuBar>()!;
            Assert.That(bar, Is.Not.Null);
            var chat = screen.ChatBox;
            Assert.That(chat.ChatInput.VisibleInTree, Is.True);
            Assert.That(chat.FindControl<OutputPanel>("Contents").VisibleInTree, Is.True);
            Assert.That(bar.Parent, Is.SameAs(chat.HeaderSlot));
            Assert.That(chat.CommandFrame.VisibleInTree, Is.True);
            Assert.That(chat.FindControl<OutputPanel>("Contents").HasStyleClass("RockhillJournal"), Is.True);
            bar.Measure(new Vector2(width, 300));
            Assert.That(bar.DesiredSize.X, Is.LessThanOrEqualTo(width));
            bar.Arrange(UIBox2.FromDimensions(Vector2.Zero, new Vector2(width, bar.DesiredSize.Y)));
            Assert.That(bar.FindControl<MenuButton>("AdminButton").Visible,
                Is.EqualTo(Client.ResolveDependency<IClientConGroupController>().CanAdminMenu()));
            Click(bar.FindControl<Button>("OocButton"));
            Assert.That(bar.FindControl<BoxContainer>("OocPane").VisibleInTree, Is.True);
            Click(bar.FindControl<Button>("MemoryButton"));
            Assert.That(bar.FindControl<LineEdit>("Notes").VisibleInTree, Is.True);
            Assert.That(bar.FindControl<BoxContainer>("OocPane").VisibleInTree, Is.False);
            bar.FindControl<LineEdit>("Notes").Text = "test";
            Click(bar.FindControl<Button>("RoundButton"));
            Assert.That(bar.FindControl<Label>("RoundDetails").Text, Is.Not.Empty);
            Click(bar.FindControl<Button>("OocButton"));
            Click(bar.FindControl<Button>("HelpControls"));
            var options = ui.WindowRoot.Children.OfType<OptionsMenu>().Single();
            Assert.That(options.Tabs.CurrentTab, Is.EqualTo(2));
            options.Close();

            var output = chat.FindControl<OutputPanel>("Contents");
            var before = output.EntryCount;
            ui.GetUIController<ChatUIController>().ProcessChatMessage(
                new ChatMessage(ChatChannel.Visual, "Examined", "Examined", NetEntity.Invalid, null), false);
            Assert.That(output.EntryCount, Is.EqualTo(before + 1));
            var filters = chat.ChatInput.FilterButton.Popup;
            filters.SetActive(ChatChannel.Visual, false);
            filters.SetChannels(ui.GetUIController<ChatUIController>().FilterableChannels);
            Assert.That(filters.IsActive(ChatChannel.Visual), Is.False);
            Assert.That(output.EntryCount, Is.EqualTo(before));
            filters.SetActive(ChatChannel.Visual, true);
            Assert.That(output.EntryCount, Is.EqualTo(before + 1));
            Assert.That(chat.ChatInput.VisibleInTree, Is.True);
        });
    }

    [TestCase(true, false, true, false, "immob")]
    [TestCase(true, false, true, true, null)]
    [TestCase(true, true, true, true, "immob")]
    [TestCase(true, false, false, false, null)]
    [TestCase(false, true, true, false, null)]
    public void GripStatusUsesOnlyTheNativeImmobSlot(bool alive, bool otherLock, bool gripLock, bool stunned, string? frame)
    {
        Assert.That(AlertsUI.RockhillImmobFrame(alive, otherLock, gripLock, stunned), Is.EqualTo(frame));
    }

    [Test]
    public async Task RockhillStatusSpritesUseNativeSeverityAndSinglePlacement()
    {
        await RunTicks(6);
        await Client.WaitAssertion(() =>
        {
            var ui = Client.ResolveDependency<IUserInterfaceManager>();
            var screen = (InGameScreen) ui.ActiveScreen!;
            var alerts = screen.GetWidget<AlertsUI>()!;
            var system = CEntMan.System<ClientAlertsSystem>();
            var stats = CEntMan.GetComponent<RockhillCharacterStatsComponent>(CPlayer);
            stats.HungerTier = RockhillNutritionTier.Moderate;
            stats.ThirstTier = RockhillNutritionTier.Severe;
            stats.ExhaustionMovementLocked = true;
            var dictionary = new Dictionary<AlertKey, AlertState>();
            foreach (var (id, severity) in new (string, short?)[] { ("Bleed", 8), ("Knockdown", null), ("Stun", null), ("Peckish", null), ("HumanCrit", null), ("LowOxygen", null) })
            {
                Assert.That(system.TryGet(id, out var prototype), Is.True, id);
                dictionary.Add(prototype!.AlertKey, new AlertState { Type = id, Severity = severity });
            }
            alerts.SyncControls(system, system.AlertOrder, dictionary);
            var survival = alerts.RockhillSurvival!;
            var controls = alerts.RockhillConditions!.Children.OfType<AlertControl>().ToArray();
            Assert.That(survival.GetPositionInParent(), Is.Zero, "Survival displays before any remaining actions in the viewport's upper-left stack.");
            var parent = (BoxContainer) survival.Parent!;
            parent.Measure(new Vector2(600, 300));
            parent.Arrange(UIBox2.FromDimensions(parent.Position, parent.DesiredSize));
            var bleed = survival.Children.OfType<AlertControl>().Single();
            Assert.That(survival.Position.Y, Is.LessThanOrEqualTo(10f));
            Assert.That(bleed.Size.X, Is.EqualTo(55.25f).Within(1f));
            Assert.That(bleed.Size.Y, Is.EqualTo(68f));
            Assert.That(survival.Children.OfType<TextureRect>().Single(c => c.Name == "RockhillHunger").Size,
                Is.EqualTo(new Vector2(55.25f, 68)));
            Assert.That(bleed.RockhillIcon, Is.EqualTo("bleed3"));
            Assert.That(survival.Children.OfType<TextureRect>().Single(c => c.Name == "RockhillHunger").ToolTip, Is.EqualTo(Loc.GetString("rockhill-status-hunger2")));
            Assert.That(survival.Children.OfType<TextureRect>().Single(c => c.Name == "RockhillThirst").ToolTip, Is.EqualTo(Loc.GetString("rockhill-status-thirst3")));
            var conditions = alerts.RockhillConditions!;
            var immobilized = conditions.Children.OfType<TextureRect>().Single(c => c.Name == "RockhillImmobilized");
            Assert.That(immobilized.Visible, Is.True);
            Assert.That(immobilized.ToolTip, Is.EqualTo(Loc.GetString("rockhill-status-immob")));
            conditions.Measure(new Vector2(600, 300));
            conditions.Arrange(UIBox2.FromDimensions(conditions.Position, conditions.DesiredSize));
            Assert.That(controls.Select(c => c.Size), Is.All.EqualTo(new Vector2(56, 56)));
            Assert.That(controls.Select(c => c.RockhillIcon), Is.EquivalentTo(new[] { "knockdown", "stun" }));
            Assert.That(alerts.AlertContainer.Children.OfType<AlertControl>().Where(c => c.Visible).Select(c => c.Alert.ID),
                Is.EqualTo(new[] { "LowOxygen" }));
            Assert.That(system.TryGet("HumanDead", out var deadAlert), Is.True);
            dictionary.Remove(deadAlert!.AlertKey);
            dictionary.Add(deadAlert.AlertKey, new AlertState { Type = "HumanDead" });
            alerts.SyncControls(system, system.AlertOrder, dictionary);
            var stock = alerts.AlertContainer.Children.OfType<AlertControl>().ToArray();
            Assert.That(stock.Single(c => c.Alert.ID == "HumanDead").Visible, Is.False);
            Assert.That(stock.Single(c => c.Alert.ID == "LowOxygen").Visible, Is.True);
            string? clicked = null;
            alerts.AlertPressed += (_, id) => clicked = id.Id;
            Click(bleed);
            Assert.That(clicked, Is.EqualTo("Bleed"));
            stats.HungerTier = RockhillNutritionTier.None;
            stats.ThirstTier = RockhillNutritionTier.None;
            stats.ExhaustionMovementLocked = false;
            alerts.SyncControls(system, system.AlertOrder, new Dictionary<AlertKey, AlertState>());
            Assert.That(survival.Children.OfType<AlertControl>(), Is.Empty);
            Assert.That(immobilized.Visible, Is.False);
            Assert.That(survival.Children.OfType<TextureRect>().Single(c => c.Name == "RockhillHunger").Visible, Is.False);
        });
    }

    [Test]
    public async Task SelfInspectionSeverityStylesUseFontSizesAndWrap()
    {
        await Client.WaitAssertion(() =>
        {
            var anatomy = new RockhillVitalityComponent();
            const RockhillHitZone zone = RockhillHitZone.LeftLeg;
            var ui = Client.ResolveDependency<IUserInterfaceManager>();
            var output = ((InGameScreen) ui.ActiveScreen!).ChatBox.FindControl<OutputPanel>("Contents");
            output.ForceRunStyleUpdate();
            var tags = Client.ResolveDependency<MarkupTagManager>();
            foreach (var (tier, size, color) in new[]
            {
                (RockhillWoundSeverity.Minor, 11, "#f3d66c"),
                (RockhillWoundSeverity.Moderate, 14, "#ff7770"),
                (RockhillWoundSeverity.Severe, 19, "#d4a2ff"),
            })
            {
                anatomy.ExaminationInjuries = ((ulong) tier * 5) << ((int) zone * 4);
                var report = Content.Client.UserInterface.Systems.Rockhill.RockhillRail.BuildSelfInjuryReport(anatomy, zone);
                var markup = report.ToMarkup().ToLowerInvariant();
                Assert.That(markup.Split($"[font size={size}]").Length, Is.EqualTo(3));
                var bruteColor = tier == RockhillWoundSeverity.Severe ? "#b884e7" : color;
                var colors = report.Where(n => n.Name == "color" && n.Value.ColorValue.HasValue).Select(n => n.Value.ColorValue!.Value).ToArray();
                Assert.That(colors, Is.EqualTo(new[] { Color.FromHex(bruteColor), Color.FromHex(color) }));
                Assert.That(report.ToString(), Does.Contain(Loc.GetString($"rockhill-self-brute-{tier.ToString().ToLowerInvariant()}")));
                Assert.That(report.ToString(), Does.Contain(Loc.GetString($"rockhill-self-burn-{tier.ToString().ToLowerInvariant()}")));
                var node = report.First(n => n.Name == "font");
                var context = new MarkupDrawingContext(output);
                var handler = tags.GetMarkupTagHandler("font")!;
                handler.PushDrawContext(node, context);
                Assert.That(((VectorFont) context.Font.Peek()).Size, Is.EqualTo(size));
                handler.PopDrawContext(node, context);

                var label = new RichTextLabel();
                ui.StateRoot.AddChild(label);
                try
                {
                    label.ForceRunStyleUpdate();
                    label.SetMessage(report, tagsAllowed: null);
                    label.Measure(new Vector2(800, 500));
                    Assert.That(label.DesiredSize.Y, Is.Positive);
                    var wideHeight = label.DesiredSize.Y;
                    label.Measure(new Vector2(100, 500));
                    Assert.That(label.DesiredSize.Y, Is.GreaterThan(wideHeight));
                }
                finally
                {
                    label.Dispose();
                }
            }
        });
    }

    [Test]
    public async Task SelfInspectionUsesActualRailControls()
    {
        await Server.WaitPost(() =>
        {
            var anatomy = SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer);
            anatomy.Fractures = 1 << (int) RockhillHitZone.LeftLeg;
            anatomy.Dislocations = 1 << (int) RockhillHitZone.RightArm;
            SEntMan.Dirty(SPlayer, anatomy);
        });
        await RunTicks(6);
        await Client.WaitAssertion(() =>
        {
            var ui = Client.ResolveDependency<IUserInterfaceManager>();
            var screen = (InGameScreen) ui.ActiveScreen!;
            var host = screen is SeparatedChatGameScreen ? screen.FindControl<LayoutContainer>("WorldAndRail") : screen;
            var rail = host.Children.OfType<Content.Client.UserInterface.Systems.Rockhill.RockhillRail>().Single();
            var chat = ui.GetUIController<ChatUIController>();
            var before = chat.History.Count;
            var heart = rail.FindControl<LayoutContainer>("RailCanvas").Children.OfType<ContainerButton>()
                .Single(c => c.Name == "InspectHeart");
            var zones = rail.FindControl<LayoutContainer>("BodyZones").Children.OfType<ContainerButton>().ToArray();
            var left = zones.Single(c => c.Name == "BodyZone_left-eye");
            var right = zones.Single(c => c.Name == "BodyZone_right-eye");

            Click(heart);
            Assert.That(chat.History.Count, Is.EqualTo(before + 1), "Left heart should inspect.");
            Assert.That(chat.History[^1].Msg.Message, Does.Contain(Loc.GetString("rockhill-self-fracture")));
            Assert.That(chat.History[^1].Msg.Message, Does.Contain(Loc.GetString("rockhill-self-dislocation")));
            var marks = rail.FindControl<Content.Client.UserInterface.Systems.Rockhill.RockhillWoundMarks>("BodyWounds");
            var portrait = rail.FindControl<TextureRect>("BodyIcon");
            Assert.That(marks.Position, Is.EqualTo(portrait.Position));
            Assert.That(marks.Size, Is.EqualTo(portrait.Size));
            Assert.That(marks.ExamOpacityAt(RockhillHitZone.LeftLeg), Is.EqualTo(255));
            Assert.That(marks.ExamOpacityAt(RockhillHitZone.RightArm), Is.EqualTo(255));
            Assert.That(marks.ExamOpacityAt(RockhillHitZone.RightLeg), Is.Zero);
            Click(left);
            Assert.That(chat.History.Count, Is.EqualTo(before + 1), "Left body click selects even without combat mode.");
            Click(right, EngineKeyFunctions.UIRightClick);
            Assert.That(chat.History.Count, Is.EqualTo(before + 2));
            Assert.That(chat.History[^1].Msg.Channel, Is.EqualTo(ChatChannel.Visual));
            Assert.That(chat.History[^1].Msg.Message, Does.Contain(Loc.GetString("rockhill-rail-zone-right-eye")));
            Assert.That(chat.History[^1].Msg.Message, Does.Not.Contain(Loc.GetString("rockhill-rail-zone-left-eye")));
            Click(heart, EngineKeyFunctions.UIRightClick);
            Assert.That(chat.History.Count, Is.EqualTo(before + 3));
            Assert.That(chat.History[^1].Msg.Message, Does.Contain(Loc.GetString("rockhill-self-injuries")));
        });
        await RunTicks(6);
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer).Aim, Is.EqualTo(RockhillHitZone.LeftEye),
                "Right-clicking a different zone must not change the authoritative target."));
    }


    [Test]
    public async Task MouthControlSelectsJawAndRightClickInspectsIt()
    {
        await RunTicks(6);
        await Client.WaitAssertion(() =>
        {
            var ui = Client.ResolveDependency<IUserInterfaceManager>();
            var screen = (InGameScreen) ui.ActiveScreen!;
            var host = screen is SeparatedChatGameScreen ? screen.FindControl<LayoutContainer>("WorldAndRail") : screen;
            var rail = host.Children.OfType<Content.Client.UserInterface.Systems.Rockhill.RockhillRail>().Single();
            var buttons = rail.FindControl<LayoutContainer>("BodyZones").Children.OfType<ContainerButton>().ToArray();
            var mouth = buttons.Single(c => c.Name == "BodyZone_mouth");
            var eye = buttons.Single(c => c.Name == "BodyZone_left-eye");
            var head = buttons.Single(c => c.Name == "BodyZone_head");
            Assert.That(Array.IndexOf(buttons, mouth), Is.GreaterThan(Array.IndexOf(buttons, head)));
            var chat = ui.GetUIController<ChatUIController>();
            var before = chat.History.Count;

            Click(mouth);
            Assert.That(rail.FindControl<TextureRect>("BodyHighlight").Texture, Is.Not.Null);
            Assert.That(chat.History.Count, Is.EqualTo(before));
            Click(mouth, EngineKeyFunctions.UIRightClick);
            Assert.That(chat.History.Count, Is.EqualTo(before + 1));
            Assert.That(chat.History[^1].Msg.Message, Does.Contain(Loc.GetString("rockhill-self-zone-jaw")));
            Assert.That(chat.History[^1].Msg.Message, Does.Not.Contain(Loc.GetString("rockhill-rail-zone-left-eye")));
            Click(eye, EngineKeyFunctions.UIRightClick);
            Assert.That(chat.History.Count, Is.EqualTo(before + 2));
            Assert.That(chat.History[^1].Msg.Message, Does.Contain(Loc.GetString("rockhill-rail-zone-left-eye")));
        });
        await RunTicks(6);
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.GetComponent<RockhillVitalityComponent>(SPlayer).Aim, Is.EqualTo(RockhillHitZone.Jaw)));
    }

    [Test]
    public async Task RealSpeechMarkupResolvesSerifOnlyInJournal()
    {
        await Client.WaitAssertion(() =>
        {
            var ui = Client.ResolveDependency<IUserInterfaceManager>();
            var output = ((InGameScreen) ui.ActiveScreen!).ChatBox.FindControl<OutputPanel>("Contents");
            output.ForceRunStyleUpdate();
            var text = Robust.Shared.Localization.Loc.GetString("chat-manager-entity-say-wrap-message",
                ("entityName", "Урист Urist"), ("verb", "says"), ("fontType", "Default"), ("fontSize", 12), ("message", "Привет hello"));
            output.AddMessage(FormattedMessage.FromMarkupOrThrow(text), tagsAllowed: null);
            var markup = output.GetMessage(^1);
            Assert.That(markup.ToString(), Does.Contain("Урист Urist").And.Contain("Привет hello"));
            Assert.That(output.TryGetStyleProperty<Func<string, int, Font?>>(FontTag.StylePropertyFontResolver, out var resolve), Is.True);
            var tags = Client.ResolveDependency<MarkupTagManager>();
            foreach (var (tag, id) in new[]
            {
                ("bold", "DefaultBold"), ("font", "Default"), ("italic", "DefaultItalic"), ("bolditalic", "DefaultBoldItalic"),
            })
            {
                var node = tag is "bold" or "font"
                    ? markup.First(n => n.Name == tag)
                    : FormattedMessage.FromMarkupOrThrow($"[{tag}]Привет hello[/{tag}]").First(n => n.Name == tag);
                var context = new MarkupDrawingContext(output);
                var handler = tags.GetMarkupTagHandler(tag)!;
                handler.PushDrawContext(node, context);
                Assert.That(context.Font.Peek(), Is.SameAs(resolve!(id, 12)), tag);
                var other = new MarkupDrawingContext(new OutputPanel());
                handler.PushDrawContext(node, other);
                Assert.That(other.Font.Peek(), Is.Not.SameAs(context.Font.Peek()), tag);
            }
        });
    }

    // Headless backend has no mouse. Deliver the same down/up events to the actual
    // control; unlike a callback mock this exercises press mode, hit testing and wiring.
    private static void Click(BaseButton button, BoundKeyFunction? function = null)
    {
        button.Measure(new Vector2(120, 40));
        button.Arrange(UIBox2.FromDimensions(button.Position, new Vector2(120, 40)));
        var point = new ScreenCoordinates(button.GlobalPixelPosition + Vector2.One, button.ScreenCoordinates.Window);
        foreach (var (name, state) in new[] { ("KeyBindDown", BoundKeyState.Down), ("KeyBindUp", BoundKeyState.Up) })
        {
            var args = new GUIBoundKeyEventArgs(function ?? EngineKeyFunctions.UIClick, state, point, true, Vector2.One, Vector2.One);
            typeof(BaseButton).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(button, new object[] { args });
        }
    }
}
