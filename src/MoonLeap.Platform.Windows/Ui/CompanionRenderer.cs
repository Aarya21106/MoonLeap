using MoonLeap.Core.Ui;

namespace MoonLeap.Platform.Windows.Ui;

/// <summary>One frame of the Moon companion. Positions are in canvas pixels; <see cref="Scale"/> is display scale times the size choice.</summary>
/// <param name="Heading">Direction of travel in radians while flying (the trail points the other way); null when still.</param>
/// <param name="Pulse">Extra size factor (flight pulse, breathing), 1 = normal.</param>
/// <param name="ShakeX">Horizontal offset of the error shake, in design units (multiplied by <see cref="Scale"/>).</param>
/// <param name="TypedChars">How many characters of <see cref="Label"/> the bubble shows (it types itself out).</param>
/// <param name="BubbleLeft">Put the label bubble left of the moon (near the right edge of a screen).</param>
public readonly record struct CompanionFrame(
    CompanionState State, float Scale, double Time, float Level, double? Heading, float Pulse, float ShakeX,
    string Label, int TypedChars, bool BubbleLeft, bool Motion);

/// <summary>
/// Draws the Moon companion: a warm crescent with a soft glow whose colour follows the state, rings that grow with the voice
/// (Listening), orbiting sparks (Thinking), a short trail behind it in flight (Working), amber when waiting, red with a shake
/// on errors, green when done, and a label bubble beside it. Same GDI+ into a premultiplied BGRA buffer as the notch.
/// </summary>
public sealed unsafe class CompanionRenderer : IDisposable
{
    /// <summary>Design units: the square box the moon and its effects live in, the bubble beside it, and the canvas.</summary>
    public const float MoonBox = 64, BubbleGap = 6, BubbleMaxWidth = 220, BubbleHeight = 26, CanvasWidth = MoonBox + BubbleGap + BubbleMaxWidth, CanvasHeight = MoonBox;
    private const float MoonDiameter = 22; // at scale 1; Small/Medium/Large come in through the scale

    private const uint MoonColor = 0xFFFFF3D6, MoonShade = 0xFFE9D9B4, PausedMoon = 0xFFFFC85A, MoonRim = 0x5A3A2A10;
    private const uint BubbleFill = 0xEB1B1F2A, BubbleEdge = 0x33FFFFFF, BubbleText = 0xFFF4F6FA;

    private readonly GdiText _text = new();
    private bool _disposed;

    public CompanionRenderer() => GdiPlus.Acquire();

    /// <summary>Where the centre of the moon is on the canvas, in pixels.</summary>
    public static (float X, float Y) MoonCentre(float scale, bool bubbleLeft) =>
        ((bubbleLeft ? CanvasWidth - MoonBox / 2 : MoonBox / 2) * scale, MoonBox / 2 * scale);

    public static uint GlowColor(CompanionState state) => state switch
    {
        CompanionState.Listening => 0xFF5B9BFF,
        CompanionState.Thinking => 0xFF8F7CFF,
        CompanionState.Working => 0xFF4C8DFF,
        CompanionState.Paused => 0xFFFFB02E,
        CompanionState.Error => 0xFFFF5D5D,
        CompanionState.Done => 0xFF34D399,
        _ => 0xFF7FA8FF,
    };

