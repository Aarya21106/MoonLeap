using MoonLeap.Core.Ui;

namespace MoonLeap.Platform.Windows.Ui;

/// <summary>One frame of the notch: what to say, how big the black shape is right now, and the animation clock.</summary>
/// <param name="Width">Current shape width in pixels (animated, so it is usually between two layout sizes).</param>
/// <param name="Scale">Pixels per design unit (DPI scale times the size setting).</param>
/// <param name="Time">Seconds since the notch started; drives bars and spinner.</param>
/// <param name="Level">Microphone level 0..1.</param>
/// <param name="ContentAlpha">0..1 fade for the icon and text while the shape resizes.</param>
public readonly record struct NotchFrame(NotchStatus Status, float Width, float Height, float Scale, double Time, float Level, float ContentAlpha, bool ShowMic);

/// <summary>
/// Draws the notch into a premultiplied-alpha pixel buffer: a black shape flush with the top of the screen
/// (flat top, rounded bottom corners), plus an icon and one or two lines of text. Shapes are GDI+; text is GDI
/// ClearType (see <see cref="GdiText"/>), because GDI+ text is soft at these sizes. Layout is in design units
/// (1 unit = 1 px at 100% DPI) multiplied by <see cref="NotchFrame.Scale"/>.
/// </summary>
public sealed unsafe class NotchRenderer : IDisposable
{
    public const float IdleWidth = 72, IdleHeight = 6, ActiveHeight = 36, QuestionHeight = 62, MaxWidth = 480;
    public const float MaxHeight = QuestionHeight;

    private const uint Black = 0xFF000000, White = 0xFFFFFFFF, Muted = 0xFFB4B4B4;
    private const uint Accent = 0xFF6CA8FF, Success = 0xFF4FFFB0, Warning = 0xFFFF8A3D, Danger = 0xFFF45D5D;
    private const float PadLeft = 14, IconBox = 18, IconGap = 10, PadRight = 16;

    private readonly GdiText _text = new();
    private bool _disposed;

    public NotchRenderer() => GdiPlus.Acquire();

    private float TextWidth(string text, bool primary) => _text.Measure(text, primary);

    /// <summary>Width in pixels the shape needs to show this status without cutting the text, within sensible limits.</summary>
    public float PreferredWidth(NotchStatus status, float scale)
    {
        _text.SetScale(scale);
        float textWidth = status.Kind == NotchKind.Question
            ? Math.Max(TextWidth(status.Title, true), TextWidth(status.Detail, false))
            : TextWidth(status.Title, true) + (status.Detail.Length > 0 ? 9 * scale + TextWidth(status.Detail, false) : 0);
        var width = (PadLeft + IconBox + IconGap + PadRight) * scale + textWidth + 2 * scale;
        var min = (status.Kind == NotchKind.Listening ? 190f : 150f) * scale;
        var max = (status.Kind == NotchKind.Question ? MaxWidth : 440f) * scale;
        return Math.Clamp(width, min, max);
    }

    public static float PreferredHeight(NotchKind kind) => kind switch
    {
        NotchKind.Idle => IdleHeight,
        NotchKind.Question => QuestionHeight,
        _ => ActiveHeight,
    };

    /// <summary>Renders into a top-down BGRA premultiplied buffer of <paramref name="bufferWidth"/> x <paramref name="bufferHeight"/> pixels.</summary>
    public void Draw(byte* pixels, int stride, int bufferWidth, int bufferHeight, in NotchFrame f)
    {
        _text.SetScale(f.Scale);
        if (GdiPlus.GdipCreateBitmapFromScan0(bufferWidth, bufferHeight, stride, GdiPlus.PixelFormat32bppPARGB, pixels, out var bitmap) != 0) return;
        GdiPlus.GdipGetImageGraphicsContext(bitmap, out var g);
        try
        {
            GdiPlus.GdipGraphicsClear(g, 0);
            GdiPlus.GdipSetSmoothingMode(g, GdiPlus.SmoothingAntiAlias);

            float w = Math.Min(f.Width, bufferWidth), h = Math.Min(f.Height, bufferHeight);
            if (w < 2 || h < 2) return;
            var s = f.Scale;
            var r = Math.Min(h / 2f, 18f * s);

            GdiPlus.GdipCreateSolidFill(Black, out var brush);
            GdiPlus.GdipCreatePath(0, out var shape);
            GdiPlus.GdipAddPathLine(shape, 0, 0, w, 0);
            GdiPlus.GdipAddPathLine(shape, w, 0, w, h - r);
            GdiPlus.GdipAddPathArc(shape, w - 2 * r, h - 2 * r, 2 * r, 2 * r, 0, 90);
            GdiPlus.GdipAddPathLine(shape, w - r, h, r, h);
            GdiPlus.GdipAddPathArc(shape, 0, h - 2 * r, 2 * r, 2 * r, 90, 90);
            GdiPlus.GdipClosePathFigure(shape);
            GdiPlus.GdipFillPath(g, brush, shape);

            if (h > 12 * s) DrawRim(g, w, h, r, s);
            var content = f.ContentAlpha > 0.02f && h >= 24 * s;
            if (content) DrawIcon(g, brush, f.Status.Kind, (PadLeft + IconBox / 2f) * s, h / 2f, s, f.Time, f.Level, f.ShowMic, f.ContentAlpha);

            GdiPlus.GdipDeletePath(shape);
            GdiPlus.GdipDeleteBrush(brush);
            GdiPlus.GdipFlush(g, 1); // shapes must be in the buffer before the text is blended over them
            if (content) DrawText(new Target(pixels, stride, bufferWidth, bufferHeight), w, h, s, in f);
        }
        finally
        {
            GdiPlus.GdipDeleteGraphics(g);
            GdiPlus.GdipDisposeImage(bitmap);
        }
    }

