using System.Numerics;
using Content.Shared.Rockhill;
using Robust.Client.UserInterface.Controls;

namespace Content.Client.UserInterface.Systems.Rockhill;

public sealed partial class RockhillRail
{
    private ContainerButton? _skullZone;
    private ContainerButton? _leftEyeZone;
    private ContainerButton? _rightEyeZone;
    private ContainerButton? _mouthZone;
    private ContainerButton? _leftFootZone;
    private ContainerButton? _rightFootZone;
    private ContainerButton? _leftHandZone;
    private ContainerButton? _rightHandZone;

    // Pinned roguehud64 zone_sel hand rectangles; bottom-origin atlas to top-origin UI.
    internal static UIBox2 HandZoneBounds(RockhillHitZone zone, bool female)
    {
        var left = zone == RockhillHitZone.LeftHand;
        return female
            ? UIBox2.FromDimensions(new Vector2(left ? 42 : 19, 43), new Vector2(4, 5))
            : UIBox2.FromDimensions(new Vector2(left ? 47 : 11, 40), new Vector2(7, 9));
    }

    // Pinned roguehud64 zone_sel: male right x17..28 / left x38..49, y1..5;
    // female right x26..32 / left x34..40, y1..7. Convert BYOND's bottom origin.
    internal static UIBox2 FootZoneBounds(RockhillHitZone zone, bool female)
    {
        var left = zone == RockhillHitZone.LeftFoot;
        return female
            ? UIBox2.FromDimensions(new Vector2(left ? 33 : 25, 57), new Vector2(7, 7))
            : UIBox2.FromDimensions(new Vector2(left ? 37 : 16, 59), new Vector2(12, 5));
    }

    // Native male SKULL x29..37/y53..55; female x30..36/y50..52 (BYOND 1-based, bottom origin).
    internal static UIBox2 SkullZoneBounds(bool female) => female
        ? UIBox2.FromDimensions(new Vector2(29, 12), new Vector2(7, 3))
        : UIBox2.FromDimensions(new Vector2(28, 9), new Vector2(9, 3));

    // Pinned roguehud64 zone_sel: BYOND x=34..36 for the figure's left,
    // x=30..32 for its right. y=49..51 (male), 47..49 (female); Y points up.
    internal static UIBox2 EyeZoneBounds(RockhillHitZone zone, bool female) =>
        UIBox2.FromDimensions(new Vector2(zone == RockhillHitZone.LeftEye ? 33 : 29, female ? 15 : 13), new Vector2(3, 3));

    // Pinned roguehud64 zone_sel: BYOND x=32..34, y=42..44 (male), 41..43 (female).
    internal static UIBox2 MouthZoneBounds(bool female) =>
        UIBox2.FromDimensions(new Vector2(31, female ? 21 : 20), new Vector2(3, 3));

    private void InitializeFaceTargets()
    {
        // Append after the ordinary head; the exact face regions override the ordinary head button.
        _skullZone = AddBodyTarget("skull", "skull");
        LayoutContainer.SetAnchorPreset(_skullZone, LayoutContainer.LayoutPreset.TopLeft);
        _rightEyeZone = AddBodyTarget("right-eye", "r_eye");
        _leftEyeZone = AddBodyTarget("left-eye", "l_eye");
        _mouthZone = AddBodyTarget("mouth", "mouth");
        LayoutContainer.SetAnchorPreset(_rightEyeZone, LayoutContainer.LayoutPreset.TopLeft);
        LayoutContainer.SetAnchorPreset(_leftEyeZone, LayoutContainer.LayoutPreset.TopLeft);
        LayoutContainer.SetAnchorPreset(_mouthZone, LayoutContainer.LayoutPreset.TopLeft);
        _leftFootZone = AddBodyTarget("left-foot", "l_foot");
        _rightFootZone = AddBodyTarget("right-foot", "r_foot");
        LayoutContainer.SetAnchorPreset(_leftFootZone, LayoutContainer.LayoutPreset.TopLeft);
        LayoutContainer.SetAnchorPreset(_rightFootZone, LayoutContainer.LayoutPreset.TopLeft);
        _leftHandZone = AddBodyTarget("left-hand", "l_hand");
        _rightHandZone = AddBodyTarget("right-hand", "r_hand");
        LayoutContainer.SetAnchorPreset(_leftHandZone, LayoutContainer.LayoutPreset.TopLeft);
        LayoutContainer.SetAnchorPreset(_rightHandZone, LayoutContainer.LayoutPreset.TopLeft);
        UpdateFaceTargetBounds();
    }

    private void UpdateFaceTargetBounds()
    {
        var scale = _scale > 0f ? _scale : 1f;
        Set(_skullZone, SkullZoneBounds(_femaleBody));
        Set(_rightEyeZone, EyeZoneBounds(RockhillHitZone.RightEye, _femaleBody));
        Set(_leftEyeZone, EyeZoneBounds(RockhillHitZone.LeftEye, _femaleBody));
        Set(_mouthZone, MouthZoneBounds(_femaleBody));
        Set(_leftFootZone, FootZoneBounds(RockhillHitZone.LeftFoot, _femaleBody));
        Set(_rightFootZone, FootZoneBounds(RockhillHitZone.RightFoot, _femaleBody));
        Set(_leftHandZone, HandZoneBounds(RockhillHitZone.LeftHand, _femaleBody));
        Set(_rightHandZone, HandZoneBounds(RockhillHitZone.RightHand, _femaleBody));
        return;

        void Set(ContainerButton? control, UIBox2 bounds)
        {
            if (control == null)
                return;
            LayoutContainer.SetPosition(control, bounds.TopLeft * scale);
            control.SetSize = bounds.Size * scale;
        }
    }
}
