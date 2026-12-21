using System.Numerics;
using System.Text;
using System.Linq;
using Robust.Client.Graphics;
using Content.Client.Lobby.UI;
using Content.Client.UserInterface.Systems.Chat.Widgets;
using Content.Server.Tips;
using Content.Shared.Chat;
using Content.Shared.GameTicking;
using Robust.Shared.Localization;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests.Rockhill;

public sealed class RockhillLobbyPresentationTest : GameTest
{
    [Test]
    [RunOnSide(Side.Client)]
    public void MedievalSkinKeepsExistingLobbyControlsAndRestoresDevStyle()
    {
        using var lobby = new LobbyGui();
        lobby.RightSide.SetWidth = 400;
        lobby.CharacterPreview.SetLoaded(true);
        var ready = lobby.ReadyButton;
        var setup = lobby.CharacterPreview.CharacterSetupButton;
        var banner = lobby.FindControl<BoxContainer>("MedievalScene");
        var stock = lobby.Background;
        var backdrop = lobby.FindControl<PanelContainer>("MedievalBackdrop");
        var callVote = lobby.FindControl<ContainerButton>("CallVoteButton");
        Assert.That(callVote.Visible, Is.True);

        Assert.That(stock.Visible, Is.True);
        Assert.That(backdrop.Visible, Is.False);
        Assert.That(banner.Visible, Is.False);
        Assert.That(ready.StyleIdentifier, Is.Null);
        Assert.That(setup.StyleIdentifier, Is.Null);

        lobby.SetMedievalPresentation(true);
        Assert.That(stock.Visible, Is.False);
        Assert.That(backdrop.Visible, Is.True);
        Assert.That(banner.Visible, Is.True);
        Assert.That(ready.StyleClasses, Does.Contain("RockhillEntryPrimary"));
        Assert.That(setup.StyleClasses, Does.Contain("RockhillEntryPrimary"));
        Assert.That(lobby.StartTime, Is.SameAs(lobby.FindControl<Label>("StartTime")));
        Assert.That(setup.Parent?.Name, Is.EqualTo("MedievalCharactersDock"));
        Assert.That(lobby.Chat.Parent?.Name, Is.EqualTo("MedievalChatDock"));
        Assert.That(ready.Parent?.Name, Is.EqualTo("MedievalReadyDock"));
        Assert.That(lobby.ObserveButton.Parent?.Name, Is.EqualTo("MedievalObserveDock"));
        Assert.That(lobby.OptionsButton.Parent?.Name, Is.EqualTo("MedievalToolsDock"));
        Assert.That(lobby.FindControl<BoxContainer>("MedievalDiscordDock").Visible, Is.False);
        Assert.That(LobbyGui.GetConfiguredDiscord("https://discord.gg/example"), Is.Not.Null);
        Assert.That(LobbyGui.GetConfiguredDiscord("https://discord.gg.other.example/path"), Is.Null);
        Assert.That(lobby.OptionsButton.StyleClasses, Does.Contain(RockhillLobbyPalette.Scope));
        Assert.That(callVote.Visible, Is.False);
        Assert.That(lobby.ServerInfo.Visible, Is.False);
        Assert.That(lobby.StationTime.Visible, Is.False);
        Assert.That(lobby.FindControl<BoxContainer>("MedievalGateCard").Visible, Is.True);
        Assert.That(lobby.FindControl<BoxContainer>("MedievalNewsDock").Children.OfType<Button>().Single().Visible, Is.True);
        lobby.UpdateMedievalGateStatus(players: 3, ready: 2, started: false, paused: true);
        Assert.That(lobby.FindControl<Label>("GateCounts").Text,
            Is.EqualTo(Loc.GetString("rockhill-medieval-lobby-counts", ("players", 3), ("ready", 2))));
        Assert.That(lobby.FindControl<Label>("GateState").Text,
            Is.EqualTo(Loc.GetString("rockhill-medieval-lobby-paused")));
        Assert.That(lobby.Chat.ChatWindowPanel.PanelOverride, Is.TypeOf<StyleBoxFlat>());
        lobby.UpdateMedievalSelectedCharacter("Марена");
        Assert.That(lobby.FindControl<Label>("MedievalSelectedCharacter").Text, Is.EqualTo("Марена"));
        Assert.That(lobby.FindControl<Label>("MedievalOnline").Text,
            Is.EqualTo(Loc.GetString("rockhill-medieval-lobby-online", ("players", 3))));
        Assert.That(lobby.FindControl<BoxContainer>("MedievalChatDock").Visible, Is.True);
        lobby.UpdateMedievalGateStatus(3, 2, started: false, paused: false, youAreReady: true);
        Assert.That(ready.Text, Is.EqualTo(Loc.GetString("rockhill-medieval-lobby-action-unready")));
        lobby.UpdateMedievalGateStatus(3, 2, started: true, paused: false);
        Assert.That(ready.Text, Is.EqualTo(Loc.GetString("rockhill-medieval-lobby-action-enter")));
        lobby.UpdateMedievalGateStatus(3, 2, started: false, paused: false);
        Assert.That(ready.Text, Is.EqualTo(Loc.GetString("rockhill-medieval-lobby-action-ready")));
        var timer = lobby.FindControl<PanelContainer>("LobbyTimerPill");
        Assert.That(timer.Visible, Is.False);
        lobby.SetLobbyCountdown("Starts in 0:50");
        Assert.That(timer.Visible, Is.True);
        lobby.SetLobbyCountdown(string.Empty);
        Assert.That(timer.Visible, Is.False);
        Assert.That(timer.Parent?.Name, Is.EqualTo("MedievalTimerDock"));
        Assert.That(lobby.ObserveButton.Visible, Is.True);
        Assert.That(ready.Visible, Is.True);
        lobby.SetLobbyCountdown("Starts in 0:30");
        Assert.That(timer.Visible, Is.True);
        timer.ForceRunStyleUpdate();
        Assert.That(timer.TryGetStyleProperty<StyleBox>(PanelContainer.StylePropertyPanel, out var timerStyle), Is.True);
        Assert.That(timerStyle, Is.TypeOf<StyleBoxFlat>());
        Assert.That(lobby.StartTime.Align, Is.EqualTo(Label.AlignMode.Center));

        var readyLabel = ready.Children.OfType<Label>().Single();
        readyLabel.ForceRunStyleUpdate();
        Assert.That(readyLabel.TryGetStyleProperty<Font>(Label.StylePropertyFont, out var readyFont), Is.True);
        Assert.That(readyFont, Is.TypeOf<StackedFont>());
        foreach (var ch in "ЖЩёЙAZaz09")
            Assert.That(((StackedFont) readyFont!).Stack[0].GetCharMetrics(new Rune(ch), 1f, fallback: false), Is.Not.Null, ch.ToString());

        ready.ForceRunStyleUpdate();
        Assert.That(ready.TryGetStyleProperty<StyleBox>(ContainerButton.StylePropertyStyleBox, out var unready), Is.True);
        ready.Pressed = true;
        ready.ForceRunStyleUpdate();
        Assert.That(ready.TryGetStyleProperty<StyleBox>(ContainerButton.StylePropertyStyleBox, out var flagged), Is.True);
        Assert.That(((StyleBoxFlat) unready!).BackgroundColor, Is.EqualTo(Color.FromHex("#632F31")));
        Assert.That(((StyleBoxFlat) flagged!).BackgroundColor, Is.EqualTo(Color.FromHex("#39422E")));
        ready.Pressed = false;

        var dropdown = new OptionButton();
        lobby.RightSide.AddChild(dropdown);
        dropdown.AddItem("Dynamic entry");
        Assert.That(dropdown.OptionsScroll.StyleClasses, Does.Contain(RockhillLobbyPalette.Scope));
        Assert.That(dropdown.OptionsScroll.Children.OfType<BoxContainer>().Single().Children
            .OfType<BoxContainer>().Single().Children.OfType<Button>().Single().StyleClasses,
            Does.Contain(RockhillLobbyPalette.Scope));
        foreach (var button in new[] { ready, setup, lobby.OptionsButton })
        {
            button.ForceRunStyleUpdate();
            Assert.That(button.TryGetStyleProperty<StyleBox>(ContainerButton.StylePropertyStyleBox, out var box), Is.True);
            Assert.That(box, Is.TypeOf<StyleBoxFlat>());
        }

        dropdown.Orphan();
        Assert.That(dropdown.OptionsScroll.StyleClasses, Does.Not.Contain(RockhillLobbyPalette.Scope));

        foreach (var size in new[] { new Vector2(1280, 720), new Vector2(1920, 1080) })
        {
            lobby.Measure(size);
            lobby.Arrange(UIBox2.FromDimensions(Vector2.Zero, size));
            AssertUsable(ready, size);
            AssertUsable(setup, size);
            AssertUsable(lobby.OptionsButton, size);
            AssertUsable(lobby.LeaveButton, size);
            var chatFrame = lobby.FindControl<PanelContainer>("MedievalChatFrame");
            TestContext.Progress.WriteLine($"Lobby {size.X}x{size.Y}: chat frame {chatFrame.Size}, chat {lobby.Chat.Size}.");
            Assert.That(chatFrame.Width, Is.InRange(size.X * 0.40f, size.X * 0.45f));
            Assert.That(lobby.Chat.Height, Is.GreaterThan(size.Y * 0.62f));
            Assert.That(chatFrame.Height, Is.EqualTo(lobby.FindControl<LayoutContainer>("MedievalBody").Height).Within(1));
            Assert.That(setup.GlobalPosition.X, Is.LessThan(size.X / 2));
            Assert.That(ready.GlobalPosition.X, Is.LessThan(size.X / 2));
            Assert.That(lobby.FindControl<Label>("GateCounts").GlobalPosition.Y, Is.GreaterThan(size.Y / 2));
        }

        lobby.SetMedievalPresentation(false);
        Assert.That(lobby.ReadyButton, Is.SameAs(ready));
        Assert.That(lobby.ServerInfo.Visible, Is.True);
        Assert.That(lobby.StationTime.Visible, Is.True);
        Assert.That(lobby.FindControl<BoxContainer>("MedievalScene").Visible, Is.False);
        Assert.That(lobby.Chat.ChatWindowPanel.PanelOverride, Is.Null);
        Assert.That(timer.StyleClasses, Does.Not.Contain(RockhillLobbyPalette.Timer));
        Assert.That(lobby.StartTime.Align, Is.EqualTo(Label.AlignMode.Left));
        lobby.SetLobbyCountdown(string.Empty);
        Assert.That(timer.Visible, Is.True, "Dev retains its stock spacing.");
        Assert.That(lobby.CharacterPreview.Parent?.Name, Is.EqualTo("StockCharacterDock"));
        Assert.That(lobby.Chat.Parent?.Name, Is.EqualTo("StockChatDock"));
        Assert.That(ready.Parent?.Name, Is.EqualTo("JoinRoundPanel"));
        Assert.That(lobby.OptionsButton.StyleClasses, Does.Not.Contain(RockhillLobbyPalette.Scope));
        Assert.That(callVote.Visible, Is.True);
        Assert.That(lobby.CharacterPreview.CharacterSetupButton, Is.SameAs(setup));
        Assert.That(stock.Visible, Is.True);
        Assert.That(backdrop.Visible, Is.False);
        Assert.That(ready.StyleIdentifier, Is.Null);
        Assert.That(setup.StyleIdentifier, Is.Null);
        Assert.That(ready.StyleClasses, Does.Not.Contain("RockhillEntryPrimary"));
        Assert.That(setup.StyleClasses, Does.Not.Contain("RockhillEntryPrimary"));

        static void AssertUsable(Button button, Vector2 size)
        {
            Assert.That(button.Visible, Is.True);
            Assert.That(button.Width, Is.GreaterThan(0));
            Assert.That(button.Height, Is.GreaterThan(0));
            Assert.That(button.GlobalPosition.X, Is.InRange(0, size.X - button.Width));
            Assert.That(button.GlobalPosition.Y, Is.InRange(0, size.Y - button.Height));
        }
    }
    [Test]
    [RunOnSide(Side.Client)]
    public void MedievalLobbyChatWarmsOnlyUnstyledOocAndServerMessages()
    {
        Assert.That(ChatBox.GetMessageColor(ChatChannel.OOC, null, medieval: true), Is.EqualTo(Color.FromHex("#CCB6A4")));
        Assert.That(ChatBox.GetMessageColor(ChatChannel.OOC, null, medieval: false), Is.Not.EqualTo(Color.FromHex("#CCB6A4")));
        Assert.That(ChatBox.GetMessageColor(ChatChannel.AdminAlert, null, medieval: true),
            Is.EqualTo(ChatBox.GetMessageColor(ChatChannel.AdminAlert, null, medieval: false)));
        Assert.That(ChatBox.GetMessageColor(ChatChannel.Server, Color.Crimson, medieval: true), Is.EqualTo(Color.Crimson));
    }

    [Test]
    [RunOnSide(Side.Server)]
    public void OnlyTheAutomaticPreRoundMedievalTipIsSuppressed()
    {
        Assert.That(TipsSystem.SuppressAutomaticTip(true, GameRunLevel.PreRoundLobby), Is.True);
        Assert.That(TipsSystem.SuppressAutomaticTip(false, GameRunLevel.PreRoundLobby), Is.False);
        Assert.That(TipsSystem.SuppressAutomaticTip(true, GameRunLevel.InRound), Is.False);
        Assert.That(TipsSystem.SuppressAutomaticTip(true, GameRunLevel.PostRound), Is.False);
    }
}
