using System.Numerics;
using Content.Shared.Rockhill;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Shared.Timing;

namespace Content.Client.UserInterface.Systems.Rockhill;

/// <summary>Original Redmoon wounds and active-bleed frames on the owner's body portrait.</summary>
public sealed class RockhillWoundMarks : Control
{
    private const float ArtSize = 64f;
    private const int ZoneCount = (int) RockhillHitZone.RightEye + 1;
    private static readonly (RockhillHitZone Zone, string Part, int Frames)[] Regions =
    [
        (RockhillHitZone.Head, "head", 4),
        (RockhillHitZone.Chest, "chest", 5),
        (RockhillHitZone.RightArm, "r_arm", 5),
        (RockhillHitZone.LeftArm, "l_arm", 4),
        (RockhillHitZone.RightLeg, "r_leg", 5),
        (RockhillHitZone.LeftLeg, "l_leg", 5),
    ];

    private sealed record RegionArt(Texture? Wound, Texture?[] Bleed);

    private readonly RockhillWoundVisual[] _wounds = new RockhillWoundVisual[ZoneCount];
    private readonly byte[] _opacity = new byte[ZoneCount];
    private readonly RegionArt[] _male;
    private readonly RegionArt[] _female;
    private readonly Texture? _unlocalizedArt;
    private ushort _bleedingZones;
    private bool _showUnlocalized;
    private bool _useFemale;
    private double _elapsed;
    private float _examRemaining;
    private ushort _examRegions;

    internal void BeginSelfExam(RockhillVitalityComponent anatomy)
    {
        _examRegions = 0;
        foreach (var zone in Enum.GetValues<RockhillHitZone>())
        {
            if (anatomy.GetWoundOpacity(zone) == 0 && !anatomy.HasFracture(zone) &&
                !anatomy.HasDislocation(zone) && !anatomy.IsBleedingAt(zone) &&
                anatomy.GetWoundVisual(zone).Severity == RockhillWoundSeverity.None)
                continue;
            // The six original silhouettes group the precise face sites on the head.
            var region = zone == RockhillHitZone.Stomach ? RockhillHitZone.Chest :
                zone >= RockhillHitZone.Neck ? RockhillHitZone.Head : zone;
            _examRegions |= (ushort) (1 << (int) region);
        }
        _examRemaining = _examRegions != 0 ? 1.2f : 0f;
    }

    internal int ExamOpacityAt(RockhillHitZone zone) =>
        (_examRegions & (1 << (int) zone)) != 0 ? (int) (255 * Math.Clamp(_examRemaining / 0.45f, 0f, 1f)) : 0;

    public RockhillWoundMarks()
    {
        Name = "BodyWounds";
        MouseFilter = MouseFilterMode.Ignore;
        RectClipContent = true;

        var resources = IoCManager.Resolve<IResourceCache>();
        _male = Load(resources, 'm');
        _female = Load(resources, 'f');
        // The fallback is a genuine blood pixel motif drawn in the margin, not a claimed wound site.
        if (_male[1].Bleed[1] is { } original)
            _unlocalizedArt = new AtlasTexture(original, UIBox2.FromDimensions(new Vector2(34, 27), new Vector2(5, 5)));
    }

    private static RegionArt[] Load(IResourceCache resources, char sex)
    {
        var art = new RegionArt[Regions.Length];
        for (var i = 0; i < Regions.Length; i++)
        {
            var region = Regions[i];
            var frames = new Texture?[region.Frames];
            for (var frame = 0; frame < frames.Length; frame++)
            {
                if (resources.TryGetResource<TextureResource>(
                        $"/Textures/Rockhill/Hud/redmoon/wounds/bleed-{sex}-{region.Part}-{frame}.png", out var blood))
                    frames[frame] = blood.Texture;
            }

            resources.TryGetResource<TextureResource>(
                $"/Textures/Rockhill/Hud/redmoon/wounds/wound-{sex}-{region.Part}.png", out var wounds);
            art[i] = new(wounds?.Texture, frames);
        }
        return art;
    }

