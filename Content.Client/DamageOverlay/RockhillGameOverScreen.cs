using System.Numerics;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;

namespace Content.Client.DamageOverlay;

/// <summary>The original Redmoon death card. It draws over the whole game window and never captures input.</summary>
internal sealed class RockhillGameOverScreen : Control
{
    private readonly Texture[] _frames;

    internal bool ReduceAnimation;
    internal double Elapsed;

    public RockhillGameOverScreen(IResourceCache resources)
    {
        MouseFilter = MouseFilterMode.Ignore;
        _frames =
        [
            resources.GetResource<TextureResource>($"{RockhillCriticalOverlay.ArtPath}gameover-hog-0.png").Texture,
            resources.GetResource<TextureResource>($"{RockhillCriticalOverlay.ArtPath}gameover-hog-1.png").Texture,
        ];
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        var (opacity, frame) = FrameAt(Elapsed, ReduceAnimation);
        if (opacity <= 0f || PixelSize.X <= 0 || PixelSize.Y <= 0)
            return;

        var size = (Vector2) PixelSize;
        var art = ArtBounds(size);
        // Draw black letterbox bars with the same opacity as the artwork, not on top of it.
        var black = Color.Black.WithAlpha(opacity);
        if (art.Left > 0f)
        {
            handle.DrawRect(new UIBox2(0, 0, art.Left, size.Y), black);
            handle.DrawRect(new UIBox2(art.Right, 0, size.X, size.Y), black);
        }
        if (art.Top > 0f)
        {
            handle.DrawRect(new UIBox2(0, 0, size.X, art.Top), black);
            handle.DrawRect(new UIBox2(0, art.Bottom, size.X, size.Y), black);
        }
        handle.DrawTextureRect(_frames[frame], art, Color.White.WithAlpha(opacity));
    }

    internal static UIBox2 ArtBounds(Vector2 size)
    {
        var artSize = new Vector2(640, 480);
        artSize *= Math.Min(size.X / artSize.X, size.Y / artSize.Y);
        return UIBox2.FromDimensions((size - artSize) * 0.5f, artSize);
    }

    internal static double EndAt(bool reduced) => reduced ? 11d : 13d;

    internal static (float Opacity, int Frame) FrameAt(double seconds, bool reduced)
    {
        if (seconds < 0d || seconds >= EndAt(reduced))
            return (0f, 0);

        // A single fade is not a flash. Reduce motion and Disable Flash keep a still image
        // with gentle fades; only the fast 0.5-decisecond atlas frames are disabled.
        var fade = reduced ? 1d : 3d;
        var alpha = seconds < fade ? seconds / fade : seconds <= 10d ? 1d : (EndAt(reduced) - seconds) / fade;
        return ((float) alpha, reduced ? 0 : (int) (seconds * 20d) % 2);
    }
}
