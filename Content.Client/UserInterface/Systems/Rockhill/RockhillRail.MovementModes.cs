using System.Linq;
using System.Numerics;
using Content.Client.Rockhill;
using Robust.Client.Graphics;
using Robust.Client.UserInterface.Controls;

namespace Content.Client.UserInterface.Systems.Rockhill;

public sealed partial class RockhillRail
{
    private MovementModeButton? _sprintModeButton;
    private MovementModeButton? _sneakModeButton;

    private void RegisterMovementModeButton(bool sprint, ContainerButton button, TextureRect glyph)
    {
        // RUN interpolates between the native red phases. SNEAK still holds its
        // first red frame through the original unlit opening time.
        float[] delays = sprint ? Enumerable.Repeat(1f / 30f, 24).ToArray() : [0.6f, 0.1f, 0.1f, 0.1f, 0.1f];
        var crop = UIBox2.FromDimensions(new Vector2(0, sprint ? 0 : 16), new Vector2(32, 16));
        var frames = new Texture?[delays.Length];
        var duration = 0f;
        for (var i = 0; i < frames.Length; i++)
        {
            var name = !sprint ? $"sneak1-{i + 1}"
                : i % 8 == 0 ? $"sprint1-{i / 8 + 1}"
                : $"sprint-pulse/{i}";
            if (LoadHudTexture(name) is { } original)
                frames[i] = new AtlasTexture(original, crop);
            duration += delays[i];
        }

        var visuals = new MovementModeButton(glyph, glyph.Texture, frames, delays, duration);
        if (sprint)
            _sprintModeButton = visuals;
        else
            _sneakModeButton = visuals;
        button.OnPressed += _ => _entities.System<RockhillMovementInputSystem>().ToggleMovementMode(sprint);
    }

    internal void RefreshMovementModes()
    {
        var (sprint, sneak) = _entities.System<RockhillMovementInputSystem>().GetMovementToggles();
        _sprintModeButton?.SetActive(sprint);
        _sneakModeButton?.SetActive(sneak);
    }

    internal void AdvanceMovementModeArt(float delta)
    {
        _sprintModeButton?.Advance(delta);
        _sneakModeButton?.Advance(delta);
    }

    private sealed class MovementModeButton(TextureRect glyph, Texture? idle, Texture?[] frames,
        float[] delays, float duration)
    {
        private bool _active;
        private float _elapsed;

        public void SetActive(bool active)
        {
            if (_active == active)
                return;

            _active = active;
            _elapsed = 0f;
            glyph.Texture = active ? frames.FirstOrDefault(frame => frame != null) ?? idle : idle;
        }

        public void Advance(float delta)
        {
            if (!_active)
                return;

            _elapsed = (_elapsed + delta) % duration;
            var remaining = _elapsed;
            var frame = 0;
            while (frame + 1 < delays.Length && remaining >= delays[frame])
                remaining -= delays[frame++];

            var texture = frames[frame] ?? glyph.Texture;
            if (glyph.Texture != texture)
                glyph.Texture = texture;
        }
    }
}
