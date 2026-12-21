using System.Numerics;
using Content.Client.Rockhill;
using Content.Shared.DoAfter;
using Content.Shared.Rockhill;
using Content.Shared.Stunnable;
using Content.Client.UserInterface.Systems;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Enums;
using Robust.Client.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.Shared.Utility;
using Robust.Shared.Containers;

namespace Content.Client.DoAfter;

public sealed class DoAfterOverlay : Overlay
{
    private static readonly ProtoId<ShaderPrototype> UnshadedShader = "unshaded";

    private readonly IEntityManager _entManager;
    private readonly IGameTiming _timing;
    private readonly IPlayerManager _player;
    private readonly SharedTransformSystem _transform;
    private readonly MetaDataSystem _meta;
    private readonly ProgressColorSystem _progressColor;
    private readonly SharedContainerSystem _container;
    private readonly SpriteSystem _sprite;

    private readonly Texture _barTexture;
    private readonly Texture[] _rockhillProgressFrames;
    private static readonly TimeSpan RockhillAnimationTime = TimeSpan.FromSeconds(0.5);
    private static readonly Color RockhillCancelledColor = Color.FromHex("#ec9385");
    internal const int RockhillFrameCount = 21;
    internal const int RockhillStackPixels = 6;
    private readonly ShaderInstance _unshadedShader;

    /// <summary>
    ///     Flash time for cancelled DoAfters
    /// </summary>
    private const float FlashTime = 0.125f;

    // Hardcoded width of the progress bar because it doesn't match the texture.
    private const float StartX = 2;
    private const float EndX = 22f;

    // Time after which the doafter will lerp to max alpha.
    private static readonly TimeSpan MaxAlphaTime = TimeSpan.FromSeconds(0.3f);

    // After finishing, how long it takes to fade out to 0 alpha
    private static readonly TimeSpan FadeoutAlphaTime = TimeSpan.FromSeconds(0.2f);

    // Time after which the doafter will lerp to its final y offset.
    private static readonly TimeSpan MaxYPosTime = TimeSpan.FromSeconds(0.5f);

    public override OverlaySpace Space => OverlaySpace.WorldSpaceBelowFOV;