    public void Draw(byte* pixels, int stride, int width, int height, in CompanionFrame f)
    {
        if (GdiPlus.GdipCreateBitmapFromScan0(width, height, stride, GdiPlus.PixelFormat32bppPARGB, pixels, out var bitmap) != 0) return;
        GdiPlus.GdipGetImageGraphicsContext(bitmap, out var g);
        bool bubble = f.Label.Length > 0 && f.TypedChars > 0;
        float s = f.Scale, bubbleX = 0, bubbleW = 0;
        var (cx, cy) = MoonCentre(s, f.BubbleLeft);
        cx += f.ShakeX * s;
        try
        {
            GdiPlus.GdipGraphicsClear(g, 0);
            GdiPlus.GdipSetSmoothingMode(g, GdiPlus.SmoothingAntiAlias);
            GdiPlus.GdipCreateSolidFill(0, out var brush);
            var r = MoonDiameter / 2 * s * f.Pulse;
            var glow = GlowColor(f.State);

            if (f.Heading is { } heading && f.Motion) DrawTrail(g, brush, cx, cy, r, heading, glow);
            DrawGlow(g, brush, cx, cy, r, glow, f.State is CompanionState.Idle ? 0.55f : 1f);
            if (f.State == CompanionState.Listening) DrawVoiceRings(g, cx, cy, r, s, f.Time, f.Level, glow, f.Motion);
            if (f.State == CompanionState.Thinking) DrawSparks(g, brush, cx, cy, r, s, f.Time, f.Motion);
            DrawMoon(g, brush, cx, cy, r, f.State == CompanionState.Paused ? PausedMoon : MoonColor, f.Heading);
            if (f.State == CompanionState.Done) DrawBadge(g, brush, cx + r * 0.78f, cy + r * 0.78f, s, glow);

            if (bubble)
            {
                bubbleW = Math.Min(BubbleMaxWidth * s, TextWidth(f.Label, s) + 22 * s);
                bubbleX = f.BubbleLeft ? cx - r - 10 * s - bubbleW : cx + r + 10 * s;
                bubbleX = Math.Clamp(bubbleX, 1, Math.Max(1, width - bubbleW - 1));
                DrawBubble(g, brush, bubbleX, cy - BubbleHeight / 2 * s, bubbleW, BubbleHeight * s, s);
            }

            GdiPlus.GdipDeleteBrush(brush);
            GdiPlus.GdipFlush(g, 1); // shapes must be in the buffer before the text is blended over them
        }
        finally
        {
            GdiPlus.GdipDeleteGraphics(g);
            GdiPlus.GdipDisposeImage(bitmap);
        }

        if (bubble)
        {
            var shown = f.Label[..Math.Min(f.Label.Length, f.TypedChars)];
            _text.Draw(pixels, stride, width, height, shown, true,
                (int)(bubbleX + 11 * s), (int)(cy - BubbleHeight / 2 * s), (int)(bubbleW - 22 * s), (int)(BubbleHeight * s), BubbleText, false);
        }
    }

    private float TextWidth(string label, float s)
    {
        _text.SetScale(s);
        return _text.Measure(label, true);
    }

    private static uint WithAlpha(uint argb, float alpha) => (argb & 0x00FFFFFFu) | ((uint)Math.Clamp(255 * alpha, 0, 255) << 24);

    // Soft halo: a few large, faint discs, strongest near the moon.
    private static void DrawGlow(nint g, nint brush, float cx, float cy, float r, uint color, float strength)
    {
        for (var i = 5; i >= 1; i--)
        {
            var rr = r + i * r * 0.32f;
            GdiPlus.GdipSetSolidFillColor(brush, WithAlpha(color, 0.07f * strength * (6 - i) / 5f + 0.02f * strength));
            GdiPlus.GdipFillEllipse(g, brush, cx - rr, cy - rr, rr * 2, rr * 2);
        }
    }

    // Two rings that leave the moon and fade; louder speech pushes them further.
    private static void DrawVoiceRings(nint g, float cx, float cy, float r, float s, double time, float level, uint color, bool motion)
    {
        GdiPlus.GdipCreatePen1(color, Math.Max(1f, 1.6f * s), GdiPlus.UnitPixel, out var pen);
        for (var i = 0; i < 2; i++)
        {
            var phase = motion ? (float)((time * 1.1 + i * 0.5) % 1.0) : 0.5f;
            var rr = r + (4 + phase * 14 * (0.55f + Math.Clamp(level, 0, 1))) * s;
            GdiPlus.GdipSetPenColor(pen, WithAlpha(color, 0.7f * (1 - phase)));
            GdiPlus.GdipDrawEllipse(g, pen, cx - rr, cy - rr, rr * 2, rr * 2);
        }
        GdiPlus.GdipDeletePen(pen);
    }

    // Three small sparks circling the moon.
    private static void DrawSparks(nint g, nint brush, float cx, float cy, float r, float s, double time, bool motion)
    {
        for (var i = 0; i < 3; i++)
        {
            var a = (motion ? time * 2.6 : 0) + i * Math.PI * 2 / 3;
            var orbit = r + 7 * s;
            float x = cx + (float)Math.Cos(a) * orbit, y = cy + (float)Math.Sin(a) * orbit;
            var twinkle = motion ? 0.55f + 0.45f * (float)Math.Sin(time * 5 + i * 2) : 1f;
            var d = 3.2f * s * (0.7f + 0.3f * twinkle);
            GdiPlus.GdipSetSolidFillColor(brush, WithAlpha(0xFFE4DDFF, 0.9f * twinkle));
            GdiPlus.GdipFillEllipse(g, brush, x - d / 2, y - d / 2, d, d);
        }
    }