    private readonly record struct Target(nint Pixels, int Stride, int Width, int Height)
    {
        public Target(byte* pixels, int stride, int width, int height) : this((nint)pixels, stride, width, height) { }
    }

    // A faint highlight along the sides and bottom so the notch stays readable on a black wallpaper (never along the screen edge).
    private static void DrawRim(nint g, float w, float h, float r, float s)
    {
        const float i = 0.5f;
        GdiPlus.GdipCreatePath(0, out var rim);
        GdiPlus.GdipAddPathLine(rim, w - i, 0, w - i, h - r);
        GdiPlus.GdipAddPathArc(rim, w - 2 * r + i, h - 2 * r + i, 2 * r - 2 * i, 2 * r - 2 * i, 0, 90);
        GdiPlus.GdipAddPathLine(rim, w - r, h - i, r, h - i);
        GdiPlus.GdipAddPathArc(rim, i, h - 2 * r + i, 2 * r - 2 * i, 2 * r - 2 * i, 90, 90);
        GdiPlus.GdipAddPathLine(rim, i, h - r, i, 0);
        GdiPlus.GdipCreatePen1(0x24FFFFFF, Math.Max(1f, s), GdiPlus.UnitPixel, out var pen);
        GdiPlus.GdipDrawPath(g, pen, rim);
        GdiPlus.GdipDeletePen(pen);
        GdiPlus.GdipDeletePath(rim);
    }

    private static uint Fade(uint argb, float alpha)
    {
        var a = (uint)Math.Clamp((argb >> 24) * alpha, 0, 255);
        return (argb & 0x00FFFFFFu) | (a << 24);
    }

    private void DrawText(Target t, float w, float h, float s, in NotchFrame f)
    {
        var a = f.ContentAlpha;
        var status = f.Status;
        float cx = (PadLeft + IconBox / 2f) * s, cy = h / 2f;
        float textX = (PadLeft + IconBox + IconGap) * s;
        float textW = Math.Max(0, w - textX - PadRight * s);
        if (status.Kind == NotchKind.Question)
        {
            Text(t, "?", true, cx - 9 * s, cy - 9.5f * s, 18 * s, 18 * s, Fade(Accent, a), center: true);
            Text(t, status.Title, true, textX, cy - 20 * s, textW, 18 * s, Fade(White, a));
            Text(t, status.Detail, false, textX, cy + 1 * s, textW, 18 * s, Fade(Muted, a));
            return;
        }

        var titleW = Math.Min(TextWidth(status.Title, true) + 2 * s, textW);
        Text(t, status.Title, true, textX, 0, titleW, h, Fade(White, a));
        if (status.Detail.Length > 0)
        {
            var detailX = textX + titleW + 7 * s;
            Text(t, status.Detail, false, detailX, 0, Math.Max(0, w - detailX - PadRight * s), h, Fade(Muted, a));
        }
    }

    // Whole-pixel boxes: GDI text always lands on the pixel grid.
    private void Text(Target t, string text, bool primary, float x, float y, float w, float h, uint color, bool center = false) =>
        _text.Draw((byte*)t.Pixels, t.Stride, t.Width, t.Height, text, primary,
            (int)MathF.Round(x), (int)MathF.Round(y), (int)MathF.Round(w), (int)MathF.Round(h), color, center);

