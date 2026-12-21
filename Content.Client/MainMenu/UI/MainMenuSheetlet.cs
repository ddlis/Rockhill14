using Content.Client.Stylesheets;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using static Content.Client.Stylesheets.StylesheetHelpers;

namespace Content.Client.MainMenu.UI;

[CommonSheetlet]
public sealed class MainMenuSheetlet : Sheetlet<PalettedStylesheet>
{
    private static StyleBoxFlat Frame(string fill, string edge, int insetX, int insetY) => new(Color.FromHex(fill))
    {
        BorderColor = Color.FromHex(edge),
        BorderThickness = new Thickness(1),
        ContentMarginLeftOverride = insetX,
        ContentMarginRightOverride = insetX,
        ContentMarginTopOverride = insetY,
        ContentMarginBottomOverride = insetY,
    };

    public override StyleRule[] GetRules(PalettedStylesheet sheet, object config)
    {
        var resources = IoCManager.Resolve<IResourceCache>();
        var regular = new VectorFont(resources.GetResource<FontResource>("/Fonts/NotoSerif/NotoSerif-Regular.ttf"), 12);
        var bold = new VectorFont(resources.GetResource<FontResource>("/Fonts/NotoSerif/NotoSerif-Bold.ttf"), 13);
        var text = Color.FromHex("#E9DECD");
        var gold = Color.FromHex("#DAC19A");
        const string id = MainMenuControl.StyleIdentifierMainMenu;
        const string primary = "RockhillEntryPrimary";
        const string field = MainMenuControl.StyleIdentifierEntryField;
        return
        [
            E<PanelContainer>().Class("RockhillEntryPanel").Panel(Frame("#191717", "#77614C", 15, 11)),
            E<PanelContainer>().Class("RockhillEntryRule").Panel(new StyleBoxFlat(Color.FromHex("#755D46"))),
            E<Label>().Class("RockhillEntryCaption").Font(regular).FontColor(gold),
            E<LineEdit>().Identifier(field).Box(Frame("#100F10", "#584B43", 6, 3)).Font(regular).FontColor(text)
                .Prop(LineEdit.StylePropertyCursorColor, gold).Prop(LineEdit.StylePropertySelectionColor, Color.FromHex("#74524D")),
            E<LineEdit>().Identifier(field).Class(MainMenuControl.StyleClassEntryFocus).Box(Frame("#171415", "#CAAD7C", 6, 3)),
            E<LineEdit>().Identifier(field).Pseudo(LineEdit.StylePseudoClassPlaceholder).FontColor(Color.FromHex("#A4988B")),
            E<Button>().Identifier(id).Box(Frame("#2B2525", "#62534A", 8, 3)).Modulate(Color.White),
            E<Button>().Identifier(id).PseudoHovered().Box(Frame("#3A3030", "#AE9271", 8, 3)).Modulate(Color.White),
            E<Button>().Identifier(id).PseudoPressed().Box(Frame("#201C1C", "#D1B48A", 8, 3)).Modulate(Color.White),
            E<Button>().Identifier(id).Class(primary).Box(Frame("#563030", "#A18460", 8, 3)),
            E<Button>().Identifier(id).Class(primary).PseudoHovered().Box(Frame("#70403C", "#DEC297", 8, 3)),
            E<Button>().Identifier(id).Class(primary).PseudoPressed().Box(Frame("#422424", "#CDAA79", 8, 3)),
            E<Button>().Identifier(id).Class(primary).PseudoDisabled().Box(Frame("#282526", "#514847", 8, 3)).Modulate(Color.White),
            E<Button>().Identifier(id).ParentOf(E<Label>()).Font(regular).FontColor(text),
            E<Button>().Identifier(id).Class(primary).ParentOf(E<Label>()).Font(bold).FontColor(Color.FromHex("#F5EAD4")),
            E<Button>().Identifier(id).Class(primary).PseudoDisabled().ParentOf(E<Label>()).FontColor(Color.FromHex("#A69D92")),
            E<Button>().Identifier(id).Class(StyleClass.Positive).ParentOf(E<Label>()).FontColor(gold),
        ];
    }
}
