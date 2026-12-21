using System.Numerics;
using Content.Client.MainMenu.UI;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Rockhill;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;

namespace Content.Client.DamageOverlay;

public sealed partial class DamageOverlaySystem
{
    private sealed class NecraHitTarget : BaseButton { }
    private NecraHitTarget? _necraHitTarget;
    private Popup? _surrenderDialog;
    private uint _dialogEpisode;

    private bool TryGetDyingOwner(out EntityUid owner, out uint episode)
    {
        owner = _player.LocalEntity.GetValueOrDefault();
        episode = 0;
        if (_player.LocalEntity is null || !TryComp<MobStateComponent>(owner, out var state) ||
            state.CurrentState != MobState.Critical || !TryComp<RockhillVitalityComponent>(owner, out var anatomy) ||
            !anatomy.IsDying || anatomy.SurrenderEpisode == 0)
            return false;

        episode = anatomy.SurrenderEpisode;
        return true;
    }

    private void UpdateSurrenderControl()
    {
        if (!TryGetDyingOwner(out _, out var episode))
        {
            ResetSurrenderControl();
            return;
        }

        if (_surrenderDialog != null && _dialogEpisode != episode)
            _surrenderDialog.Close();
        else if (_surrenderDialog is { } dialog)
            PositionSurrenderDialog(dialog);

        if (_critical.LastNecraHitBounds is not { } hit)
        {
            if (_necraHitTarget != null)
                _necraHitTarget.Visible = false;
            return;
        }

        if (_necraHitTarget == null)
        {
            _necraHitTarget = new NecraHitTarget { Name = "RockhillNecraSurrender", MouseFilter = Control.MouseFilterMode.Stop };
            _necraHitTarget.OnPressed += _ => OpenSurrenderDialog();
            _ui.PopupRoot.AddChild(_necraHitTarget);
            LayoutContainer.SetAnchorPreset(_necraHitTarget, LayoutContainer.LayoutPreset.TopLeft);
        }

        _necraHitTarget.Visible = _surrenderDialog == null;
        var root = _ui.PopupRoot;
        var min = (hit.TopLeft - root.GlobalPixelPosition) / root.UIScale;
        var max = (hit.BottomRight - root.GlobalPixelPosition) / root.UIScale;
        LayoutContainer.SetMarginLeft(_necraHitTarget, min.X);
        LayoutContainer.SetMarginTop(_necraHitTarget, min.Y);
        LayoutContainer.SetMarginRight(_necraHitTarget, max.X);
        LayoutContainer.SetMarginBottom(_necraHitTarget, max.Y);
    }

    private void OpenSurrenderDialog()
    {
        if (_surrenderDialog != null || !TryGetDyingOwner(out var owner, out var episode))
            return;

        var panel = new PanelContainer();
        panel.AddStyleClass("RockhillEntryPanel");
        var content = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 10 };
        panel.AddChild(content);
        var font = new VectorFont(_resources.GetResource<FontResource>("/Fonts/NotoSerif/NotoSerif-Bold.ttf"), 18);
        content.AddChild(new Label
        {
            Text = Loc.GetString("rockhill-surrender-title"), Align = Label.AlignMode.Center,
            FontOverride = font, FontColorOverride = Color.FromHex("#DAC19A"),
        });
        content.AddChild(new Label { Text = Loc.GetString("rockhill-surrender-warning"), Align = Label.AlignMode.Center });
        var actions = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 8 };
        content.AddChild(actions);
        var stay = new Button
        {
            Name = "RockhillSurrenderStay", Text = Loc.GetString("rockhill-surrender-stay"),
            StyleIdentifier = MainMenuControl.StyleIdentifierMainMenu, TextAlign = Label.AlignMode.Center,
            HorizontalExpand = true, MinHeight = 30,
        };
        var surrender = new Button
        {
            Name = "RockhillSurrenderConfirm", Text = Loc.GetString("rockhill-surrender-confirm"),
            StyleIdentifier = MainMenuControl.StyleIdentifierMainMenu, TextAlign = Label.AlignMode.Center,
            HorizontalExpand = true, MinHeight = 30,
        };
        surrender.AddStyleClass("RockhillEntryPrimary");
        actions.AddChild(stay);
        actions.AddChild(surrender);

        var popup = new Popup { Name = "RockhillSurrenderDialog", CloseOnEscape = true };
        popup.AddChild(panel);
        _surrenderDialog = popup;
        _dialogEpisode = episode;
        popup.OnPopupHide += () =>
        {
            _surrenderDialog = null;
            _dialogEpisode = 0;
            popup.Orphan();
        };
        stay.OnPressed += _ => popup.Close();
        surrender.OnPressed += _ =>
        {
            popup.Close();
            if (TryGetDyingOwner(out var currentOwner, out var currentEpisode) &&
                owner == currentOwner && episode == currentEpisode)
                RaiseNetworkEvent(new RockhillSurrenderEvent(GetNetEntity(owner), episode));
        };
        var root = _ui.RootControl.ModalRoot;
        root.AddChild(popup);
        popup.Open();
        PositionSurrenderDialog(popup);
    }

    private void PositionSurrenderDialog(Popup popup)
    {
        var root = _ui.RootControl.ModalRoot;
        popup.Measure(root.Size);
        var position = SurrenderDialogPosition(root.Size, root.GlobalPixelPosition, root.UIScale,
            _critical.LastDyingViewport, popup.DesiredSize);
        PopupContainer.SetPopupOrigin(popup, position);
    }

    internal static Vector2 SurrenderDialogPosition(Vector2 rootSize, Vector2 rootPixelOrigin, float uiScale,
        UIBox2i? dyingViewport, Vector2 dialogSize)
    {
        var available = Vector2.Max(Vector2.Zero, rootSize - dialogSize);
        if (dyingViewport is not { } viewport)
            return available / 2f;

        var viewportCenter = ((Vector2) viewport.TopLeft + viewport.BottomRight) / 2f;
        var artScale = Math.Clamp(Math.Min(viewport.Width, viewport.Height) / 480f, 0.6f, 1.5f);
        // Keep the panel below the Dying glyph and reserve room for any soft-critical hint.
        var belowDyingArt = viewportCenter + new Vector2(0f, 50f * artScale + 8f * uiScale);
        var origin = (belowDyingArt - rootPixelOrigin) / uiScale - new Vector2(dialogSize.X / 2f, 0f);
        return Vector2.Clamp(origin, Vector2.Zero, available);
    }

    private void ResetSurrenderControl()
    {
        _surrenderDialog?.Close();
        _necraHitTarget?.Orphan();
        _necraHitTarget = null;
    }
}