    internal void ReadWounds(RockhillVitalityComponent? vitality, bool female, bool nativeBleeding)
    {
        _useFemale = female;
        var currentBleeding = vitality?.BleedingZones ?? 0;
        var unlocalized = vitality?.HasUnlocalizedBleeding == true || nativeBleeding && currentBleeding == 0;
        if (_bleedingZones != currentBleeding || _showUnlocalized != unlocalized)
            _elapsed = 0d;

        _bleedingZones = currentBleeding;
        _showUnlocalized = unlocalized;
        for (var i = 0; i < _wounds.Length; i++)
        {
            var zone = (RockhillHitZone) i;
            _wounds[i] = vitality?.GetWoundVisual(zone) ?? default;
            _opacity[i] = vitality?.GetWoundOpacity(zone) ?? 0;
        }

    }

    internal RockhillWoundVisual WoundAt(RockhillHitZone zone) =>
        zone <= RockhillHitZone.RightEye ? _wounds[(int) zone] : default;

    internal int DisplayOpacityAt(RockhillHitZone zone) => zone switch
    {
        RockhillHitZone.Head => Math.Min(255, _opacity[(int) RockhillHitZone.Head] + _opacity[(int) RockhillHitZone.Neck] +
            _opacity[(int) RockhillHitZone.LeftEye] + _opacity[(int) RockhillHitZone.RightEye]),
        RockhillHitZone.Neck => 0, // The original treats the Neck as a precise site on the head sprite.
        <= RockhillHitZone.RightLeg => _opacity[(int) zone],
        _ => 0,
    };

    internal bool DisplaysBleedingAt(RockhillHitZone zone) => zone switch
    {
        RockhillHitZone.Chest => HasBleed(RockhillHitZone.Chest) || HasBleed(RockhillHitZone.Stomach),
        RockhillHitZone.Head => HasBleed(RockhillHitZone.Head) || HasBleed(RockhillHitZone.Neck) ||
            HasBleed(RockhillHitZone.LeftEye) || HasBleed(RockhillHitZone.RightEye),
        RockhillHitZone.Neck => false,
        <= RockhillHitZone.RightLeg => HasBleed(zone),
        _ => false,
    };

    internal bool ShowsUnlocalizedBleeding => _showUnlocalized;

    private bool HasBleed(RockhillHitZone zone) => (_bleedingZones & (1 << (int) zone)) != 0;

    // Native stagger is five deciseconds on the first frame, then one on each remaining frame.
    internal static int BleedFrameAt(int frameCount, double elapsed)
    {
        if (frameCount < 2)
            return 0;
        var duration = (frameCount + 4) / 10d;
        var tick = (int) Math.Floor(elapsed % duration * 10d + 0.000001d);
        return tick < 5 ? 0 : Math.Min(frameCount - 1, tick - 4);
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        _examRemaining = Math.Max(0f, _examRemaining - args.DeltaSeconds);
        // 0.8 s and 0.9 s loops both divide 7.2 s.
        _elapsed = (_elapsed + args.DeltaSeconds) % 7.2d;
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        var art = _useFemale ? _female : _male;
        for (var i = 0; i < Regions.Length; i++)
        {
            var zone = Regions[i].Zone;
            var alpha = Math.Max(DisplayOpacityAt(zone), ExamOpacityAt(zone));
            if (alpha > 0 && art[i].Wound is { } wound)
                handle.DrawTextureRect(wound, PixelSizeBox, new Color(1f, 1f, 1f, alpha / 255f));

            if (DisplaysBleedingAt(zone) &&
                art[i].Bleed[BleedFrameAt(art[i].Bleed.Length, _elapsed)] is { } bleed)
                handle.DrawTextureRect(bleed, PixelSizeBox, Color.White);
        }

        if (_showUnlocalized && _unlocalizedArt is { } fallback)
        {
            var scale = new Vector2(PixelWidth, PixelHeight) / ArtSize;
            handle.DrawTextureRect(fallback, UIBox2.FromDimensions(new Vector2(2, 4) * scale, new Vector2(8, 8) * scale));
        }
    }
}
