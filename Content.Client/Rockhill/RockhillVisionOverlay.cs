using System.Collections.Generic;
using System.Numerics;
using Content.Shared.Buckle.Components;
using Content.Shared.Movement.Pulling.Systems;
using Robust.Client.GameObjects;
using Robust.Client.UserInterface.CustomControls;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Content.Shared.Bed.Sleep;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Rockhill;
using Content.Shared.Standing;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Client.ResourceManagement;
using Robust.Client.Utility;
using Robust.Shared.Enums;
using Robust.Shared.Timing;

namespace Content.Client.Rockhill;

public sealed class RockhillVisionOverlaySystem : EntitySystem
{
    [Dependency] private IOverlayManager _overlays = default!;
    private RockhillVisionOverlay _overlay = default!;

    public override void Initialize()
    {
        _overlay = new RockhillVisionOverlay();
        _overlays.AddOverlay(_overlay);
    }

    internal void RenderMainViewport(IViewportControl control, IClydeViewport viewport, UIBox2i bounds) =>
        _overlay.RenderMainViewport(control, viewport, bounds);

    internal bool IsActorHidden(EntityUid actor, IViewportControl? viewport) => _overlay.IsActorHidden(actor, viewport);

    internal bool IsActorHiddenInWorld(EntityUid actor, IClydeViewport viewport) => _overlay.IsActorHiddenInWorld(actor, viewport);

    public override void Shutdown()
    {
        _overlays.RemoveOverlay(_overlay);
        base.Shutdown();
    }
}

/// <summary>Rendering only. It is applied after normal wall and entity visibility and never changes the eye or other viewports.</summary>
internal sealed class RockhillVisionOverlay : Overlay
{
    internal const string ArtPath = "/Textures/Rockhill/Hud/redmoon/vision/";
    private static readonly string[] States = ["combat", "left", "right", "both"];
    private const float HalfTurnSeconds = 0.14f;
    private const float HalfNativeImage = 240f;

    [Dependency] private IEntityManager _entities = default!;
    [Dependency] private IPlayerManager _players = default!;
    [Dependency] private IEyeManager _eyes = default!;
    [Dependency] private IResourceCache _resources = default!;

    private readonly SharedTransformSystem _transform;
    private readonly StandingStateSystem _standing;
    private const int NativeSize = 480;
    private readonly byte[][] _blockers = new byte[States.Length][];
    private readonly List<SpriteComponent.Layer> _hiddenLayers = new();
    private readonly HashSet<EntityUid> _hiddenActors = new();
    private IViewportControl? _hiddenActorViewport;
    private IClydeViewport? _renderingViewport;
    private EntityUid? _hiddenActorOwner;
    private readonly SpriteSystem _sprites;
    private readonly Texture[] _masks = new Texture[States.Length];
    // Keep the renderer's quad in managed memory for the client sandbox IL verifier.
    private readonly DrawVertexUV2D[] _vertices = new DrawVertexUV2D[4];
    [Dependency] private IGameTiming _timing = default!;
    private EntityUid? _turnOwner;
    private TimeSpan _turnFrame;
    private float _facing;

    public override OverlaySpace Space => OverlaySpace.ScreenSpace;

    public RockhillVisionOverlay()
    {
        IoCManager.InjectDependencies(this);
        ZIndex = -10; // Let damage text and critical UI draw above the world vision mask.
        _transform = _entities.System<SharedTransformSystem>();
        _standing = _entities.System<StandingStateSystem>();
        _sprites = _entities.System<SpriteSystem>();
        for (var state = 0; state < States.Length; state++)
        {
            _masks[state] = _resources.GetResource<TextureResource>($"{ArtPath}{States[state]}-south.png").Texture;
            using var stream = _resources.ContentFileRead($"{ArtPath}{States[state]}_v-south.png");
            using var source = Image.Load<Rgba32>(stream);
            var alpha = _blockers[state] = new byte[NativeSize * NativeSize];
            // Use the same sandbox-approved image helper as the stock click maps.
            var pixels = source.GetPixelSpan();
            for (var i = 0; i < alpha.Length; i++)
                alpha[i] = pixels[i].A;
        }
    }

    internal static RockhillEyeLoss SelectMask(RockhillEyeLoss eyes, int perception) =>
        perception < 5 ? RockhillEyeLoss.Both : eyes;

    internal static bool CanDrawCone(bool stationaryCamera, bool selfCamera, MobState state, bool down, bool sleeping) =>
        stationaryCamera && selfCamera && state == MobState.Alive && !down && !sleeping;

