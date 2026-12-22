using Content.Client.Info;
using Content.Client.Resources;
using Content.Client.UserInterface.Systems.Guidebook;
using Content.Shared.CCVar;
using Content.Shared.Rockhill;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using System.Numerics;
using Robust.Shared.Configuration;
using Robust.Shared.Utility;

namespace Content.Client.Lobby.UI;

public sealed partial class LobbyGui
{
    [Dependency] private IConfigurationManager _configuration = default!;
    [Dependency] private IResourceCache _resources = default!;

    private bool _medievalPresentation;
    private bool _lobbyRoundStarted;
    private bool _lobbyReady;
    private Control _stockPortraitDock = default!;
    private Control _stockSetupDock = default!;
    private float _stockChatMinWidth;
    private string? _stockSetupLabel;
    private string? _stockObserveLabel;
    private Button _medievalRules = default!;
    private Button _medievalGuide = default!;
    private Button _medievalDiscord = default!;
    private DefaultWindow? _projectNewsWindow;
    private readonly RockhillLobbyPalette _lobbyPalette = new();

    private bool IsMedievalFront => _medievalPresentation && DefaultState.Visible;

    private void InitializeMedievalPresentation()
    {
        SetAnchorPreset(MedievalBackdrop, LayoutPreset.Wide);
        SetAnchorPreset(MedievalScene, LayoutPreset.Wide);
        MedievalBackdrop.PanelOverride = new StyleBoxFlat(Color.FromHex("#0E0C0C"));
        MedievalArt.Stretch = TextureRect.StretchMode.KeepAspectCovered;
        MedievalArt.MaxSize = new System.Numerics.Vector2(float.PositiveInfinity);
        MedievalArt.Margin = default;
        MedievalArt.ModulateSelfOverride = Color.FromHex("#413137");
        MedievalArt.HorizontalAlignment = HAlignment.Stretch;
        MedievalArt.VerticalAlignment = VAlignment.Stretch;
        MedievalBackdrop.AddChild(new RockhillLobbyVeil { MouseFilter = MouseFilterMode.Ignore });
        var seal = new RockhillGateSeal { MouseFilter = MouseFilterMode.Ignore };
        MedievalBody.AddChild(seal);
        SetAnchorPreset(seal, LayoutPreset.Wide);
        SetMarginLeft(seal, 318);
        SetAnchorRight(seal, 0.57f);
        SetMarginRight(seal, -8);
        MedievalBrand.FontColorOverride = Color.FromHex("#E6D1B0");
        MedievalNavFrame.PanelOverride = Frame("#1A1514ED", 12);
        SetAnchorPreset(MedievalNavigation, LayoutPreset.LeftWide);
        SetMarginRight(MedievalNavigation, 310);
        MedievalPortraitDock.PanelOverride = Frame("#100D0E", 2);
        _stockPortraitDock = CharacterPreview.ProfilePreviewSpriteView.Parent!;
        MedievalChatIcon.Texture = Icon("chat");
        MedievalChatIcon.Modulate = Color.FromHex("#D5B07D");
        SetAnchorPreset(MedievalChatFrame, LayoutPreset.Wide);
        SetAnchorLeft(MedievalChatFrame, 0.57f);
        MedievalChatFrame.PanelOverride = Frame("#181312F5", 7);
        MedievalOnlineFrame.PanelOverride = Frame("#1B1716F0", 10);
        MedievalActionFrame.PanelOverride = Frame("#1C1615F5", 9);

        _stockSetupDock = CharacterPreview.CharacterSetupButton.Parent!;
        _stockSetupLabel = CharacterPreview.CharacterSetupButton.Text;
        _stockObserveLabel = ObserveButton.Text;
        _stockChatMinWidth = Chat.MinWidth;

        AddNavGlyph(MedievalReadyDock, "gate");
        AddNavGlyph(MedievalCharactersDock, "general");
        AddNavGlyph(MedievalObserveDock, "eye");
        AddNavGlyph(MedievalRulesDock, "scales");
        AddNavGlyph(MedievalGuideDock, "book");
        AddNavGlyph(MedievalNewsDock, "scroll");
        AddNavGlyph(MedievalDiscordDock, "chat");
        _medievalRules = MakeMenuButton(MedievalRulesDock, "rockhill-medieval-lobby-rules");
        _medievalRules.OnPressed += _ => new RulesAndInfoWindow().Open();
        _medievalGuide = MakeMenuButton(MedievalGuideDock, "rockhill-medieval-lobby-guide");
        _medievalGuide.OnPressed += _ => UserInterfaceManager.GetUIController<GuidebookUIController>().ToggleGuidebook();
        _medievalDiscord = MakeMenuButton(MedievalDiscordDock, "rockhill-medieval-lobby-discord");
        _medievalDiscord.OnPressed += _ =>
        {
            if (GetConfiguredDiscord(_configuration.GetCVar(CCVars.InfoLinksDiscord)) is {} link)
                IoCManager.Resolve<IUriOpener>().OpenUri(link);
        };

        var news = MakeMenuButton(MedievalNewsDock, "rockhill-medieval-lobby-news");
        news.Name = "MedievalNewsButton";
        news.OnPressed += _ => OpenProjectNews();
        UpdateMedievalSelectedCharacter(null);
    }