    // A short comet tail opposite the direction of travel.
    private static void DrawTrail(nint g, nint brush, float cx, float cy, float r, double heading, uint color)
    {
        float dx = -(float)Math.Cos(heading), dy = -(float)Math.Sin(heading);
        for (var i = 5; i >= 1; i--)
        {
            var d = r * (0.95f - i * 0.12f);
            float x = cx + dx * r * 0.55f * i, y = cy + dy * r * 0.55f * i;
            GdiPlus.GdipSetSolidFillColor(brush, WithAlpha(color, 0.30f - i * 0.045f));
            GdiPlus.GdipFillEllipse(g, brush, x - d, y - d, d * 2, d * 2);
        }
    }

    // The crescent: a full disc with a second, offset disc cut away. It opens to the upper right at rest and turns its back
    // to the direction of travel in flight.
    private static void DrawMoon(nint g, nint brush, float cx, float cy, float r, uint color, double? heading)
    {
        var cut = heading ?? -Math.PI / 4;
        float ox = (float)Math.Cos(cut) * r * 0.62f, oy = (float)Math.Sin(cut) * r * 0.62f;
        var cr = r * 0.86f;

        GdiPlus.GdipCreatePath(0, out var bite);
        GdiPlus.GdipAddPathEllipse(bite, cx + ox - cr, cy + oy - cr, cr * 2, cr * 2);
        GdiPlus.GdipSetClipPath(g, bite, GdiPlus.CombineModeExclude);

        GdiPlus.GdipSetSolidFillColor(brush, color);
        GdiPlus.GdipFillEllipse(g, brush, cx - r, cy - r, r * 2, r * 2);
        // A slightly darker inner edge gives the crescent some depth.
        GdiPlus.GdipSetSolidFillColor(brush, WithAlpha(MoonShade, 0.55f));
        var inner = r * 0.55f;
        GdiPlus.GdipFillEllipse(g, brush, cx - ox * 0.35f - inner, cy - oy * 0.35f - inner, inner * 2, inner * 2);
        // A faint dark rim keeps the cream crescent readable on white pages; on dark ones it disappears.
        GdiPlus.GdipCreatePen1(MoonRim, Math.Max(1f, r / 11f), GdiPlus.UnitPixel, out var rim);
        GdiPlus.GdipDrawEllipse(g, rim, cx - r, cy - r, r * 2, r * 2);
        GdiPlus.GdipDeletePen(rim);

        GdiPlus.GdipResetClip(g);
        GdiPlus.GdipDeletePath(bite);
    }

    // A small round badge with a tick, for Done.
    private static void DrawBadge(nint g, nint brush, float x, float y, float s, uint color)
    {
        var d = 9 * s;
        GdiPlus.GdipSetSolidFillColor(brush, color);
        GdiPlus.GdipFillEllipse(g, brush, x - d / 2, y - d / 2, d, d);
        GdiPlus.GdipCreatePen1(0xFFFFFFFF, Math.Max(1f, 1.5f * s), GdiPlus.UnitPixel, out var pen);
        GdiPlus.GdipSetPenLineCap197819(pen, GdiPlus.LineCapRound, GdiPlus.LineCapRound, 0);
        GdiPlus.GdipDrawLine(g, pen, x - 2.2f * s, y + 0.2f * s, x - 0.6f * s, y + 1.8f * s);
        GdiPlus.GdipDrawLine(g, pen, x - 0.6f * s, y + 1.8f * s, x + 2.4f * s, y - 1.6f * s);
        GdiPlus.GdipDeletePen(pen);
    }

    private static void DrawBubble(nint g, nint brush, float x, float y, float w, float h, float s)
    {
        var rad = h / 2;
        GdiPlus.GdipCreatePath(0, out var path);
        GdiPlus.GdipAddPathArc(path, x, y, rad * 2, h, 90, 180);
        GdiPlus.GdipAddPathArc(path, x + w - rad * 2, y, rad * 2, h, 270, 180);
        GdiPlus.GdipClosePathFigure(path);
        GdiPlus.GdipSetSolidFillColor(brush, BubbleFill);
        GdiPlus.GdipFillPath(g, brush, path);
        GdiPlus.GdipCreatePen1(BubbleEdge, Math.Max(1f, s), GdiPlus.UnitPixel, out var pen);
        GdiPlus.GdipDrawPath(g, pen, path);
        GdiPlus.GdipDeletePen(pen);
        GdiPlus.GdipDeletePath(path);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _text.Dispose();
        GdiPlus.Release();
    }
}
