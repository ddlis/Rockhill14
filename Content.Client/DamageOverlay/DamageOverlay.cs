using System.Numerics;
using Content.Shared.Bed.Sleep;
using Content.Shared.CCVar;
using Content.Shared.Damage.Systems;
using Content.Shared.DamageOverlay;
using Content.Shared.Mobs;
using Content.Shared.Rockhill;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Client.ResourceManagement;
using Robust.Shared.Configuration;
using Robust.Shared.Enums;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client.DamageOverlay;

/// <summary>
/// The overlay used to display how damaged a player's attached character is.
/// </summary>
public sealed partial class DamageOverlay : Overlay
{
    private static readonly ProtoId<ShaderPrototype> CircleMaskShader = "GradientCircleMask";
    private static readonly ProtoId<ShaderPrototype> RockhillVignette = "RockhillImpactVignette";
    private static readonly ProtoId<ShaderPrototype> RockhillCriticalIris = "RockhillCriticalIris";

    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IPrototypeManager _prototypeManager = default!;
    [Dependency] private IEntityManager _entityManager = default!;
    [Dependency] private IPlayerManager _playerManager = default!;
    private readonly DamageableSystem _damageable;

    public override OverlaySpace Space => OverlaySpace.WorldSpace;

    [Dependency] private IResourceCache _resources = default!;
    [Dependency] private IConfigurationManager _config = default!;

    private const string RedmoonImpactAtlas = "/Textures/Rockhill/Hud/redmoon/impact/";
    private readonly RockhillImpactPresentation _impact;
    private readonly Texture[] _hitTextures;
    private readonly Texture[] _painTextures;
    private readonly Texture[] _criticalVision = new Texture[7];
    private readonly Texture[] _firstOxygenStages = new Texture[3];
    private float _rockhillOxygenStage;
    private float _rockhillBlackout;
    private readonly Texture[] _criticalPassage = new Texture[11];
    private readonly ShaderInstance _criticalIris;
    private RockhillCriticalVision _iris;
    private readonly ShaderInstance _redVignette;
    private readonly ShaderInstance _darkVignette;

    private readonly ShaderInstance _critShader;
    private readonly ShaderInstance _oxygenShader;
    private readonly ShaderInstance _bruteShader;

    public MobState State = MobState.Alive;

    /// <summary>
    /// Handles the red pulsing overlay
    /// </summary>
    public float PainLevel = 0f;

    private float _oldPainLevel = 0f;

    /// <summary>
    /// Handles the darkening overlay.
    /// </summary>
    public float OxygenLevel = 0f;

    private float _oldOxygenLevel = 0f;
    private float _oldVisionShade;
    private float _oldVisionRim;

    /// <summary>
    /// Handles the white overlay when crit.
    /// </summary>
    public float CritLevel = 0f;

    private float _oldCritLevel = 0f;

    public float DeadLevel = 1f;

    internal DamageOverlay(RockhillImpactPresentation impact)
    {
        // TODO: Replace
        IoCManager.InjectDependencies(this);
        _impact = impact;
        _damageable = _entityManager.System<DamageableSystem>();
        _hitTextures = [LoadImpact("redflash1"), LoadImpact("redflash2"), LoadImpact("redflash3")];
        _painTextures =
        [
            LoadImpact("brutedamageoverlay2"),
            LoadImpact("brutedamageoverlay3"),
            LoadImpact("brutedamageoverlay4"),
            LoadImpact("brutedamageoverlay5"),
            LoadImpact("brutedamageoverlay6"),
        ];
        for (var i = 0; i < _criticalVision.Length; i++)
            _criticalVision[i] = _resources.GetResource<TextureResource>($"{RockhillCriticalOverlay.ArtPath}vision-{i + 4}.png").Texture;

        for (var i = 0; i < _firstOxygenStages.Length; i++)
            _firstOxygenStages[i] = _resources.GetResource<TextureResource>($"{RockhillCriticalOverlay.ArtPath}oxygen/oxygen-{i + 1}.png").Texture;
        for (var i = 0; i < _criticalPassage.Length; i++)
            _criticalPassage[i] = _resources.GetResource<TextureResource>($"{RockhillCriticalOverlay.ArtPath}passage/passage{i}.png").Texture;

        _criticalIris = _prototypeManager.Index(RockhillCriticalIris).InstanceUnique();
        _redVignette = _prototypeManager.Index(RockhillVignette).InstanceUnique();
        _darkVignette = _prototypeManager.Index(RockhillVignette).InstanceUnique();
        _redVignette.SetParameter("darken", 0f);
        _darkVignette.SetParameter("darken", 1f);
        _oxygenShader = _prototypeManager.Index(CircleMaskShader).InstanceUnique();
        _critShader = _prototypeManager.Index(CircleMaskShader).InstanceUnique();
        _bruteShader = _prototypeManager.Index(CircleMaskShader).InstanceUnique();
    }

