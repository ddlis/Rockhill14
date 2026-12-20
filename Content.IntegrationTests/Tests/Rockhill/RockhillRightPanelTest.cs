using System.Linq;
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

    [Test]
    public async Task SelfInspectionUsesActualRailControls()
    {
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
            Assert.That(chat.History.Count, Is.EqualTo(before), "Left heart is not self-inspection.");
            Click(left);
            Assert.That(chat.History.Count, Is.EqualTo(before), "Left body click selects even without combat mode.");
            Click(right, EngineKeyFunctions.UIRightClick);
            Assert.That(chat.History.Count, Is.EqualTo(before + 1));
            Assert.That(chat.History[^1].Msg.Channel, Is.EqualTo(ChatChannel.Visual));
            Assert.That(chat.History[^1].Msg.Message, Does.Contain(Loc.GetString("rockhill-rail-zone-right-eye")));
            Assert.That(chat.History[^1].Msg.Message, Does.Not.Contain(Loc.GetString("rockhill-rail-zone-left-eye")));
            Click(heart, EngineKeyFunctions.UIRightClick);
            Assert.That(chat.History.Count, Is.EqualTo(before + 2));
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