    public DoAfterOverlay(IEntityManager entManager, IPrototypeManager protoManager, IGameTiming timing, IPlayerManager player)
    {
        _entManager = entManager;
        _timing = timing;
        _player = player;
        _transform = _entManager.EntitySysManager.GetEntitySystem<SharedTransformSystem>();
        _meta = _entManager.EntitySysManager.GetEntitySystem<MetaDataSystem>();
        _container = _entManager.EntitySysManager.GetEntitySystem<SharedContainerSystem>();
        _progressColor = _entManager.System<ProgressColorSystem>();
        _sprite = _entManager.System<SpriteSystem>();
        var sprite = new SpriteSpecifier.Rsi(new("/Textures/Interface/Misc/progress_bar.rsi"), "icon");
        _barTexture = _entManager.EntitySysManager.GetEntitySystem<SpriteSystem>().Frame0(sprite);

        _rockhillProgressFrames = new Texture[RockhillFrameCount];
        for (var frame = 0; frame < _rockhillProgressFrames.Length; frame++)
        {
            var specifier = new SpriteSpecifier.Texture(new($"/Textures/Rockhill/Hud/redmoon/progress/prog_bar_{frame * 5}.png"));
            _rockhillProgressFrames[frame] = _sprite.Frame0(specifier);
        }

        _unshadedShader = protoManager.Index(UnshadedShader).Instance();
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        var handle = args.WorldHandle;
        var rotation = args.Viewport.Eye?.Rotation ?? Angle.Zero;
        var xformQuery = _entManager.GetEntityQuery<TransformComponent>();

        // If you use the display UI scale then need to set max(1f, displayscale) because 0 is valid.
        const float scale = 1f;
        var scaleMatrix = Matrix3Helpers.CreateScale(new Vector2(scale, scale));
        var rotationMatrix = Matrix3Helpers.CreateRotation(-rotation);

        var curTime = _timing.CurTime;

        var bounds = args.WorldAABB.Enlarged(5f);
        var localEnt = _player.LocalSession?.AttachedEntity;

        var metaQuery = _entManager.GetEntityQuery<MetaDataComponent>();
        var vision = _entManager.System<RockhillVisionOverlaySystem>();
        var enumerator = _entManager.AllEntityQueryEnumerator<ActiveDoAfterComponent, DoAfterComponent, SpriteComponent, TransformComponent>();
        while (enumerator.MoveNext(out var uid, out _, out var comp, out var sprite, out var xform))
        {
            if (vision.IsActorHiddenInWorld(uid, args.Viewport))
                continue;

            if (xform.MapID != args.MapId)
                continue;

            if (comp.DoAfters.Count == 0)
                continue;

            var worldPosition = _transform.GetWorldPosition(xform, xformQuery);
            if (!bounds.Contains(worldPosition))
                continue;

            // shades the do-after bar if the do-after bar belongs to other players
            // does not shade do-afters belonging to the local player
            if (uid != localEnt)
                handle.UseShader(null);
            else
                handle.UseShader(_unshadedShader);

            // If the entity is paused, we will draw the do-after as it was when the entity got paused.
            var meta = metaQuery.GetComponent(uid);
            var time = meta.EntityPaused
                ? curTime - _meta.GetPauseTime(uid, meta)
                : curTime;

            var worldMatrix = Matrix3Helpers.CreateTranslation(worldPosition);
            var scaledWorld = Matrix3x2.Multiply(scaleMatrix, worldMatrix);
            var matty = Matrix3x2.Multiply(rotationMatrix, scaledWorld);
            handle.SetTransform(matty);

            var useLocalRockhillDots = uid == localEnt && _entManager.HasComponent<RockhillCharacterStatsComponent>(uid);
            var offset = 0f;

            var isInContainer = _container.IsEntityOrParentInContainer(uid, meta, xform);

            foreach (var doAfter in comp.DoAfters.Values)
            {
                // Hide some DoAfters from other players for stealthy actions (ie: thieving gloves)
                var maxAlpha = 1f;
                if (doAfter.Args.Hidden || isInContainer)
                {
                    if (uid != localEnt)
                        continue;

                    // Hints to the local player that this do-after is not visible to other players.
                    maxAlpha = 0.5f;
                }

                var elapsed = time - doAfter.StartTime;

                var alpha = MathHelper.Lerp(0f, maxAlpha, (float)Math.Clamp(elapsed / MaxAlphaTime, 0.0, 1.0));
                // fade out if doafter finished
                if (elapsed >= doAfter.Args.Delay)
                    alpha = MathHelper.Lerp(maxAlpha, 0f, (float)Math.Clamp((elapsed - doAfter.Args.Delay) / FadeoutAlphaTime, 0.0, 1.0));

                // Use the sprite itself if we know its bounds. This means short or tall sprites don't get overlapped
                // by the bar.
                var spriteBounds = _sprite.GetLocalBounds((uid, sprite));
                var yFinished = spriteBounds.Height / 2f + 0.05f;
                var yStart = yFinished / 6f;
                var yOffset = MathHelper.Lerp(yStart, yFinished, Easings.OutSine((float)Math.Clamp(elapsed / MaxYPosTime, 0.0, 1.0)));

                if (UsesRockhillProgress(useLocalRockhillDots, doAfter.Args.Event))
                {
                    var sample = SampleRockhillProgress(elapsed, doAfter.Args.Delay,
                        doAfter.CancelledTime is { } cancelled ? cancelled - doAfter.StartTime : null, maxAlpha);
                    var texture = _rockhillProgressFrames[sample.Frame];
                    var dotPosition = new Vector2(-texture.Width * 0.5f / EyeManager.PixelsPerMeter,
                        yOffset / scale + offset / EyeManager.PixelsPerMeter * scale);
                    var tint = doAfter.CancelledTime == null ? Color.White : RockhillCancelledColor;
                    handle.DrawTexture(texture, dotPosition, tint.WithAlpha(sample.Alpha));
                    offset += RockhillStackPixels / scale;
                    continue;
                }

                // Position above the entity (we've already applied the matrix transform to the entity itself)
                // Offset by the texture size for every do_after we have.
                var position = new Vector2(-_barTexture.Width / 2f / EyeManager.PixelsPerMeter,
                    yOffset / scale + offset / EyeManager.PixelsPerMeter * scale);

                // Draw the underlying bar texture
                handle.DrawTexture(_barTexture, position, Color.White.WithAlpha(alpha));

                Color color;
                float elapsedRatio;

                // if we're cancelled then flick red / off.
                if (doAfter.CancelledTime != null)
                {
                    elapsed = doAfter.CancelledTime.Value - doAfter.StartTime;
                    elapsedRatio = (float)Math.Min(1, elapsed.TotalSeconds / doAfter.Args.Delay.TotalSeconds);
                    var cancelElapsed = (time - doAfter.CancelledTime.Value).TotalSeconds;
                    var flash = Math.Floor(cancelElapsed / FlashTime) % 2 == 0;
                    color = GetProgressColor(0, flash ? alpha : 0);
                }
                else
                {
                    elapsedRatio = (float)Math.Min(1, elapsed.TotalSeconds / doAfter.Args.Delay.TotalSeconds);
                    color = GetProgressColor(elapsedRatio, alpha);
                }

                var xProgress = (EndX - StartX) * elapsedRatio + StartX;
                var box = new Box2(new Vector2(StartX, 3f) / EyeManager.PixelsPerMeter, new Vector2(xProgress, 4f) / EyeManager.PixelsPerMeter);
                box = box.Translated(position);
                handle.DrawRect(box, color);
                offset += _barTexture.Height / scale;
            }
        }
    }

    internal static bool UsesRockhillProgress(bool localRockhill, DoAfterEvent ev) =>
        localRockhill || ev is TryStandDoAfterEvent { RockhillDots: true };

    internal static (int Frame, float Alpha) SampleRockhillProgress(TimeSpan elapsed, TimeSpan duration,
        TimeSpan? cancelledAt, float maxAlpha)
    {
        var stagedElapsed = cancelledAt ?? (elapsed < duration ? elapsed : duration);
        var progress = duration <= TimeSpan.Zero ? 1d : Math.Clamp(stagedElapsed / duration, 0d, 1d);
        // The original rounds to the nearest 5 percent to choose an authored atlas cell.
        var frame = (int) Math.Round(progress * (RockhillFrameCount - 1), MidpointRounding.AwayFromZero);
        var alpha = (float) Math.Clamp(stagedElapsed / RockhillAnimationTime, 0d, 1d);
        var fadeStarts = cancelledAt ?? duration;
        if (elapsed >= fadeStarts)
            alpha *= 1f - (float) Math.Clamp((elapsed - fadeStarts) / RockhillAnimationTime, 0d, 1d);
        return (frame, alpha * maxAlpha);
    }

    public Color GetProgressColor(float progress, float alpha = 1f)
    {
        return _progressColor.GetProgressColor(progress).WithAlpha(alpha);
    }
}