    internal void ResetForOwner()
    {
        _impact.Clear();
        _iris = default;
        _rockhillOxygenStage = _rockhillBlackout = 0f;
        _oldPainLevel = _oldOxygenLevel = _oldCritLevel = _oldVisionShade = _oldVisionRim = 0f;
        DeadLevel = 1f;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (!_entityManager.TryGetComponent(_playerManager.LocalEntity, out EyeComponent? eyeComp))
            return;

        if (args.Viewport.Eye != eyeComp.Eye)
            return;

        if (!_entityManager.TryGetComponent(_playerManager.LocalEntity, out DamageOverlayComponent? damageComp))
            return;

        State = damageComp.CurrentState;
        _entityManager.TryGetComponent<RockhillVitalityComponent>(_playerManager.LocalEntity, out var anatomy);
        var softCritical = State == MobState.Critical && anatomy?.SoftCritical == true;
        CritLevel = anatomy == null ? damageComp.CritLevel : 0f;
        var loss = anatomy == null || State == MobState.Dead ? default :
            BloodVision(anatomy.BloodPercent, State == MobState.Critical && !softCritical);
        var concussion = (anatomy?.ConcussionVision ?? 0) / 100f;
        var targetShade = MathF.Max(loss.Center, concussion * 0.30f);
        if (anatomy != null && State != MobState.Dead)
        {
            var heavyImpact = _impact.HeavyImpactShade(_timing.RealTime);
            if (_config.GetCVar(CCVars.DisableFlashEffect) || _config.GetCVar(CCVars.ReducedMotion))
                heavyImpact *= 0.42f;

            targetShade = MathF.Max(targetShade, heavyImpact);
            if (State == MobState.Alive && _entityManager.TryGetComponent<RockhillCharacterStatsComponent>(
                    _playerManager.LocalEntity, out var stats))
            {
                var left = (float) (stats.ExhaustionPulseUntil - _timing.CurTime).TotalSeconds;
                var reduced = _config.GetCVar(CCVars.DisableFlashEffect) || _config.GetCVar(CCVars.ReducedMotion);
                targetShade = MathF.Max(targetShade, Math.Clamp(left, 0f, 1f) * (reduced ? 0.18f : 0.65f));
            }
        }
        // Blood volume and head trauma are distinct from the physiological oxygen channel.
        var rockhillRim = MathF.Max(concussion, loss.Rim);
        OxygenLevel = damageComp.OxygenLevel;
        PainLevel = anatomy == null ? damageComp.PainLevel : 0f;

        /*
         * Here's the rundown:
         * 1. There's lerping for each level so the transitions are smooth.
         * 2. There's 3 overlays, 1 for brute damage, 1 for oxygen damage (that also doubles as a crit overlay),
         * and a white one during crit that closes in as you progress towards death. When you die it slowly disappears.
         * The crit overlay also occasionally reduces its alpha as a "blink"
         */

        var viewport = args.WorldAABB;
        var handle = args.WorldHandle;
        var distance = args.ViewportBounds.Width;

        var time = (float) _timing.RealTime.TotalSeconds;
        var lastFrameTime = (float) _timing.FrameTime.TotalSeconds;

        if (anatomy == null || State == MobState.Dead)
            _oldVisionShade = _oldVisionRim = 0f;
        else
        {
            var smoothing = Math.Clamp((float) _timing.RealFrameTime.TotalSeconds * 15f, 0f, 1f);
            _oldVisionShade = MathHelper.Lerp(_oldVisionShade, targetShade, smoothing);
            _oldVisionRim = MathHelper.Lerp(_oldVisionRim, rockhillRim, smoothing);
        }

        // If they just died then lerp out the white overlay.
        if (State != MobState.Dead)
        {
            DeadLevel = 1f;
        }
        else if (!MathHelper.CloseTo(0f, DeadLevel, 0.001f))
        {
            var diff = -DeadLevel;
            DeadLevel += GetDiff(diff, lastFrameTime);
        }
        else
        {
            DeadLevel = 0f;
        }

        if (!MathHelper.CloseTo(_oldPainLevel, PainLevel, 0.001f))
        {
            var diff = PainLevel - _oldPainLevel;
            _oldPainLevel += GetDiff(diff, lastFrameTime);
        }
        else
        {
            _oldPainLevel = PainLevel;
        }

        if (!MathHelper.CloseTo(_oldOxygenLevel, OxygenLevel, 0.001f))
        {
            var diff = OxygenLevel - _oldOxygenLevel;
            _oldOxygenLevel += GetDiff(diff, lastFrameTime);
        }
        else
        {
            _oldOxygenLevel = OxygenLevel;
        }

        if (!MathHelper.CloseTo(_oldCritLevel, CritLevel, 0.001f))
        {
            var diff = CritLevel - _oldCritLevel;
            _oldCritLevel += GetDiff(diff, lastFrameTime);
        }
        else
        {
            _oldCritLevel = CritLevel;
        }

        /*
         * darknessAlphaOuter is the maximum alpha for anything outside of the larger circle
         * darknessAlphaInner (on the shader) is the alpha for anything inside the smallest circle
         *
         * outerCircleRadius is what we end at for max level for the outer circle
         * outerCircleMaxRadius is what we start at for 0 level for the outer circle
         *
         * innerCircleRadius is what we end at for max level for the inner circle
         * innerCircleMaxRadius is what we start at for 0 level for the inner circle
         */

        // Makes debugging easier don't @ me
        float level = 0f;
        level = _oldPainLevel;

        // TODO: Lerping
        if (anatomy == null && level > 0f && _oldCritLevel <= 0f)
        {
            var pulseRate = 3f;
            var adjustedTime = time * pulseRate;
            float outerMaxLevel = 2.0f * distance;
            float outerMinLevel = 0.8f * distance;
            float innerMaxLevel = 0.6f * distance;
            float innerMinLevel = 0.2f * distance;

            var outerRadius = outerMaxLevel - level * (outerMaxLevel - outerMinLevel);
            var innerRadius = innerMaxLevel - level * (innerMaxLevel - innerMinLevel);

            var pulse = MathF.Max(0f, MathF.Sin(adjustedTime));

            _bruteShader.SetParameter("time", pulse);
            _bruteShader.SetParameter("color", new Vector3(1f, 0f, 0f));
            _bruteShader.SetParameter("darknessAlphaOuter", 0.8f);

            _bruteShader.SetParameter("outerCircleRadius", outerRadius);
            _bruteShader.SetParameter("outerCircleMaxRadius", outerRadius + 0.2f * distance);
            _bruteShader.SetParameter("innerCircleRadius", innerRadius);
            _bruteShader.SetParameter("innerCircleMaxRadius", innerRadius + 0.02f * distance);
            handle.UseShader(_bruteShader);
            handle.DrawRect(viewport, Color.White);
        }
        else
        {
            _oldPainLevel = PainLevel;
        }

        if (anatomy != null && (State == MobState.Alive || softCritical) && _oldCritLevel <= 0f)
            DrawRockhillImpact(args, anatomy.PainPercent, time);

        if (_oldVisionShade > 0.002f || _oldVisionRim > 0.002f)
        {
            // Draw black on top of red, with a separately controlled center so blood loss cannot become a red wash.
            _darkVignette.SetParameter("centerAlpha", _oldVisionShade);
            _darkVignette.SetParameter("edgeAlpha", MathF.Min(0.88f, _oldVisionShade + _oldVisionRim * 0.52f));
            handle.UseShader(_darkVignette);
            handle.DrawRect(viewport, Color.White);
            handle.UseShader(null);
        }

        level = State == MobState.Critical && anatomy == null ? 1f : _oldOxygenLevel;

        if (anatomy == null && level > 0f)
        {
            float outerMaxLevel = 0.6f * distance;
            float outerMinLevel = 0.06f * distance;
            float innerMaxLevel = 0.02f * distance;
            float innerMinLevel = 0.02f * distance;

            var outerRadius = outerMaxLevel - level * (outerMaxLevel - outerMinLevel);
            var innerRadius = innerMaxLevel - level * (innerMaxLevel - innerMinLevel);

            float outerDarkness;
            float critTime;

            // If in crit then just fix it; also pulse it very occasionally so they can see more.
            if (_oldCritLevel > 0f)
            {
                var adjustedTime = time * 2f;
                critTime = MathF.Max(0, MathF.Sin(adjustedTime) + 2 * MathF.Sin(2 * adjustedTime / 4f) + MathF.Sin(adjustedTime / 4f) - 3f);

                if (critTime > 0f)
                {
                    outerDarkness = 1f - critTime / 1.5f;
                }
                else
                {
                    outerDarkness = 1f;
                }
            }
            else
            {
                outerDarkness = MathF.Min(0.98f, 0.3f * MathF.Log(level) + 1f);
            }

            _oxygenShader.SetParameter("time", 0.0f);
            _oxygenShader.SetParameter("color", new Vector3(0f, 0f, 0f));
            _oxygenShader.SetParameter("darknessAlphaOuter", outerDarkness);
            _oxygenShader.SetParameter("innerCircleRadius", innerRadius);
            _oxygenShader.SetParameter("innerCircleMaxRadius", innerRadius);
            _oxygenShader.SetParameter("outerCircleRadius", outerRadius);
            _oxygenShader.SetParameter("outerCircleMaxRadius", outerRadius + 0.2f * distance);
            handle.UseShader(_oxygenShader);
            handle.DrawRect(viewport, Color.White);
        }

        if (anatomy != null)
        {
            var sleeping = _entityManager.HasComponent<SleepingComponent>(anatomy.Owner);
            var critical = RockhillCriticalOverlay.Describe(State, anatomy, sleeping);
            var seconds = (float) _timing.RealFrameTime.TotalSeconds;
            // Read the already replicated real Airloss. The native normalized overlay stops
            // updating its oxygen value in critical and has no source-based oxygen stages.
            var oxygen = State == MobState.Dead ? 0 :
                RockhillCriticalVision.OxygenStage(RockhillCriticalVision.OwnerAirloss(_damageable, anatomy.Owner));
            DrawRockhillOxygen(args, oxygen, seconds);

            // Conscious critical keeps the original dark tunnel; genuine loss of consciousness
            // instead closes the world fully, without darkening the separately rendered HUD.
            if (critical.Mask >= 4 && softCritical && !sleeping)
            {
                handle.UseShader(null);
                handle.DrawTextureRectRegion(_criticalVision[critical.Mask - 4], args.WorldBounds,
                    modulate: Color.White.WithAlpha(critical.Opacity));
            }

            _rockhillBlackout = RockhillCriticalVision.AdvanceBlackout(_rockhillBlackout,
                RockhillCriticalVision.ShouldBlackOut(State, softCritical, sleeping), seconds);
            if (_rockhillBlackout > 0f)
            {
                handle.UseShader(null);
                handle.DrawRect(viewport, Color.Black.WithAlpha(_rockhillBlackout));
            }

            // The ash rim remains visible over black in Dying; the readable text sits in screen
            // space above all these world overlays. The separate death card still owns Dead.
            _iris = State == MobState.Dead ? default : _iris.Approach(
                RockhillCriticalVision.Describe(State, anatomy, sleeping), seconds);
            if (_iris.Strength > 0.002f)
                DrawRockhillIris(args, viewport);

            // Never let the vanilla pure-white closing/death effect overwrite this owner's view.
            handle.UseShader(null);
            return;
        }

        level = State != MobState.Dead ? _oldCritLevel : DeadLevel;

        if (level > 0f)
        {
            float outerMaxLevel = 2.0f * distance;
            float outerMinLevel = 1.0f * distance;
            float innerMaxLevel = 0.6f * distance;
            float innerMinLevel = 0.02f * distance;

            var outerRadius = outerMaxLevel - level * (outerMaxLevel - outerMinLevel);
            var innerRadius = innerMaxLevel - level * (innerMaxLevel - innerMinLevel);

            var pulse = MathF.Max(0f, MathF.Sin(time));

            // If in crit then just fix it; also pulse it very occasionally so they can see more.
            _critShader.SetParameter("time", pulse);
            _critShader.SetParameter("color", new Vector3(1f, 1f, 1f));
            _critShader.SetParameter("darknessAlphaOuter", 1.0f);
            _critShader.SetParameter("innerCircleRadius", innerRadius);
            _critShader.SetParameter("innerCircleMaxRadius", innerRadius + 0.005f * distance);
            _critShader.SetParameter("outerCircleRadius", outerRadius);
            _critShader.SetParameter("outerCircleMaxRadius", outerRadius + 0.2f * distance);
            handle.UseShader(_critShader);
            handle.DrawRect(viewport, Color.White);
        }
    }

