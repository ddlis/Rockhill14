using Content.Client.Stylesheets;
using Content.Client.UserInterface.Controls;
using Content.Client.UserInterface.Systems.Chat.Controls;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface.RichText;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using static Content.Client.Stylesheets.StylesheetHelpers;

namespace Content.Client.Lobby.UI;

/// <summary>Tags only the active medieval lobby, editor, and their owned dropdowns.</summary>
internal sealed class RockhillLobbyPalette
{
    public const string Scope = "RockhillLobbySkin";
    public const string Primary = "RockhillEntryPrimary";
    public const string Header = "RockhillLobbySection";
    public const string ChatContents = "RockhillLobbyChatContents";
    public const string ReadyAction = "RockhillLobbyReady";
    public const string Timer = "RockhillLobbyTimer";
    public const string NewsHeader = "RockhillLobbyNewsHeader";
    private readonly HashSet<Control> _tagged = new();

    public void SetEnabled(Control root, bool enabled)
    {
        if (enabled)
            Track(root);
        else
            Untrack(root);
    }

    private void Track(Control control)
    {
        if (!_tagged.Add(control))
            return;

        control.AddStyleClass(Scope);
        control.OnChildAdded += Track;
        control.OnChildRemoved += Untrack;
        foreach (var inner in control.Children)
            Track(inner);

        if (control is OptionButton { OptionsScroll.Parent: { } popup })
            Track(popup);
        else if (control is ChannelSelectorButton selector)
            Track(selector.Popup);
        else if (control is ChannelFilterButton filter)
            Track(filter.Popup);
    }

    private void Untrack(Control control)
    {
        if (!_tagged.Remove(control))
            return;

        control.OnChildAdded -= Track;
        control.OnChildRemoved -= Untrack;
        control.RemoveStyleClass(Scope);
        foreach (var inner in control.Children)
            Untrack(inner);

        if (control is OptionButton { OptionsScroll.Parent: { } popup })
            Untrack(popup);
        else if (control is ChannelSelectorButton selector)
            Untrack(selector.Popup);
        else if (control is ChannelFilterButton filter)
            Untrack(filter.Popup);
    }
}

[CommonSheetlet]
public sealed class RockhillLobbySheetlet : Sheetlet<PalettedStylesheet>
{
    private static StyleBoxFlat Box(string fill, string edge, int padding = 0) => new(Color.FromHex(fill))
    {
        BorderColor = Color.FromHex(edge),
        BorderThickness = new Thickness(1),
        ContentMarginLeftOverride = padding,
        ContentMarginRightOverride = padding,
        ContentMarginTopOverride = padding / 2f,
        ContentMarginBottomOverride = padding / 2f,
    };

