using System.Numerics;
using Robust.Client.Graphics;

namespace Content.Client.Lobby.UI;

public sealed partial class HumanoidProfileEditor
{
    private StyleBox? _originalGroupPanel;
    private readonly StyleBox _medievalGroupPanel = LobbyGui.Frame("#211B19", 10);
    private bool _medievalPortraitStyle;
    private string? _stockRotateLeft;
    private string? _stockRotateRight;

    private void ApplyMedievalProfileStyle(bool medieval)
    {
        _originalGroupPanel ??= IdentityGroup.PanelOverride;
        foreach (var group in new[] { IdentityGroup, RandomizerGroup, ProfileHighlight })
            group.PanelOverride = medieval ? _medievalGroupPanel : _originalGroupPanel;

        ApplyMedievalPortraitStyle(medieval);
        SetRockhillEditorEnabled(medieval);
        if (medieval)
            SaveButton.AddStyleClass(RockhillLobbyPalette.Primary);
        else
            SaveButton.RemoveStyleClass(RockhillLobbyPalette.Primary);
    }

    private void ApplyMedievalPortraitStyle(bool medieval)
    {
        if (_medievalPortraitStyle == medieval)
            return;

        _medievalPortraitStyle = medieval;
        PortraitMatte.Visible = medieval;
        PortraitFrame.MinSize = medieval ? new Vector2(184, 218) : Vector2.Zero;
        SpriteView.Scale = new Vector2(8f);
        SpriteView.Margin = medieval ? new Thickness(9, 14, 9, 25) : new Thickness(4);
        PortraitRotateDivider.Visible = !medieval;

        _stockRotateLeft ??= SpriteRotateLeft.Text;
        _stockRotateRight ??= SpriteRotateRight.Text;
        ConfigureArrow(SpriteRotateLeft, "OpenRight", medieval ? "‹" : _stockRotateLeft, "rockhill-medieval-portrait-turn-left");
        ConfigureArrow(SpriteRotateRight, "OpenLeft", medieval ? "›" : _stockRotateRight, "rockhill-medieval-portrait-turn-right");

        void ConfigureArrow(RockhillPortraitRotateButton button, string stockStyle, string? glyph, string tooltip)
        {
            button.Text = glyph;
            button.ToolTip = medieval ? Loc.GetString(tooltip) : null;
            button.MinSize = medieval ? new Vector2(43, 29) : Vector2.Zero;
            button.Margin = medieval ? new Thickness(3, 0) : default;
            button.CanKeyboardFocus = medieval;
            button.KeyboardFocusOnClick = medieval;
            if (medieval)
            {
                button.RemoveStyleClass(stockStyle);
                button.AddStyleClass(RockhillPortraitRotateButton.Rotation);
            }
            else
            {
                button.RemoveStyleClass(RockhillPortraitRotateButton.Rotation);
                button.RemoveStyleClass(RockhillPortraitRotateButton.Focused);
                button.AddStyleClass(stockStyle);
            }
        }
    }
}