    private void DrawRockhillOxygen(in OverlayDrawArgs args, int target, float seconds)
    {
        var blend = 1f - MathF.Exp(-Math.Clamp(seconds, 0f, 0.15f) * 9f);
        _rockhillOxygenStage = MathHelper.Lerp(_rockhillOxygenStage, target, blend);
        if (MathF.Abs(_rockhillOxygenStage - target) < 0.005f)
            _rockhillOxygenStage = target;
        var lower = (int) _rockhillOxygenStage;
        var upper = Math.Min(lower + 1, 7);
        var next = _rockhillOxygenStage - lower;
        DrawOxygenFrame(args, lower, 1f - next);
        DrawOxygenFrame(args, upper, next);
    }

    private void DrawOxygenFrame(in OverlayDrawArgs args, int stage, float opacity)
    {
        if (stage < 1 || opacity <= 0.002f)
            return;

        var texture = stage <= 3 ? _firstOxygenStages[stage - 1] : _criticalVision[stage - 4];
        args.WorldHandle.UseShader(null);
        args.WorldHandle.DrawTextureRectRegion(texture, args.WorldBounds, modulate: Color.White.WithAlpha(opacity));
    }

    private void DrawRockhillIris(in OverlayDrawArgs args, Box2 viewport)
    {
        var frame = Math.Clamp(_iris.Passage, 0f, _criticalPassage.Length - 1);
        var lower = (int) frame;
        _criticalIris.SetParameter("passageLower", _criticalPassage[lower]);
        _criticalIris.SetParameter("passageUpper", _criticalPassage[Math.Min(lower + 1, _criticalPassage.Length - 1)]);
        _criticalIris.SetParameter("passageMix", frame - lower);
        _criticalIris.SetParameter("strength", _iris.Strength);
        _criticalIris.SetParameter("pressure", _iris.AperturePressure);
        _criticalIris.SetParameter("unconscious", _iris.Unconscious);
        var size = (Vector2) args.Viewport.Size;
        _criticalIris.SetParameter("viewportScale", size / Math.Max(1f, Math.Min(size.X, size.Y)));
        args.WorldHandle.UseShader(_criticalIris);
        args.WorldHandle.DrawRect(viewport, Color.White);
    }

