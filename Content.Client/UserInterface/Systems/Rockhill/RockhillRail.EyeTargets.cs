using System.Numerics;
using Content.Shared.Rockhill;
using Robust.Client.UserInterface.Controls;

namespace Content.Client.UserInterface.Systems.Rockhill;

public sealed partial class RockhillRail
{
    private ContainerButton? _leftEyeZone;
    private ContainerButton? _rightEyeZone;
    private ContainerButton? _mouthZone;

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
        _rightEyeZone = AddBodyTarget("right-eye", "r_eye");
        _leftEyeZone = AddBodyTarget("left-eye", "l_eye");
        _mouthZone = AddBodyTarget("mouth", "mouth");
        LayoutContainer.SetAnchorPreset(_rightEyeZone, LayoutContainer.LayoutPreset.TopLeft);
        LayoutContainer.SetAnchorPreset(_leftEyeZone, LayoutContainer.LayoutPreset.TopLeft);
        LayoutContainer.SetAnchorPreset(_mouthZone, LayoutContainer.LayoutPreset.TopLeft);
        UpdateFaceTargetBounds();
    }

    private void UpdateFaceTargetBounds()
    {
        var scale = _scale > 0f ? _scale : 1f;
        Set(_rightEyeZone, EyeZoneBounds(RockhillHitZone.RightEye, _femaleBody));
        Set(_leftEyeZone, EyeZoneBounds(RockhillHitZone.LeftEye, _femaleBody));
        Set(_mouthZone, MouthZoneBounds(_femaleBody));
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