    internal static UIBox2 NativeMaskSource(UIBox2i view, Vector2 center)
    {
        var radius = MathF.Max(MathF.Max(center.X - view.Left, view.Right - center.X),
            MathF.Max(center.Y - view.Top, view.Bottom - center.Y));
        radius = MathF.Max(1f, radius);
        var topLeft = center - new Vector2(radius);
        var scale = HalfNativeImage / radius;
        return new UIBox2(((Vector2) view.TopLeft - topLeft) * scale, ((Vector2) view.BottomRight - topLeft) * scale);
    }

    internal static float StepFacing(float from, float to, float seconds)
    {
        var delta = MathF.IEEERemainder(to - from, MathF.Tau);
        // Always choose the same side for an exact half turn despite projection roundoff.
        if (MathF.Abs(MathF.Abs(delta) - MathF.PI) < 0.0001f)
            delta = MathF.PI;
        var step = MathF.PI / HalfTurnSeconds * MathF.Max(seconds, 0f);
        return MathF.Abs(delta) <= step ? to : MathF.IEEERemainder(from + MathF.CopySign(step, delta), MathF.Tau);
    }

    internal static DrawVertexUV2D MaskVertex(Vector2 point, Vector2 source, float sin, float cos)
    {
        // Clyde UVs increase upwards. The standalone texture clamps to edge, so
        // intermediate diagonal frames never leave gaps at the viewport corners.
        var x = source.X - HalfNativeImage;
        var y = source.Y - HalfNativeImage;
        var scale = 1f / (2f * HalfNativeImage);
        return new DrawVertexUV2D(point, new Vector2(
            0.5f + (x * cos + y * sin) * scale,
            0.5f - (-x * sin + y * cos) * scale));
    }

    private bool Prepare(IViewportControl control, IClydeViewport viewport, UIBox2i bounds,
        out EntityUid owner, out VisionFrame frame)
    {
        owner = default;
        frame = default;
        if (!ReferenceEquals(control, _eyes.MainViewport))
            return false;

        if (_players.LocalEntity is not { } player ||
            !_entities.HasComponent<RockhillVitalityComponent>(player) ||
            !_entities.TryGetComponent(player, out RockhillCharacterStatsComponent? stats) ||
            !_entities.TryGetComponent(player, out MobStateComponent? state) ||
            !_entities.TryGetComponent(player, out TransformComponent? transform) ||
            !_entities.TryGetComponent(player, out EyeComponent? eye) || !eye.DrawFov ||
            viewport.Eye != eye.Eye || eye.Target is { } target && target != player)
        {
            _turnOwner = null;
            return false;
        }

        owner = player;
        _entities.TryGetComponent(player, out RockhillVisionLossComponent? vision);
        if (vision?.IsBlind == true && state.CurrentState != MobState.Dead)
        {
            _turnOwner = null;
            frame = new VisionFrame(0, default, default, 0f, 1f, true);
            return true;
        }

        if (!CanDrawCone(eye.Offset == Vector2.Zero, true, state.CurrentState, _standing.IsDown(player),
                _entities.HasComponent<SleepingComponent>(player)))
        {
            _turnOwner = null;
            return false;
        }

        var index = (int) SelectMask(vision?.EyesLost ?? RockhillEyeLoss.None, stats.EffectivePerception);
        var actorPosition = _transform.GetWorldPosition(transform);
        var center = control.WorldToScreen(actorPosition);
        var ahead = control.WorldToScreen(actorPosition + _transform.GetWorldRotation(transform).ToWorldVec());
        var projected = ahead - center;
        var facing = MathF.Atan2(-projected.X, projected.Y);
        var now = _timing.FrameStartTime;
        _facing = _turnOwner == player ? StepFacing(_facing, facing, (float) (now - _turnFrame).TotalSeconds) : facing;
        _turnOwner = player;
        _turnFrame = now;
        var (sin, cos) = MathF.SinCos(_facing);
        frame = new VisionFrame(index, center, NativeMaskSource(bounds, center), sin, cos, false);
        return true;
    }

    private readonly record struct VisionFrame(int Index, Vector2 Center, UIBox2 Source, float Sin, float Cos, bool Blind);

    internal static bool BlockedAt(Vector2 uv, byte[] alpha)
    {
        var x = Math.Clamp((int) (uv.X * NativeSize), 0, NativeSize - 1);
        var y = Math.Clamp((int) ((1f - uv.Y) * NativeSize), 0, NativeSize - 1);
        return alpha[y * NativeSize + x] >= 128;
    }