    internal static (float Rim, float Center) BloodVision(byte percent, bool unconscious)
    {
        // The existing BloodCycle phases are roughly 85%, 60%, 40%, and 22%.
        // Unconsciousness is supplied by the actual authoritative mob state, never this effect.
        var vision = percent switch
        {
            >= 85 => (0f, 0f),
            >= 60 => (0.32f * (85 - percent) / 25f, 0.11f * (85 - percent) / 25f),
            >= 40 => (0.32f + 0.30f * (60 - percent) / 20f, 0.11f + 0.11f * (60 - percent) / 20f),
            _ => (0.62f + 0.23f * MathF.Min(1f, (40 - percent) / 18f), 0.22f + 0.13f * MathF.Min(1f, (40 - percent) / 18f)),
        };
        return unconscious && percent <= 40 ? (1f, MathF.Max(vision.Item2, 0.46f)) : vision;
    }

    private Texture LoadImpact(string state) =>
        _resources.GetResource<TextureResource>(RedmoonImpactAtlas + state + ".png").Texture;

    private void DrawRockhillImpact(in OverlayDrawArgs args, byte pain, float time)
    {
        var reduced = _config.GetCVar(CCVars.ReducedMotion) || _config.GetCVar(CCVars.DisableFlashEffect);
        var (hit, alpha) = _impact.Flash(_timing.RealTime, reduced);
        if (hit > 0 && alpha > 0f)
        {
            // Preserve the source color; the original full-frame red becomes a hit-localized peripheral flash.
            DrawRedVignette(args, _hitTextures[hit - 1], 0.075f * alpha, alpha);
            return;
        }

        var band = RockhillImpactPresentation.PainBand(pain);
        if (band < 2)
            return; // The original first band is transparent.

        // One gentle peripheral pulse, never a red fill or a second stacked persistent flash.
        var strength = reduced ? 0.09f : 0.06f + 0.12f * (0.5f + 0.5f * MathF.Sin(time * 1.25f));
        DrawRedVignette(args, _painTextures[band - 2], 0f, strength);
    }

    private void DrawRedVignette(in OverlayDrawArgs args, Texture texture, float center, float rim)
    {
        _redVignette.SetParameter("centerAlpha", center);
        _redVignette.SetParameter("edgeAlpha", rim);
        var handle = args.WorldHandle;
        handle.UseShader(_redVignette);
        handle.DrawTextureRectRegion(texture, args.WorldBounds);
        handle.UseShader(null);
    }

    private float GetDiff(float value, float lastFrameTime)
    {
        var adjustment = value * 5f * lastFrameTime;

        if (value < 0f)
            adjustment = Math.Clamp(adjustment, value, -value);
        else
            adjustment = Math.Clamp(adjustment, -value, value);

        return adjustment;
    }
}