    private Texture Icon(string name) =>
        _resources.GetTexture($"/Textures/Rockhill/Branding/editor-nav/{name}.png");

    private void AddNavGlyph(BoxContainer row, string glyph) =>
        row.AddChild(new TextureRect
        {
            Texture = Icon(glyph),
            MinSize = new Vector2(22, 20),
            VerticalAlignment = VAlignment.Center,
            Stretch = TextureRect.StretchMode.KeepCentered,
            Modulate = Color.FromHex("#D5B07D"),
            MouseFilter = MouseFilterMode.Ignore,
        });

    private static Button MakeMenuButton(BoxContainer dock, string locale)
    {
        var button = new Button
        {
            Text = Loc.GetString(locale),
            HorizontalExpand = true,
            MinHeight = 34,
            TextAlign = Label.AlignMode.Left,
        };
        dock.AddChild(button);
        return button;
    }

    private static void AddProjectNews(BoxContainer target, string title, string text)
    {
        var heading = new Label { Text = Loc.GetString(title) };
        heading.AddStyleClass(RockhillLobbyPalette.Header);
        target.AddChild(heading);
        var description = new RichTextLabel();
        description.SetMessage(FormattedMessage.FromUnformatted(Loc.GetString(text)));
        target.AddChild(description);
    }

    protected override void EnteredTree()
    {
        base.EnteredTree();
        _configuration.OnValueChanged(RockhillGameplayCVars.MedievalMode, SetMedievalPresentation, invokeImmediately: true);
        _configuration.OnValueChanged(CCVars.InfoLinksDiscord, UpdateDiscordLink, invokeImmediately: true);
    }

    protected override void ExitedTree()
    {
        _configuration.UnsubValueChanged(RockhillGameplayCVars.MedievalMode, SetMedievalPresentation);
        _configuration.UnsubValueChanged(CCVars.InfoLinksDiscord, UpdateDiscordLink);
        if (_projectNewsWindow != null)
        {
            _projectNewsWindow.Close();
            _lobbyPalette.SetEnabled(_projectNewsWindow, false);
            _projectNewsWindow = null;
        }
        _lobbyPalette.SetEnabled(this, false);
        base.ExitedTree();
    }

    internal void SetMedievalPresentation(bool medieval)
    {
        if (medieval)
        {
            MedievalArt.Texture ??= _resources.GetResource<TextureResource>("/Textures/Rockhill/Branding/redmoon-startup.png").Texture;
            MedievalBrand.FontOverride ??= new VectorFont(_resources.GetResource<FontResource>(
                "/Fonts/UnifrakturMaguntia/UnifrakturMaguntia-Book.ttf"), 46);
        }

        _medievalPresentation = medieval;
        _lobbyPalette.SetEnabled(this, medieval);
        Background.Visible = !medieval;
        MedievalBackdrop.Visible = medieval;
        CallVoteButton.Visible = !medieval;
        StockInfoHeading.Visible = !medieval;
        ServerInfo.Visible = !medieval;
        StationTime.Visible = !medieval;
        LobbyBackground.Visible = !medieval;
        Chat.SetMedievalLobbyPresentation(medieval);
        ServerName.FontColorOverride = medieval ? Color.FromHex("#E6D1B0") : null;
        StartTime.FontColorOverride = medieval ? Color.FromHex("#E5C99E") : Color.DarkGray;
        StartTime.Align = medieval ? Label.AlignMode.Center : Label.AlignMode.Left;

        foreach (var button in new[] { ReadyButton, CharacterPreview.CharacterSetupButton })
            SetDecoration(button, RockhillLobbyPalette.Primary, medieval);

        SetDecoration(LobbyTimerPill, RockhillLobbyPalette.Timer, medieval);
        SetDecoration(ReadyButton, RockhillLobbyPalette.ReadyAction, medieval);
        ApplyFrontPage();
    }

