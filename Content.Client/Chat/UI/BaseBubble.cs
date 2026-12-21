using System.Numerics;
using Content.Shared.Speech;
using Robust.Client.Graphics;
using Robust.Client.GameObjects;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Configuration;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Client.Chat.UI;

// TODO - this control needs a lot of optimization.
// A lot of this is predictable and can have a lot less dependency injection and less TryComps
public abstract partial class BaseBubble : Control
{
    [Dependency] protected IEyeManager EyeManager = default!;
    [Dependency] protected IEntityManager EntityManager = default!;
    [Dependency] protected IConfigurationManager ConfigManager = default!;
    private readonly TransformSystem TransformSystem = default!;

    /// <summary>
    ///     The distance in world space to offset the speech bubble from the center of the entity.
    ///     i.e. greater -> higher above the mob's head.
    /// </summary>
    protected const float EntityVerticalOffset = 0.5f;

    public float VerticalOffset { get; set; }
    protected float VerticalOffsetAchieved;

    public Vector2 ContentSize { get; protected set; }
    protected UIBox2 ProjectedPixelBounds { get; private set; }

    protected readonly EntityUid SenderEntity;

    protected BaseBubble(EntityUid senderEntity)
    {
        IoCManager.InjectDependencies(this);
        SenderEntity = senderEntity;
        TransformSystem = EntityManager.System<TransformSystem>();
        RectClipContent = true;
    }

    /// <summary>
    ///     Updates positioning and visibility of the bubble.
    /// </summary>
    protected bool TryUpdateBubblePosition(FrameEventArgs args)
    {
        // Lerp to our new vertical offset if it's been modified.
        if (MathHelper.CloseToPercent(VerticalOffsetAchieved - VerticalOffset, 0, 0.1))
        {
            VerticalOffsetAchieved = VerticalOffset;
        }
        else
        {
            VerticalOffsetAchieved = MathHelper.Lerp(VerticalOffsetAchieved, VerticalOffset, 10 * args.DeltaSeconds);
        }

        var eye = EyeManager.CurrentEye;
        if (Parent is not { Window: { } window } parent ||
            !EntityManager.TryGetComponent<TransformComponent>(SenderEntity, out var xform) ||
            xform.MapID == MapId.Nullspace ||
            xform.MapID != eye.Position.MapId)
        {
            Modulate = Color.White.WithAlpha(0);
            return false;
        }

        var baseOffset = 0f;

        if (EntityManager.TryGetComponent<SpeechComponent>(SenderEntity, out var speech))
            baseOffset = speech.SpeechBubbleOffset;

        var offset = (-eye.Rotation).ToWorldVec() * -(EntityVerticalOffset + baseOffset);
        var worldPos = TransformSystem.GetWorldPosition(xform) + offset;

        var windowPos = EyeManager.MapToScreen(new MapCoordinates(worldPos, xform.MapID));
        if (!windowPos.IsValid || windowPos.Window != window.Id)
        {
            Modulate = Color.White.WithAlpha(0);
            return false;
        }

        // Projection includes the viewport's physical window offset; LayoutContainer
        // positions its children relative to itself. Convert before dividing for UI scale,
        // or the dock/split offset gets applied again when the bubble is drawn.
        var lowerCenter = parent.GetLocalPosition(windowPos) / UIScale;
        var screenPos = lowerCenter - new Vector2(ContentSize.X / 2, ContentSize.Y + VerticalOffsetAchieved);
        // Round to nearest 0.5
        screenPos = (screenPos * 2).Rounded() / 2;
        LayoutContainer.SetPosition(this, screenPos);

        var height = MathF.Ceiling(MathHelper.Clamp(lowerCenter.Y - screenPos.Y, 0, ContentSize.Y));
        SetHeight = height;
        ProjectedPixelBounds = UIBox2.FromDimensions((Vector2) parent.GlobalPixelPosition + screenPos * UIScale,
            new Vector2(ContentSize.X, height) * UIScale);
        return true;
    }
}
