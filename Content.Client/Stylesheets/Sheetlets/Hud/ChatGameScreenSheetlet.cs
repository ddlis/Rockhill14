using Content.Client.UserInterface.Screens;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.RichText;
using static Content.Client.Stylesheets.StylesheetHelpers;

namespace Content.Client.Stylesheets.Sheetlets.Hud;

[CommonSheetlet]
public sealed class ChatGameScreenSheetlet : Sheetlet<PalettedStylesheet>
{
    public override StyleRule[] GetRules(PalettedStylesheet sheet, object config)
    {
        var cache = IoCManager.Resolve<IResourceCache>();
        var regular = cache.GetResource<FontResource>("/Fonts/NotoSerif/NotoSerif-Regular.ttf");
        var bold = cache.GetResource<FontResource>("/Fonts/NotoSerif/NotoSerif-Bold.ttf");
        var italic = cache.GetResource<FontResource>("/Fonts/NotoSerif/NotoSerif-Italic.ttf");
        var boldItalic = cache.GetResource<FontResource>("/Fonts/NotoSerif/NotoSerif-BoldItalic.ttf");
        var serif = new VectorFont(regular, 12);
        var fonts = new Dictionary<(string Id, int Size), Font>();
        Font? ResolveJournalFont(string id, int size)
        {
            var resource = id switch
            {
                FontTag.DefaultFont => regular,
                BoldTag.BoldFont => bold,
                ItalicTag.ItalicFont => italic,
                BoldItalicTag.BoldItalicFont => boldItalic,
                _ => null,
            };
            if (resource == null)
                return null;
            if (!fonts.TryGetValue((id, size), out var font))
                fonts[(id, size)] = font = new VectorFont(resource, size);
            return font;
        }
        Func<string, int, Font?> resolver = ResolveJournalFont;
        return
        [
            E<OutputPanel>().Class("RockhillJournal").Font(serif).Prop(FontTag.StylePropertyFontResolver, resolver),
            E<LineEdit>().Class("RockhillJournal").Font(serif).Prop("font-color", Color.FromHex("#AD9EB4")),
            E()
                .Class(SeparatedChatGameScreen.StyleClassChatContainer)
                .Panel(new StyleBoxFlat(sheet.SecondaryPalette.Background)),
            E<OutputPanel>()
                .Class(SeparatedChatGameScreen.StyleClassChatOutput)
                .Panel(new StyleBoxFlat(sheet.SecondaryPalette.BackgroundDark)),
        ];
    }
}
