using System.Numerics;
using Content.Shared.Bed.Sleep;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Rockhill;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Client.ResourceManagement;
using Robust.Shared.Enums;
using Robust.Shared.Timing;

namespace Content.Client.DamageOverlay;

/// <summary>Owner-only Redmoon critical marker.</summary>
internal sealed class RockhillCriticalOverlay : Overlay
{
    internal const float DyingArtScale = 1.2f;
    private const float NecraArtScale = 1.7f;
    // Alpha bounds of the five untouched 480x480 zeth frames. Anchor the visible foot,
    // not the center of the transparent canvas, so the enlarged icon never moves into the title.
    private static readonly Vector2 NecraArtAnchor = new(239.5f / 480f, 221f / 480f);
    private const float NecraArtTop = 187f / 480f;
    internal const string ArtPath = "/Textures/Rockhill/Hud/redmoon/critical/";
    private static readonly Color TitleTint = Color.FromHex("#efd2d6");
    private static readonly Color HintTint = Color.FromHex("#e3dcdb");

    [Dependency] private IEntityManager _entities = default!;
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private IEyeManager _eyes = default!;
    [Dependency] private IResourceCache _resources = default!;
    [Dependency] private IGameTiming _time = default!;

    private readonly Texture _dying;
    private readonly Texture _zeth;
    private readonly Texture _unconscious;
    private readonly VectorFont _font;
    private readonly RockhillDyingClock _dyingClock = new();

    internal UIBox2? LastNecraHitBounds { get; private set; }
    internal UIBox2i? LastDyingViewport { get; private set; }

    public override OverlaySpace Space => OverlaySpace.ScreenSpace;

    public RockhillCriticalOverlay()
    {
        IoCManager.InjectDependencies(this);
        _dying = _resources.GetResource<TextureResource>($"{ArtPath}dying-0.png").Texture;
        _zeth = _resources.GetResource<TextureResource>($"{ArtPath}zeth-0.png").Texture;
        _unconscious = _resources.GetResource<TextureResource>($"{ArtPath}unconscious.png").Texture;
        _font = new VectorFont(_resources.GetResource<FontResource>("/Fonts/NotoSans/NotoSans-Regular.ttf"), 12);
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (!ReferenceEquals(args.ViewportControl, _eyes.MainViewport))
            return;
        LastNecraHitBounds = null;
        LastDyingViewport = null;
        if (_player.LocalEntity is not {} actor ||
            !_entities.TryGetComponent(actor, out EyeComponent? eye) || args.Viewport.Eye != eye.Eye ||
            !_entities.TryGetComponent(actor, out MobStateComponent? state) ||
            !_entities.TryGetComponent(actor, out RockhillVitalityComponent? anatomy))
        {
            _dyingClock.Advance(null, _time.RealTime);
            return;
        }

        var presentation = Describe(state.CurrentState, anatomy,
            _entities.HasComponent<SleepingComponent>(actor));
        var elapsed = _dyingClock.Advance(presentation.Dying ? actor : null, _time.RealTime);
        if (presentation.Mask < 4)
            return;

        var screen = args.ScreenHandle;
        var bounds = args.ViewportBounds;
        var center = ((Vector2) bounds.TopLeft + bounds.BottomRight) / 2f;
        var scale = Math.Clamp(Math.Min(bounds.Width, bounds.Height) / 480f, 0.6f, 1.5f);
        var artBox = ArtBounds(bounds, presentation.Dying);
        if (presentation.Dying)
        {
            var art = SampleDyingArt(bounds, artBox, elapsed);
            LastNecraHitBounds = NecraHitBounds(art.IconBounds);
            LastDyingViewport = bounds;
            screen.DrawTextureRect(_zeth, art.IconBounds);
            screen.DrawTextureRect(_dying, artBox, art.TitleColor);
        }
        else
            screen.DrawTextureRect(_unconscious, artBox, TitleTint);

        if (!ShouldShowHint(presentation.Hint))
            return;

        var hint = Loc.GetString(presentation.Hint);
        var textScale = Math.Clamp(scale, 0.75f, 1.2f);
        var width = screen.GetDimensions(_font, hint, textScale).X;
        var available = Math.Max(1f, bounds.Width - 18f);
        if (width > available)
        {
            textScale *= available / width;
            width = available;
        }

        screen.DrawString(_font, center + new Vector2(-width / 2f, (presentation.Dying ? 36f : 32f) * scale), hint, textScale, HintTint, TextOutline.Default);
    }

    internal static bool ShouldShowHint(string hint) =>
        hint != "rockhill-critical-unconscious";

    internal static UIBox2 ArtBounds(UIBox2i bounds, bool dying)
    {
        var scale = Math.Clamp(Math.Min(bounds.Width, bounds.Height) / 480f, 0.6f, 1.5f);
        var size = new Vector2(480f * scale * (dying ? DyingArtScale : 1f));
        var center = ((Vector2) bounds.TopLeft + bounds.BottomRight) / 2f;
        return UIBox2.FromDimensions(center - size / 2f, size);
    }