    private void ApplyFrontPage()
    {
        var front = IsMedievalFront;
        MedievalScene.Visible = front;
        MainContainer.Visible = !front;
        if (!front)
            _projectNewsWindow?.Close();

        var portrait = CharacterPreview.ProfilePreviewSpriteView;
        // Removing a sprite view from the tree destroys its preview entity.
        // Leave it docked while editing so the updated portrait survives the return.
        Dock(portrait, _medievalPresentation ? MedievalPortraitDock : _stockPortraitDock);
        portrait.Scale = new Vector2(_medievalPresentation ? 2 : 4);
        portrait.MaxSize = new Vector2(_medievalPresentation ? 74 : 112);
        if (front)
        {
            Dock(ReadyButton, MedievalReadyDock);
            Dock(ObserveButton, MedievalObserveDock);
            Dock(LobbyTimerPill, MedievalTimerDock);
            Dock(CharacterPreview.CharacterSetupButton, MedievalCharactersDock);
            Dock(AHelpButton, MedievalToolsDock);
            Dock(OptionsButton, MedievalToolsDock);
            Dock(LeaveButton, MedievalToolsDock);
            Dock(Chat, MedievalChatDock);
            Dock(VoteContainer, MedievalVotesDock);
            Chat.MinWidth = 0;
            ReadyButton.HorizontalExpand = ObserveButton.HorizontalExpand = true;
            ReadyButton.MinHeight = 46;
            ObserveButton.MinHeight = 34;
            CharacterPreview.CharacterSetupButton.ToolTip = Loc.GetString("rockhill-lobby-hero-hint");
            ObserveButton.ToolTip = Loc.GetString("rockhill-lobby-observe-hint");
            ReadyButton.TextAlign = ObserveButton.TextAlign = Label.AlignMode.Center;
            CharacterPreview.CharacterSetupButton.HorizontalExpand = true;
            CharacterPreview.CharacterSetupButton.TextAlign = Label.AlignMode.Left;
            CharacterPreview.CharacterSetupButton.MinHeight = 34;
            CharacterPreview.CharacterSetupButton.HorizontalAlignment = HAlignment.Stretch;
            CharacterPreview.CharacterSetupButton.Text = Loc.GetString("rockhill-medieval-lobby-characters");
            ObserveButton.Text = Loc.GetString("rockhill-medieval-lobby-observe");
            LobbyTimerPill.HorizontalExpand = false;
        }
        else
        {
            Dock(ObserveButton, JoinRoundPanel, 0);
            Dock(LobbyTimerPill, JoinRoundPanel, 1);
            Dock(ReadyButton, JoinRoundPanel, 2);
            Dock(CharacterPreview.CharacterSetupButton, _stockSetupDock);
            Dock(AHelpButton, StockToolsDock, 0);
            Dock(OptionsButton, StockToolsDock, 2);
            Dock(LeaveButton, StockToolsDock, 3);
            Dock(Chat, StockChatDock);
            Dock(VoteContainer, TopLeft);
            Chat.MinWidth = _stockChatMinWidth;
            ReadyButton.HorizontalExpand = ObserveButton.HorizontalExpand = false;
            ReadyButton.MinHeight = ObserveButton.MinHeight = 0;
            CharacterPreview.CharacterSetupButton.ToolTip = ObserveButton.ToolTip = null;
            ReadyButton.TextAlign = ObserveButton.TextAlign = Label.AlignMode.Center;
            CharacterPreview.CharacterSetupButton.HorizontalExpand = false;
            CharacterPreview.CharacterSetupButton.TextAlign = Label.AlignMode.Center;
            CharacterPreview.CharacterSetupButton.MinHeight = 0;
            CharacterPreview.CharacterSetupButton.HorizontalAlignment = HAlignment.Center;
            CharacterPreview.CharacterSetupButton.Text = _stockSetupLabel;
            ObserveButton.Text = _stockObserveLabel;
            LobbyTimerPill.HorizontalExpand = true;
        }

        SetLobbyCountdown(StartTime.Text ?? string.Empty);
        UpdateReadyCopy();
    }

    private static void Dock(Control widget, Control target, int? slot = null)
    {
        if (widget.Parent != target)
        {
            widget.Orphan();
            target.AddChild(widget);
        }

        if (slot is {} index && widget.GetPositionInParent() != index && index < target.ChildCount)
            widget.SetPositionInParent(index);
    }

    private static void SetDecoration(Control widget, string style, bool enabled)
    {
        if (enabled)
            widget.AddStyleClass(style);
        else
            widget.RemoveStyleClass(style);
    }

