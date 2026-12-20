using System.Numerics;
using Content.Shared.Rockhill;

namespace Content.Client.DamageOverlay;

/// <summary>Local-only, bounded screen feedback. Never writes to health or the shared recoil accumulator.</summary>
internal sealed class RockhillImpactPresentation
{
    private static readonly TimeSpan FlashSpacing = TimeSpan.FromSeconds(0.45);
    private static readonly TimeSpan ShakeSpacing = TimeSpan.FromSeconds(0.42);
    private TimeSpan _flashStart;
    private TimeSpan _shakeStart;
    private TimeSpan _heavyImpactStart;
    private bool _heavyImpact;
    private byte _flash;
    private byte _shake;
    private Vector2 _direction;

    public void Begin(RockhillImpactFeedbackEvent hit, TimeSpan now, bool shakeAllowed, TimeSpan? presentationTime = null)
    {
        var visualNow = presentationTime ?? now;
        if (hit.Flash is > 0 and <= 3)
        {
            if (_flash == 0 || visualNow - _flashStart >= FlashSpacing && Flash(visualNow).Alpha == 0f)
            {
                _flash = hit.Flash;
                _flashStart = visualNow;
            }
            // Do not reset or brighten an active flash: the original full-screen on/off flicker is deliberately not replayed.
        }

        if (hit.Shake == 2 && (!_heavyImpact || visualNow - _heavyImpactStart >= TimeSpan.FromSeconds(0.55)))
        {
            _heavyImpactStart = visualNow;
            _heavyImpact = true;
        }

        if (shakeAllowed && hit.Shake is > 0 and <= 2 &&
            (hit.Shake > _shake || now - _shakeStart >= ShakeSpacing))
        {
            _shake = hit.Shake;
            _shakeStart = now;
            _direction = hit.Direction;
        }
    }

    public (byte Band, float Alpha) Flash(TimeSpan now, bool reduced = false)
    {
        if (_flash == 0)
            return default;

        var duration = _flash switch { 1 => 0.22f, 2 => 0.34f, _ => 0.47f };
        var t = Math.Clamp((float) (now - _flashStart).TotalSeconds / duration, 0f, 1f);
        var decay = 1f - t;
        return (_flash, decay * decay * (reduced ? 0.20f : 0.70f));
    }

    public Vector2 ScreenShake(TimeSpan now, float intensity, bool reduced, Matrix3x2 view)
    {
        if (_shake == 0 || reduced)
            return Vector2.Zero;

        var duration = _shake == 2 ? 0.40f : 0.32f;
        var t = (float) (now - _shakeStart).TotalSeconds / duration;
        if (t < 0f || t >= 1f)
            return Vector2.Zero;

        // Keep the initial kick through the first one to two simulation frames, followed by
        // one damped counter-movement. The generic slider scales this distinct injury effect;
        // Reduced Motion is its only complete opt-out.
        var magnitude = _shake == 2 ? 20f : 15f;
        var profile = Math.Clamp((t - 0.26f) / 0.74f, 0f, 1f);
        var decay = 1f - profile;
        var scale = MathHelper.Lerp(0.33f, 1f, Math.Clamp(intensity, 0f, 1f));
        var screenDirection = Vector2.TransformNormal(_direction, view) * new Vector2(1f, -1f);
        if (screenDirection.LengthSquared() < 0.000001f)
            screenDirection = Vector2.UnitY;
        return Vector2.Normalize(screenDirection) * (magnitude * scale * decay * decay * MathF.Cos(profile * MathF.Tau));
    }

    public float HeavyImpactShade(TimeSpan now)
    {
        if (!_heavyImpact)
            return 0f;

        var elapsed = (float) (now - _heavyImpactStart).TotalSeconds;
        if (elapsed < 0f || elapsed >= 0.48f)
            return 0f;

        // One brief dim, not a black strobe between impact/flash frames.
        return 0.30f * (1f - elapsed / 0.48f);
    }

    public void StopShake() => _shake = 0;

    public void Clear()
    {
        _flash = 0;
        _heavyImpact = false;
        _shake = 0;
    }

    public static int PainBand(byte pain) => pain switch
    {
        >= 99 => 6,
        >= 80 => 5,
        >= 60 => 4,
        >= 40 => 3,
        >= 20 => 2,
        >= 5 => 1,
        _ => 0,
    };
}