    private static void DrawIcon(nint g, nint brush, NotchKind kind, float cx, float cy, float s, double t, float level, bool showMic, float a)
    {
        GdiPlus.GdipCreatePen1(White, 2f * s, GdiPlus.UnitPixel, out var pen);
        GdiPlus.GdipSetPenLineCap197819(pen, GdiPlus.LineCapRound, GdiPlus.LineCapRound, 0);
        GdiPlus.GdipSetPenLineJoin(pen, GdiPlus.LineJoinRound);
        try
        {
            switch (kind)
            {
                case NotchKind.Listening:
                    DrawBars(g, pen, cx, cy, s, t, level, showMic, Fade(Accent, a));
                    break;

                case NotchKind.Thinking:
                case NotchKind.Working:
                {
                    var color = kind == NotchKind.Working ? Accent : White;
                    GdiPlus.GdipSetPenColor(pen, Fade(color, a * 0.18f));
                    GdiPlus.GdipDrawEllipse(g, pen, cx - 7 * s, cy - 7 * s, 14 * s, 14 * s);
                    GdiPlus.GdipSetPenColor(pen, Fade(color, a));
                    var start = (float)(t * 300 % 360);
                    GdiPlus.GdipDrawArc(g, pen, cx - 7 * s, cy - 7 * s, 14 * s, 14 * s, start, 90);
                    break;
                }

                case NotchKind.Success:
                    Badge(g, brush, cx, cy, s, Fade(Success, a * 0.16f));
                    GdiPlus.GdipSetPenColor(pen, Fade(Success, a));
                    GdiPlus.GdipDrawLine(g, pen, cx - 4 * s, cy + 0.5f * s, cx - 1.2f * s, cy + 3.3f * s);
                    GdiPlus.GdipDrawLine(g, pen, cx - 1.2f * s, cy + 3.3f * s, cx + 4.2f * s, cy - 3 * s);
                    break;

                case NotchKind.Error:
                    Badge(g, brush, cx, cy, s, Fade(Danger, a * 0.16f));
                    GdiPlus.GdipSetPenColor(pen, Fade(Danger, a));
                    GdiPlus.GdipDrawLine(g, pen, cx - 3.2f * s, cy - 3.2f * s, cx + 3.2f * s, cy + 3.2f * s);
                    GdiPlus.GdipDrawLine(g, pen, cx + 3.2f * s, cy - 3.2f * s, cx - 3.2f * s, cy + 3.2f * s);
                    break;

                case NotchKind.Warning:
                    Badge(g, brush, cx, cy, s, Fade(Warning, a * 0.16f));
                    GdiPlus.GdipSetPenColor(pen, Fade(Warning, a));
                    GdiPlus.GdipDrawLine(g, pen, cx, cy - 4.5f * s, cx, cy + 1f * s);
                    GdiPlus.GdipDrawLine(g, pen, cx, cy + 4f * s, cx, cy + 4.1f * s);
                    break;

                case NotchKind.Question:
                    Badge(g, brush, cx, cy, s, Fade(Accent, a * 0.18f)); // the "?" is text, drawn in DrawText
                    break;
            }
        }
        finally { GdiPlus.GdipDeletePen(pen); }
    }

    private static void Badge(nint g, nint brush, float cx, float cy, float s, uint color)
    {
        GdiPlus.GdipSetSolidFillColor(brush, color);
        GdiPlus.GdipFillEllipse(g, brush, cx - 9 * s, cy - 9 * s, 18 * s, 18 * s);
    }

    private static void DrawBars(nint g, nint pen, float cx, float cy, float s, double t, float level, bool showMic, uint color)
    {
        const int count = 4;
        float barW = 2.6f * s, gap = 2.4f * s, minH = 4f * s, maxH = 16f * s;
        float total = count * barW + (count - 1) * gap;
        GdiPlus.GdipSetPenColor(pen, color);
        GdiPlus.GdipSetPenWidth(pen, barW);
        for (var i = 0; i < count; i++)
        {
            // Idle breathing keeps the bars alive in silence; the real level lifts them while speaking.
            var breathe = 0.16f + 0.1f * (float)Math.Sin(t * 3.2 + i * 1.1);
            var voice = showMic ? Math.Clamp(level, 0f, 1f) * (0.55f + 0.45f * (float)Math.Sin(t * 8 + i * 1.9)) : 0f;
            var amp = Math.Clamp(Math.Max(breathe, voice), 0f, 1f);
            var half = (minH + (maxH - minH) * amp) / 2f - barW / 2f;
            var x = cx - total / 2f + barW / 2f + i * (barW + gap);
            GdiPlus.GdipDrawLine(g, pen, x, cy - half, x, cy + half);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _text.Dispose();
        GdiPlus.Release();
    }
}
