using System.Linq;
using System.Numerics;
using Content.Client.Chat.UI;
using Content.Client.UserInterface.Controls;
using Content.Client.UserInterface.Screens;
using Content.Client.UserInterface.Systems.Chat;
using Content.Client.UserInterface.Systems.Rockhill;
using Content.Client.Viewport;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server.Chat.Systems;
using Content.Shared.CCVar;
using Content.Shared.Chat;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests.Rockhill;

public sealed class RockhillSpeechBubbleTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    [TestCase("Default", typeof(DefaultGameScreen), 1f)]
    [TestCase("Separated", typeof(SeparatedChatGameScreen), 1.5f)]
    public async Task SpeechAndTypingStayAnchoredToTheActualSpeakerWithOrWithoutDock(
        string layout, Type screenType, float uiScale)
    {
        await AddAtmosphere();
        await SpawnTarget("MobHuman");
        await Client.WaitPost(() =>
        {
            var cfg = Client.ResolveDependency<IConfigurationManager>();
            cfg.SetCVar(CCVars.UILayout, layout);
            cfg.SetCVar(CCVars.ChatEnableFancyBubbles, true);
            cfg.SetCVar(CVars.ResAutoScaleEnabled, false);
            cfg.SetCVar(CVars.DisplayUIScale, uiScale);
        });
        await RunTicks(12);

        var currentViewport = default(IViewportControl)!;
        await Client.WaitPost(() =>
        {
            var eye = Client.ResolveDependency<IEyeManager>();
            var screen = Client.ResolveDependency<IUserInterfaceManager>().ActiveScreen!;
            var viewport = screen.GetWidget<MainViewport>()!.Viewport;
            currentViewport = eye.MainViewport;
            eye.MainViewport = new HeadlessProjection(viewport, eye);
        });

        await Server.WaitPost(() =>
        {
            var chat = Server.System<ChatSystem>();
            chat.TrySendInGameICMessage(SPlayer, "Speech from the player", InGameICChatType.Speak, false);
            chat.TrySendInGameICMessage(STarget!.Value, "Speech from their neighbour", InGameICChatType.Speak, hideChat: true);
        });
        await RunSeconds(0.6f);

        var dock = default(RockhillRail)!;
        var root = default(LayoutContainer)!;
        var preview = default(PreviewBubble)!;
        var oldDockLeft = 0;
        await Client.WaitAssertion(() =>
        {
            var ui = Client.ResolveDependency<IUserInterfaceManager>();
            var screen = ui.ActiveScreen!;
            Assert.That(screen.GetType(), Is.EqualTo(screenType));
            var world = screen.FindControl<LayoutContainer>("ViewportContainer");
            root = world.Children.OfType<LayoutContainer>().Single(container => container.Children.OfType<SpeechBubble>().Any());
            var host = layout == "Separated" ? screen.FindControl<LayoutContainer>("WorldAndRail") : screen;
            dock = host.Children.OfType<RockhillRail>().Single();

            oldDockLeft = root.GlobalPixelPosition.X;
            Assert.That(oldDockLeft, Is.GreaterThan(100), "The test must cover a non-zero pixel origin.");
            Assert.That(root.UIScale, Is.EqualTo(uiScale).Within(0.01));
            Assert.That(screen.GetWidget<MainViewport>()!.Viewport.PresentationZoom, Is.EqualTo(1.2f));
            CheckBothSpeakers(root);

            preview = new PreviewBubble(CPlayer);
            root.AddChild(preview);
            preview.UpdateText("Draft preview");

            // Suppressing the bubble and having no source must still take precedence.
            var chat = ui.GetUIController<ChatUIController>();
            Assert.That(chat.History.Any(entry => entry.Msg.Message.Contains("Speech from the player")), Is.True);
            Assert.That(chat.History.Any(entry => entry.Msg.Message.Contains("Speech from their neighbour")), Is.False,
                "An above-head-only line remains excluded from the chat log.");
            chat.ProcessChatMessage(new ChatMessage(ChatChannel.Local, "No bubble", "No bubble",
                CEntMan.GetNetEntity(CPlayer), null), speechBubble: false);
            chat.ProcessChatMessage(new ChatMessage(ChatChannel.Local, "No speaker", "No speaker",
                NetEntity.Invalid, null));
        });

        await RunTicks(8);
        await Client.WaitAssertion(() =>
        {
            CheckBothSpeakers(root);
            CheckAnchor(preview, CPlayer);

            dock.FindControl<Button>("RailToggle").Pressed = false;
        });
        await RunTicks(8);
        await Client.WaitAssertion(() =>
        {
            Assert.That(root.GlobalPixelPosition.X, Is.LessThan(oldDockLeft - 100));
            Assert.That(Client.ResolveDependency<IUserInterfaceManager>().ActiveScreen!
                .GetWidget<MainViewport>()!.Viewport.PresentationZoom, Is.EqualTo(1f));
            CheckBothSpeakers(root);
            CheckAnchor(preview, CPlayer);
            preview.Orphan();
            Client.ResolveDependency<IEyeManager>().MainViewport = currentViewport;
        });
    }

    private void CheckBothSpeakers(LayoutContainer root)
    {
        var bubbles = root.Children.OfType<SpeechBubble>()
            .OrderBy(bubble => bubble.GlobalPixelPosition.X)
            .ToArray();
        Assert.That(bubbles, Has.Length.EqualTo(2));
        Assert.That(bubbles.All(bubble => bubble is FancyTextSpeechBubble && bubble.Visible && bubble.Modulate.A > 0), Is.True);

        var speakers = new[] { CPlayer, CTarget!.Value }
            .OrderBy(uid => Project(uid).X)
            .ToArray();
        Assert.That(Vector2.Distance(Project(speakers[0]), Project(speakers[1])), Is.GreaterThan(15f),
            "Two distinct speakers, not just a fixed point in the viewport.");
        CheckAnchor(bubbles[0], speakers[0]);
        CheckAnchor(bubbles[1], speakers[1]);
    }

    // ClydeHeadless's render target returns (0, 0) for every world point. Supply
    // a camera-to-pixel matrix while retaining the real dock, viewport bounds,
    // active eye, window, layout, chat flow, and actual bubble positioning code.
    private sealed class HeadlessProjection(ScalingViewport viewport, IEyeManager eye) : IViewportControl
    {
        public IClydeWindow Window => viewport.Window!;

        public Matrix3x2 GetLocalToScreenMatrix()
        {
            var box = viewport.GetDrawBox();
            return Matrix3x2.CreateScale(box.Size / (Vector2) viewport.ViewportSize)
                * Matrix3x2.CreateTranslation(viewport.GlobalPixelPosition + box.TopLeft);
        }

        public Matrix3x2 GetWorldToScreenMatrix()
        {
            eye.CurrentEye.GetViewMatrix(out var camera, Vector2.One);
            return camera * Matrix3x2.CreateScale(EyeManager.PixelsPerMeter, -EyeManager.PixelsPerMeter)
                * Matrix3x2.CreateTranslation((Vector2) viewport.ViewportSize / 2f)
                * GetLocalToScreenMatrix();
        }

        public Vector2 WorldToScreen(Vector2 map) => Vector2.Transform(map, GetWorldToScreenMatrix());
        public MapCoordinates ScreenToMap(Vector2 coords) => viewport.ScreenToMap(coords);
        public MapCoordinates PixelToMap(Vector2 coords) => viewport.PixelToMap(coords);
    }

    private Vector2 Project(EntityUid uid) => Client.ResolveDependency<IEyeManager>()
        .WorldToScreen(Client.System<TransformSystem>().GetWorldPosition(uid));

    private void CheckAnchor(BaseBubble bubble, EntityUid speaker)
    {
        var actualCenterX = bubble.GlobalPixelPosition.X + bubble.ContentSize.X * bubble.UIScale / 2f;
        var target = Project(speaker);
        Assert.That(actualCenterX, Is.EqualTo(target.X).Within(2f),
            "The visual global center of the bubble must land over its speaking entity, not the dock offset.");
        Assert.That(bubble.GlobalPixelPosition.Y, Is.LessThan(target.Y),
            "The text and name must be above the speaker.");
    }
}