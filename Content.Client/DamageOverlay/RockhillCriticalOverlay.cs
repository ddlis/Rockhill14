using System.Numerics;
using Content.Shared.Bed.Sleep;
using Content.Shared.CCVar;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Rockhill;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Client.ResourceManagement;
using Robust.Shared.Configuration;
using Robust.Shared.Enums;
using Robust.Shared.Timing;

namespace Content.Client.DamageOverlay;

/// <summary>Owner-only Redmoon critical marker. It is art, not a control or server command.</summary>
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
    [Dependency] private IConfigurationManager _config = default!;
    [Dependency] private IGameTiming _time = default!;

    private readonly Texture[] _dying;
    private readonly Texture[] _zeth;
    private readonly Texture _unconscious;
    private readonly VectorFont _font;

    public override OverlaySpace Space => OverlaySpace.ScreenSpace;

    public RockhillCriticalOverlay()
    {
        IoCManager.InjectDependencies(this);
        _dying = new Texture[6];
        _zeth = new Texture[5];
        _unconscious = _resources.GetResource<TextureResource>($"{ArtPath}unconscious.png").Texture;
        for (var i = 0; i < _dying.Length; i++)
            _dying[i] = _resources.GetResource<TextureResource>($"{ArtPath}dying-{i}.png").Texture;
        for (var i = 0; i < _zeth.Length; i++)
            _zeth[i] = _resources.GetResource<TextureResource>($"{ArtPath}zeth-{i}.png").Texture;
        _font = new VectorFont(_resources.GetResource<FontResource>("/Fonts/NotoSans/NotoSans-Regular.ttf"), 12);
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (!ReferenceEquals(args.ViewportControl, _eyes.MainViewport) ||
            !_entities.TryGetComponent(_player.LocalEntity, out EyeComponent? eye) || args.Viewport.Eye != eye.Eye ||
            !_entities.TryGetComponent(_player.LocalEntity, out MobStateComponent? state) ||
            !_entities.TryGetComponent(_player.LocalEntity, out RockhillVitalityComponent? anatomy))
            return;

        var presentation = Describe(state.CurrentState, anatomy,
            _entities.HasComponent<SleepingComponent>(_player.LocalEntity));
        if (presentation.Mask < 4)
            return;

        var screen = args.ScreenHandle;
        var bounds = args.ViewportBounds;
        var center = ((Vector2) bounds.TopLeft + bounds.BottomRight) / 2f;
        var scale = Math.Clamp(Math.Min(bounds.Width, bounds.Height) / 480f, 0.6f, 1.5f);
        var artBox = ArtBounds(bounds, presentation.Dying);
        var elapsed = _time.RealTime;
        var reduced = _config.GetCVar(CCVars.ReducedMotion) || _config.GetCVar(CCVars.DisableFlashEffect);
        var (dyingFrame, iconFrame) = Frames(elapsed, reduced);
        if (presentation.Dying)
        {
            screen.DrawTextureRect(_zeth[iconFrame], NecraArtBounds(bounds, artBox));
            screen.DrawTextureRect(_dying[dyingFrame], artBox, TitleTint);
        }
        else
            screen.DrawTextureRect(_unconscious, artBox, TitleTint);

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

    internal static (int Mask, float Opacity, string Hint, bool Dying) Describe(MobState state, RockhillVitalityComponent anatomy, bool sleeping = false)
    {
        if (state != MobState.Critical)
            return (0, 0f, string.Empty, false);

        // Redmoon separates the Dying banner from the reason unconsciousness occurred.
        var dying = anatomy.Health <= 0 || anatomy.BloodAtSurvivalLimit;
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

    internal static (int Title, int Icon) Frames(TimeSpan now, bool reduced)
    {
        if (reduced)
            return (0, 0);

        var seconds = now.TotalSeconds;
        var dying = (int) (seconds * 5) % 6; // DD: six original 0.2-second frames.
        var icon = (seconds % 1.3) switch // zeth: .5/.1/.5/.1/.1 seconds.
        {
            < 0.5 => 0,
            < 0.6 => 1,
            < 1.1 => 2,
            < 1.2 => 3,
            _ => 4,
        };
        return (dying, icon);
    }
}