    internal static UIBox2 NecraArtBounds(UIBox2i viewport, UIBox2 titleArt)
    {
        var anchor = titleArt.TopLeft + titleArt.Size * NecraArtAnchor;
        var iconHeight = titleArt.Height * (NecraArtAnchor.Y - NecraArtTop);
        var availableHeight = Math.Max(0f, anchor.Y - viewport.Top - 4f);
        var scale = Math.Clamp(availableHeight / iconHeight, 0.01f, NecraArtScale);
        var size = titleArt.Size * scale;
        return UIBox2.FromDimensions(anchor - size * NecraArtAnchor, size);
    }

    internal static (Color TitleColor, UIBox2 IconBounds) SampleDyingArt(UIBox2i viewport, UIBox2 titleArt, TimeSpan elapsed)
    {
        // Tint a single opaque white glyph; its shape and alpha stay unchanged throughout the pulse.
        var redAmount = SmoothCycle(elapsed, 1.8);
        return (new Color(1f, 1f - redAmount, 1f - redAmount, 1f), FloatingNecraArtBounds(viewport, titleArt, elapsed));
    }

    internal static UIBox2 FloatingNecraArtBounds(UIBox2i viewport, UIBox2 titleArt, TimeSpan elapsed)
    {
        var icon = NecraArtBounds(viewport, titleArt);

        // All native Necra frames are the same raster translated vertically; one stable pose
        // with fractional position avoids stepping twice on top of the simulated levitation.
        var lift = NecraLiftLimit(viewport, titleArt, icon) * SmoothCycle(elapsed, 1.6);
        return UIBox2.FromDimensions(icon.TopLeft - new Vector2(0f, lift), icon.Size);
    }

    private static float NecraLiftLimit(UIBox2i viewport, UIBox2 titleArt, UIBox2 icon) =>
        Math.Clamp(icon.Top + icon.Height * NecraArtTop - viewport.Top - 4f, 0f, 8f * titleArt.Height / (480f * DyingArtScale));

    internal static bool BubbleOverlapsDyingArt(UIBox2i viewport, UIBox2 bubble)
    {
        var title = ArtBounds(viewport, dying: true);
        var icon = NecraArtBounds(viewport, title);
        var lift = NecraLiftLimit(viewport, title, icon);
        // Bounds of nontransparent pixels, including the whole floating sweep and a small safety margin.
        var titlePixels = PixelBounds(title, 204f, 235f, 281f, 263f, 0f);
        var iconPixels = PixelBounds(icon, 232f, 187f, 247f, 221f, lift);
        return bubble.Intersects(titlePixels) || bubble.Intersects(iconPixels);
    }

    internal static UIBox2 NecraHitBounds(UIBox2 art)
    {
        var scale = art.Width / 480f;
        return new UIBox2(art.Left + 232f * scale, art.Top + 187f * scale,
            art.Left + 247f * scale, art.Top + 221f * scale);
    }

    private static UIBox2 PixelBounds(UIBox2 art, float left, float top, float right, float bottom, float lift)
    {
        const float margin = 5f;
        var scale = art.Width / 480f;
        return new UIBox2(art.Left + left * scale - margin, art.Top + top * scale - lift - margin,
            art.Left + right * scale + margin, art.Top + bottom * scale + margin);
    }

    internal static (int Mask, float Opacity, string Hint, bool Dying) Describe(MobState state, RockhillVitalityComponent anatomy, bool sleeping = false)
    {
        if (state != MobState.Critical)
            return (0, 0f, string.Empty, false);

        // Redmoon separates the Dying banner from the reason unconsciousness occurred.
        var dying = anatomy.IsDying;
        if (!anatomy.SoftCritical || sleeping)
            return (10, 0.88f, "rockhill-critical-unconscious", dying);

        // The pinned source tightens the dark tunnel in four-point vitality bands.
        var vitality = anatomy.Health.Float();
        var mask = vitality switch
        {
            <= -24f => 10,
            <= -20f => 9,
            <= -16f => 8,
            <= -12f => 7,
            <= -8f => 6,
            <= -4f => 5,
            _ => 4,
        };
        return (mask, 0.64f, anatomy.NeckTraumaPreventsCrawl
            ? "rockhill-critical-whisper-only" : "rockhill-critical-crawl-and-whisper", dying);
    }

    private static float SmoothCycle(TimeSpan elapsed, double period)
    {
        var phase = Math.Max(0d, elapsed.TotalSeconds) % period / period;
        return (float) ((1d - Math.Cos(phase * Math.Tau)) * 0.5d);
    }
}

/// <summary>Fullscreen art begins at frame zero each time it appears for an actor.</summary>
internal sealed class RockhillDyingClock
{
    private EntityUid? _actor;
    private TimeSpan _startedAt;

    public TimeSpan Advance(EntityUid? actor, TimeSpan now)
    {
        if (actor != _actor)
        {
            _actor = actor;
            _startedAt = now;
        }
        return actor.HasValue ? now - _startedAt : TimeSpan.Zero;
    }
}