    public override StyleRule[] GetRules(PalettedStylesheet sheet, object config)
    {
        const string scope = RockhillLobbyPalette.Scope;
        const string primary = RockhillLobbyPalette.Primary;
        var paper = Color.FromHex("#E4D3BC");
        var pale = Color.FromHex("#B5A79B");
        var brass = Color.FromHex("#D1AE7B");
        var normal = Box("#2B2221", "#604B40", 7);
        var hover = Box("#40302C", "#AD8963", 7);
        var selected = Box("#50302D", "#BD9469", 7);
        var disabled = Box("#211C1B", "#443832", 7);
        var action = Box("#632F31", "#AD805D", 7);
        var field = Box("#1B1716", "#695447", 6);
        var inset = Box("#181414", "#4C3C35");
        var lane = Box("#211917", "#624D3E", 4);
        var fill = new StyleBoxFlat(Color.FromHex("#704040"));
        var grip = Box("#A88159", "#BFA07C", 10);
        var rule = new StyleBoxFlat(Color.FromHex("#684842"));
        var chatScroll = new StyleBoxFlat(Color.FromHex("#5B4338")) { ContentMarginLeftOverride = 6 };
        var chatScrollHover = new StyleBoxFlat(Color.FromHex("#806151")) { ContentMarginLeftOverride = 6 };

        var cache = IoCManager.Resolve<IResourceCache>();
        var regular = cache.GetResource<FontResource>("/Fonts/NotoSerif/NotoSerif-Regular.ttf");
        var bold = cache.GetResource<FontResource>("/Fonts/NotoSerif/NotoSerif-Bold.ttf");
        var italic = cache.GetResource<FontResource>("/Fonts/NotoSerif/NotoSerif-Italic.ttf");
        var boldItalic = cache.GetResource<FontResource>("/Fonts/NotoSerif/NotoSerif-BoldItalic.ttf");
        var fonts = new Dictionary<(string Id, int Size), Font>();
        Font? ResolveFont(string id, int size)
        {
            var family = id switch
            {
                FontTag.DefaultFont => regular,
                BoldTag.BoldFont => bold,
                ItalicTag.ItalicFont => italic,
                BoldItalicTag.BoldItalicFont => boldItalic,
                _ => null,
            };
            if (family == null)
                return null;

            if (!fonts.TryGetValue((id, size), out var font))
                fonts[(id, size)] = font = new StackedFont(new VectorFont(family, size), sheet.BaseFont.GetFont(size));
            return font;
        }

        Func<string, int, Font?> resolver = ResolveFont;
        var bodyFont = ResolveFont(FontTag.DefaultFont, 12)!;
        var actionFont = ResolveFont(BoldTag.BoldFont, 12)!;
        var majorFont = ResolveFont(BoldTag.BoldFont, 17)!;
        var sectionFont = ResolveFont(BoldTag.BoldFont, 14)!;
        const string rotate = RockhillPortraitRotateButton.Rotation;
        const string focus = RockhillPortraitRotateButton.Focused;

        return
        [
            E<ContainerButton>().Class(scope).Class(ContainerButton.StyleClassButton).Box(normal).Modulate(Color.White),
            E<ContainerButton>().Class(scope).Class(ContainerButton.StyleClassButton).PseudoNormal().Modulate(Color.White),
            E<ContainerButton>().Class(scope).Class(ContainerButton.StyleClassButton).PseudoHovered().Box(hover).Modulate(Color.White),
            E<ContainerButton>().Class(scope).Class(ContainerButton.StyleClassButton).PseudoPressed().Box(selected).Modulate(Color.White),
            E<ContainerButton>().Class(scope).Class(ContainerButton.StyleClassButton).PseudoDisabled().Box(disabled).Modulate(Color.White),
            E<ContainerButton>().Class(scope).Class(ContainerButton.StyleClassButton).Class(primary).Box(action),
            E<ContainerButton>().Class(scope).Class(ContainerButton.StyleClassButton).Class(primary).PseudoHovered().Box(
                Box("#7A3B3B", "#DEB381", 7)),
            E<ContainerButton>().Class(scope).Class(ContainerButton.StyleClassButton).Class(primary).PseudoPressed().Box(
                Box("#412423", "#DDB27B", 7)),
            E<ContainerButton>().Class(scope).Class(ContainerButton.StyleClassButton).Class(primary).PseudoDisabled().Box(disabled),
            E<ContainerButton>().Class(scope).Class(ContainerButton.StyleClassButton).Class(StyleClass.Negative).Box(
                Box("#422726", "#8A5850", 7)),
            E<ContainerButton>().Class(scope).Class(ContainerButton.StyleClassButton).Class(StyleClass.Negative).PseudoHovered().Box(hover),
            E<ContainerButton>().Class(scope).Class(ContainerButton.StyleClassButton).Class(StyleClass.Negative).PseudoDisabled().Box(disabled),
            E<ContainerButton>().Class(scope).Class(ContainerButton.StyleClassButton)
                .ParentOf(E<Label>()).Font(bodyFont),
            E<ContainerButton>().Class(scope).Class(ContainerButton.StyleClassButton).Class("ButtonBig")
                .ParentOf(E<Label>()).Font(actionFont),
            E<ContainerButton>().Class(scope).Class(ContainerButton.StyleClassButton).Class(primary)
                .ParentOf(E<Label>()).Font(actionFont),
            E<ContainerButton>().Class(scope).Class(ContainerButton.StyleClassButton).Class(primary)
                .Class(RockhillLobbyPalette.ReadyAction).PseudoPressed().Box(Box("#39422E", "#A7A478", 7)),
            E<RockhillPortraitRotateButton>().Class(scope).Class(rotate).Class(ContainerButton.StyleClassButton)
                .Box(Box("#29201D", "#785D46", 7)).Modulate(Color.White),
            E<RockhillPortraitRotateButton>().Class(scope).Class(rotate).Class(ContainerButton.StyleClassButton)
                .PseudoHovered().Box(Box("#433029", "#C59B6F", 7)).Modulate(Color.White),
            E<RockhillPortraitRotateButton>().Class(scope).Class(rotate).Class(ContainerButton.StyleClassButton)
                .Class(focus).Box(Box("#382923", "#CEAC7D", 7)).Modulate(Color.White),
            E<RockhillPortraitRotateButton>().Class(scope).Class(rotate).Class(ContainerButton.StyleClassButton)
                .PseudoPressed().Box(Box("#4F2E26", "#D2A574", 7)).Modulate(Color.White),
            E<RockhillPortraitRotateButton>().Class(scope).Class(rotate).Class(ContainerButton.StyleClassButton)
                .Class(focus).PseudoPressed().Box(Box("#4F2E26", "#E2BB83", 7)).Modulate(Color.White),
            E<RockhillPortraitRotateButton>().Class(scope).Class(rotate).Class(ContainerButton.StyleClassButton)
                .PseudoDisabled().Box(Box("#211B18", "#4F4037", 7)).Modulate(Color.White),
            E<RockhillPortraitRotateButton>().Class(scope).Class(rotate).Class(ContainerButton.StyleClassButton)
                .Class(focus).PseudoDisabled().Box(Box("#211B18", "#4F4037", 7)).Modulate(Color.White),
            E<RockhillPortraitRotateButton>().Class(scope).Class(rotate).Class(ContainerButton.StyleClassButton)
                .ParentOf(E<Label>()).Font(majorFont).FontColor(brass),
            E<RockhillPortraitRotateButton>().Class(scope).Class(rotate).Class(ContainerButton.StyleClassButton)
                .PseudoDisabled().ParentOf(E<Label>()).FontColor(pale),
            E<Label>().Class(scope).Font(bodyFont).FontColor(paper),
            E<Label>().Class(scope).Class("RockhillEntryCaption").Font(actionFont).FontColor(brass),
            E<Label>().Class(scope).Class(StyleClass.LabelHeadingBigger).Font(majorFont),
            E<Label>().Class(scope).Class(StyleClass.LabelSubHeading).Font(ResolveFont(ItalicTag.ItalicFont, 13)!),
            E<Label>().Class(scope).Class(StyleClass.LabelSubText).Font(ResolveFont(FontTag.DefaultFont, 10)!),
            E<Label>().Class(scope).Class(StyleClass.LabelKeyText).Font(actionFont),
            E<RichTextLabel>().Class(scope).Font(bodyFont).Prop(FontTag.StylePropertyFontResolver, resolver),
            E<OutputPanel>().Class(RockhillLobbyPalette.ChatContents).Font(bodyFont)
                .Prop(FontTag.StylePropertyFontResolver, resolver),
            E<PanelContainer>().Class(scope).Class(RockhillLobbyPalette.Timer).Panel(Box("#181413", "#6E5542", 8)),
            E<PanelContainer>().Class(scope).Class(RockhillLobbyPalette.Timer).ParentOf(E<Label>())
                .Font(actionFont),
            E<StripeBack>().Class(scope).Prop(StripeBack.StylePropertyBackground, Box("#1F1917", "#65493E")),
            E<Label>().Class(scope).Class(StyleClass.LabelHeading).Font(sectionFont).FontColor(Color.FromHex("#D9A6A0")),
            E<Label>().Class(scope).Class(RockhillLobbyPalette.Header).Font(sectionFont).FontColor(Color.FromHex("#D9A6A0")),
            E<ContainerButton>().Class(scope).PseudoDisabled().ParentOf(E<Label>()).FontColor(pale),
            E<LineEdit>().Class(scope).Prop(LineEdit.StylePropertyStyleBox, field)
                .Prop(LineEdit.StylePropertyCursorColor, brass).Prop(LineEdit.StylePropertySelectionColor, Color.FromHex("#704846"))
                .Font(bodyFont).FontColor(paper),
            E<LineEdit>().Class(scope).Pseudo(LineEdit.StylePseudoClassPlaceholder).FontColor(pale),
            E<TextEdit>().Class(scope).Prop(TextEdit.StylePropertyCursorColor, brass)
                .Prop(TextEdit.StylePropertySelectionColor, Color.FromHex("#704846")).Font(bodyFont).FontColor(paper),
            E<TabContainer>().Class(scope).Prop(TabContainer.StylePropertyPanelStyleBox, inset)
                .Prop(TabContainer.StylePropertyTabStyleBox, selected).Prop(TabContainer.StylePropertyTabStyleBoxInactive, lane)
                .Prop(TabContainer.stylePropertyTabFontColor, paper).Prop(TabContainer.StylePropertyTabFontColorInactive, pale)
                .Font(bodyFont),
            E<Slider>().Class(scope).Prop(Slider.StylePropertyBackground, lane)
                .Prop(Slider.StylePropertyForeground, new StyleBoxFlat(Color.Transparent))
                .Prop(Slider.StylePropertyFill, fill).Prop(Slider.StylePropertyGrabber, grip),
            E<ScrollBar>().Class(scope).Prop(ScrollBar.StylePropertyGrabber, grip),
            E<OutputPanel>().Class(RockhillLobbyPalette.ChatContents).ParentOf(E<VScrollBar>())
                .Prop(ScrollBar.StylePropertyGrabber, chatScroll),
            E<OutputPanel>().Class(RockhillLobbyPalette.ChatContents).ParentOf(E<VScrollBar>().PseudoHovered())
                .Prop(ScrollBar.StylePropertyGrabber, chatScrollHover),
            E<OutputPanel>().Class(RockhillLobbyPalette.ChatContents).ParentOf(E<VScrollBar>().PseudoPressed())
                .Prop(ScrollBar.StylePropertyGrabber, chatScrollHover),
            E<PanelContainer>().Class(scope).Class(OptionButton.StyleClassOptionsBackground).Panel(inset),
            E<PanelContainer>().Class(scope).Class(DefaultWindow.StyleClassWindowPanel).Panel(inset).Modulate(Color.White),
            E<PanelContainer>().Class(scope).Class(RockhillLobbyPalette.NewsHeader)
                .Panel(Box("#2A1E1B", "#7C5F49", 3)).Modulate(Color.White),
            E<PanelContainer>().Class(scope).Class("BackgroundDark").Panel(inset).Modulate(Color.White),
            E<PanelContainer>().Class(scope).Class("BackgroundPanel").Panel(inset).Modulate(Color.White),
            E<PanelContainer>().Class(scope).Class("highlight").Panel(rule).Modulate(Color.White),
            E<Separator>().Class(scope).Prop(Separator.StylePropertyColor, Color.FromHex("#86615A")),
        ];
    }
}