    internal DefaultWindow OpenProjectNews()
    {
        if (_projectNewsWindow == null)
        {
            _projectNewsWindow = new DefaultWindow
            {
                Title = Loc.GetString("rockhill-medieval-lobby-news"),
                TitleClass = RockhillLobbyPalette.Header,
                HeaderClass = RockhillLobbyPalette.NewsHeader,
                SetSize = new Vector2(440, 312),
                MinSize = new Vector2(310, 210),
            };
            var news = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 11 };
            AddProjectNews(news, "rockhill-medieval-lobby-news-roguetest", "rockhill-medieval-lobby-news-roguetest-text");
            AddProjectNews(news, "rockhill-medieval-lobby-news-combat", "rockhill-medieval-lobby-news-combat-text");
            var scroll = new ScrollContainer { HScrollEnabled = false };
            scroll.AddChild(news);
            _projectNewsWindow.Contents.AddChild(scroll);
            _lobbyPalette.SetEnabled(_projectNewsWindow, true);
        }

        if (!_projectNewsWindow.IsOpen)
            _projectNewsWindow.OpenCenteredLeft();
        else
            _projectNewsWindow.SetPositionLast();

        return _projectNewsWindow;
    }

    internal static string? GetConfiguredDiscord(string value)
    {
        // Only show server-configured Discord invites. Check canonical prefixes before
        // passing the link to the engine URI opener; no arbitrary protocol or authority.
        var length = value.StartsWith("https://discord.gg/", StringComparison.OrdinalIgnoreCase)
            ? "https://discord.gg/".Length
            : value.StartsWith("https://discord.com/invite/", StringComparison.OrdinalIgnoreCase)
                ? "https://discord.com/invite/".Length
                : value.StartsWith("https://www.discord.com/invite/", StringComparison.OrdinalIgnoreCase)
                    ? "https://www.discord.com/invite/".Length : 0;
        if (length == 0 || value.Length <= length)
            return null;

        for (var i = length; i < value.Length; i++)
        {
            if (value[i] is not (>= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '-' or '_'))
                return null;
        }

        return value;
    }

    private void UpdateDiscordLink(string value) => MedievalDiscordDock.Visible = GetConfiguredDiscord(value) != null;

    internal void SetLobbyCountdown(string text)
    {
        StartTime.Text = text;
        LobbyTimerPill.Visible = !_medievalPresentation || !string.IsNullOrWhiteSpace(text);
        JoinRoundPanel.HorizontalAlignment = LobbyTimerPill.Visible ? HAlignment.Stretch : HAlignment.Center;
    }

    internal void UpdateMedievalSelectedCharacter(string? name)
    {
        MedievalSelectedCharacter.ToolTip = name;
        MedievalSelectedCharacter.Text = string.IsNullOrWhiteSpace(name)
            ? Loc.GetString("rockhill-medieval-lobby-no-character")
            : name;
    }

    internal void UpdateMedievalGateStatus(int players, int ready, bool started, bool paused, bool youAreReady = false)
    {
        _lobbyRoundStarted = started;
        _lobbyReady = youAreReady;
        MedievalOnline.Text = Loc.GetString("rockhill-medieval-lobby-online", ("players", players));
        GateCounts.Text = started
            ? Loc.GetString("rockhill-medieval-lobby-active-players", ("players", players))
            : Loc.GetString("rockhill-medieval-lobby-counts", ("players", players), ("ready", ready));
        GateState.Text = Loc.GetString(started ? "rockhill-medieval-lobby-in-progress"
            : paused ? "rockhill-medieval-lobby-paused" : "rockhill-medieval-lobby-awaiting");
        UpdateReadyCopy();
    }

    internal void UpdateReadyCopy()
    {
        MedievalNextStep.Text = Loc.GetString(_lobbyRoundStarted ? "rockhill-lobby-enter-hint" :
            _lobbyReady ? "rockhill-lobby-wait-hint" : "rockhill-lobby-ready-hint");
        ReadyButton.ToolTip = _medievalPresentation ? MedievalNextStep.Text : null;
        MedievalReadyStatus.FontColorOverride = Color.FromHex(_lobbyReady || _lobbyRoundStarted ? "#BCD39B" : "#D8BD95");
        MedievalReadyStatus.Text = Loc.GetString(_lobbyRoundStarted
            ? "rockhill-lobby-started" : _lobbyReady
                ? "rockhill-lobby-ready" : "rockhill-lobby-not-ready");

        if (_medievalPresentation)
            ReadyButton.Text = Loc.GetString(_lobbyRoundStarted ? "rockhill-medieval-lobby-action-enter" : _lobbyReady
                ? "rockhill-medieval-lobby-action-unready" : "rockhill-medieval-lobby-action-ready");

    }

    internal static StyleBoxFlat Frame(string color, int pad) => new(Color.FromHex(color))
    {
        BorderColor = Color.FromHex("#81664C"),
        BorderThickness = new Thickness(1),
        ContentMarginLeftOverride = pad,
        ContentMarginRightOverride = pad,
        ContentMarginTopOverride = pad,
        ContentMarginBottomOverride = pad,
    };
}
