using System.Numerics;
using Content.Client.Resources;
using Robust.Client.ResourceManagement;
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

/// <summary>Frame the original title art in the space left between navigation and chat.</summary>
internal sealed class RockhillGateSeal : Control
{
    private const int Segments = 96;
    private readonly DrawVertexUV2D[] _disk = new DrawVertexUV2D[Segments + 1];
    private Texture? _art;
    private static readonly Color Brass = Color.FromHex("#B18A58");
    private static readonly Color Shadow = Color.FromHex("#130D11");

    protected override void Draw(DrawingHandleScreen handle)
    {
        var radius = MathF.Min(MathF.Min(PixelWidth, PixelHeight) * 0.42f, 240 * UIScale);
        if (radius < 65)
            return;

        _art ??= IoCManager.Resolve<IResourceCache>().GetTexture("/Textures/Rockhill/Branding/redmoon-startup.png");
        var center = (Vector2) PixelSize * 0.5f;
        handle.DrawCircle(center, radius + 12, Shadow);
        handle.DrawCircle(center, radius + 11, Brass, false);
        handle.DrawCircle(center, radius + 6, Brass.WithAlpha(0.5f), false);
        handle.DrawCircle(center, radius + 2, Brass, false);

        for (var i = 0; i <= Segments; i++)
        {
            var angle = MathF.Tau * i / Segments;
            var unit = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
            _disk[i] = new DrawVertexUV2D(center + unit * radius,
                new Vector2(0.5f + unit.X * 0.496f, 0.5f - unit.Y * 0.496f));
            if (i % 12 == 0)
            {
                var gem = center + unit * (radius + 10);
                handle.DrawCircle(gem, 5, Shadow);
                handle.DrawCircle(gem, 4, Brass, false);
                handle.DrawCircle(gem, 2, Color.FromHex("#A04438"));
            }
        }

        handle.DrawPrimitives(DrawPrimitiveTopology.TriangleFan, _art, _disk, Color.FromHex("#C39D79"));
    }
}