    internal bool IsActorHidden(EntityUid actor, IViewportControl? viewport) =>
        viewport != null && ReferenceEquals(viewport, _hiddenActorViewport) &&
        _hiddenActorOwner != null && _hiddenActorOwner == _players.LocalEntity && _hiddenActors.Contains(actor);

    internal bool IsActorHiddenInWorld(EntityUid actor, IClydeViewport viewport) =>
        ReferenceEquals(viewport, _renderingViewport) && _hiddenActors.Contains(actor);

    internal void RenderMainViewport(IViewportControl control, IClydeViewport viewport, UIBox2i bounds)
    {
        _hiddenActors.Clear();
        _hiddenActorViewport = null;
        _hiddenActorOwner = null;
        if (bounds.Width <= 0 || bounds.Height <= 0 ||
            !Prepare(control, viewport, bounds, out var owner, out var frame) || frame.Blind)
        {
            viewport.Render();
            return;
        }

        _hiddenActorViewport = control;
        _hiddenActorOwner = owner;
        var pulling = _entities.System<PullingSystem>().GetPulling(owner);
        _entities.TryGetComponent(owner, out BuckleComponent? buckle);
        var buckled = buckle?.BuckledTo;
        var mapId = viewport.Eye!.Position.MapId;
        var scale = frame.Source.Width / bounds.Width;
        var screenMatrix = control.GetWorldToScreenMatrix();
        var query = _entities.EntityQueryEnumerator<MobStateComponent, SpriteComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out var sprite, out var xform))
        {
            if (uid == owner || uid == pulling || uid == buckled || xform.MapID != mapId || !sprite.Visible)
                continue;

            var screen = Vector2.Transform(_transform.GetWorldPosition(xform), screenMatrix);
            // Classify at the actor's position; loose world objects have no MobState and are never suppressed.
            var uv = MaskVertex(screen, new Vector2(HalfNativeImage) + (screen - frame.Center) * scale,
                frame.Sin, frame.Cos).UV;
            if (!BlockedAt(uv, _blockers[frame.Index]))
                continue;

            _hiddenActors.Add(uid);
            foreach (var layer in sprite.LayerData)
            {
                if (layer.Visible)
                    _hiddenLayers.Add(layer);
            }
        }

        _renderingViewport = viewport;
        try
        {
            RenderWithHiddenLayers(_sprites, _hiddenLayers, viewport.Render);
        }
        finally
        {
            _renderingViewport = null;
        }
    }

    // The synchronous main viewport render consumes layer visibility immediately; the
    // regular sprite Visible setter instead queues a spatial-tree change for a later frame.
    internal static void RenderWithHiddenLayers(SpriteSystem sprites, List<SpriteComponent.Layer> layers, Action render)
    {
        var changed = 0;
        try
        {
            for (; changed < layers.Count; changed++)
                sprites.LayerSetVisible(layers[changed], false);

            render();
        }
        finally
        {
            for (var i = 0; i < changed; i++)
                sprites.LayerSetVisible(layers[i], true);

            layers.Clear();
        }
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (args.ViewportControl is not { } control ||
            !Prepare(control, args.Viewport, args.ViewportBounds, out _, out var frame))
            return;

        var bounds = args.ViewportBounds;
        var screenBounds = new UIBox2(bounds.TopLeft, bounds.BottomRight);
        if (frame.Blind)
        {
            args.ScreenHandle.DrawRect(screenBounds, Robust.Shared.Maths.Color.Black);
            return;
        }

        // Only the native translucent dimming layer touches terrain. Sprite selection uses
        // the separate opaque blocker with exactly the same single rotated projection.
        var source = frame.Source;
        _vertices[0] = MaskVertex(screenBounds.TopLeft, source.TopLeft, frame.Sin, frame.Cos);
        _vertices[1] = MaskVertex(screenBounds.TopRight, source.TopRight, frame.Sin, frame.Cos);
        _vertices[2] = MaskVertex(screenBounds.BottomLeft, source.BottomLeft, frame.Sin, frame.Cos);
        _vertices[3] = MaskVertex(screenBounds.BottomRight, source.BottomRight, frame.Sin, frame.Cos);
        args.ScreenHandle.DrawPrimitives(DrawPrimitiveTopology.TriangleStrip, _masks[frame.Index], _vertices);
    }
}
