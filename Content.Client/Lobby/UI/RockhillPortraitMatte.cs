using System.Numerics;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;

namespace Content.Client.Lobby.UI;

/// <summary>Low-contrast portrait backdrop; never alters the actual preview sprite.</summary>
public sealed class RockhillPortraitMatte : Control
{
    private static readonly Color Base = Color.FromHex("#100D0D");
    private static readonly Color Glow = Color.FromHex("#B47F52");
    private static readonly Color OuterEdge = Color.FromHex("#8B6649");
    private static readonly Color InnerEdge = Color.FromHex("#412D24");
    private static readonly Color Accent = Color.FromHex("#B48A5B");

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);
        if (PixelWidth < 24 || PixelHeight < 24)
            return;

        var size = (Vector2) PixelSize;
        var unit = MathF.Max(1, MathF.Round(UIScale));
        var border = new Vector2(5 * unit);
        handle.DrawRect(PixelSizeBox, Base);
        handle.DrawRect(UIBox2.FromDimensions(border, size - 2 * border), InnerEdge, filled: false);
        handle.DrawRect(UIBox2.FromDimensions(Vector2.Zero, size), OuterEdge, filled: false);

        var center = new Vector2(size.X * 0.5f, size.Y * 0.44f);
        var maxRadius = MathF.Min(size.X * 0.41f, size.Y * 0.32f);
        for (var band = 11; band >= 1; band--)
        {
            var ratio = band / 11f;
            handle.DrawCircle(center, maxRadius * ratio, Glow.WithAlpha(0.02f + 0.014f * (1f - ratio)));
        }

        var plinthWidth = size.X * 0.64f;
        var plinthCenter = new Vector2(size.X * 0.5f, size.Y * 0.85f);
        handle.DrawRect(UIBox2.FromDimensions(
            plinthCenter - new Vector2(plinthWidth / 2, 3 * unit), new Vector2(plinthWidth, 9 * unit)),
            Color.FromHex("#201716"));
        handle.DrawRect(UIBox2.FromDimensions(
            plinthCenter - new Vector2(plinthWidth / 2, 3 * unit), new Vector2(plinthWidth, unit)), InnerEdge);
        handle.DrawRect(UIBox2.FromDimensions(
            plinthCenter - new Vector2(size.X * 0.12f, 3 * unit), new Vector2(size.X * 0.24f, unit)), Accent);
    }
}
