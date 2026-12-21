using System.Numerics;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;

namespace Content.Client.Lobby.UI;

public sealed class RockhillLobbyVeil : Control
{
    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);
        if (PixelWidth == 0 || PixelHeight == 0)
            return;

        var tint = Color.FromHex("#100C0B");
        handle.DrawRect(PixelSizeBox, tint.WithAlpha(0.17f));
        // Deepen the exposed edges while leaving the center of the raven art readable.
        const int bands = 16;
        var stepX = PixelWidth * 0.32f / bands;
        var stepY = PixelHeight * 0.22f / bands;
        for (var i = 0; i < bands; i++)
        {
            var amount = 1f - i / (float) bands;
            var side = tint.WithAlpha(0.56f * amount * amount);
            var line = tint.WithAlpha(0.47f * amount * amount);
            var x = i * stepX;
            var y = i * stepY;
            handle.DrawRect(UIBox2.FromDimensions(new Vector2(x, 0), new Vector2(stepX, PixelHeight)), side);
            handle.DrawRect(UIBox2.FromDimensions(new Vector2(PixelWidth - x - stepX, 0), new Vector2(stepX, PixelHeight)), side);
            handle.DrawRect(UIBox2.FromDimensions(new Vector2(0, y), new Vector2(PixelWidth, stepY)), line);
            handle.DrawRect(UIBox2.FromDimensions(new Vector2(0, PixelHeight - y - stepY), new Vector2(PixelWidth, stepY)), line);
        }
    }
}
