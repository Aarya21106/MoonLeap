using System.Runtime.InteropServices;

namespace MoonLeap.Platform.Windows.Ui;

/// <summary>
/// The MoonLeap mark: a blue rounded tile, a black notch hanging from the top edge, and three sound bars below it.
/// Drawn in code (any size, no image file), and the same drawing is exported to MoonLeap.ico by tools/MoonLeap.UiPreview.
/// </summary>
public static unsafe class BrandIcon
{
    private const uint Tile = 0xFF4C8DFF, NotchBlack = 0xFF0A0A0A, Bars = 0xFFFFFFFF;

    public static void Draw(byte* pixels, int stride, int size)
    {
        GdiPlus.Acquire();
        GdiPlus.GdipCreateBitmapFromScan0(size, size, stride, GdiPlus.PixelFormat32bppPARGB, pixels, out var bitmap);
        GdiPlus.GdipGetImageGraphicsContext(bitmap, out var g);
        try
        {
            GdiPlus.GdipGraphicsClear(g, 0);
            GdiPlus.GdipSetSmoothingMode(g, GdiPlus.SmoothingAntiAlias);
            float u = size / 64f; // design grid: 64 x 64

            GdiPlus.GdipCreateSolidFill(Tile, out var brush);
            var tile = RoundedRect(0, 0, 64 * u, 64 * u, 15 * u);
            GdiPlus.GdipFillPath(g, brush, tile);
            GdiPlus.GdipSetClipPath(g, tile, 0);

            // Notch: flat top on the tile edge, rounded bottom corners.
            GdiPlus.GdipSetSolidFillColor(brush, NotchBlack);
            var notch = RoundedRect(17 * u, -12 * u, 30 * u, 12 * u + 17 * u, 8.5f * u);
            GdiPlus.GdipFillPath(g, brush, notch);
            GdiPlus.GdipDeletePath(notch);
            GdiPlus.GdipResetClip(g);

            // Sound bars.
            GdiPlus.GdipCreatePen1(Bars, 5.4f * u, GdiPlus.UnitPixel, out var pen);
            GdiPlus.GdipSetPenLineCap197819(pen, GdiPlus.LineCapRound, GdiPlus.LineCapRound, 0);
            float[] half = [5.5f, 10f, 7f];
            for (var i = 0; i < 3; i++)
            {
                var x = (22 + i * 10) * u;
                GdiPlus.GdipDrawLine(g, pen, x, (42 - half[i]) * u, x, (42 + half[i]) * u);
            }
            GdiPlus.GdipDeletePen(pen);
            GdiPlus.GdipDeletePath(tile);
            GdiPlus.GdipDeleteBrush(brush);
        }
        finally
        {
            GdiPlus.GdipDeleteGraphics(g);
            GdiPlus.GdipDisposeImage(bitmap);
            GdiPlus.Release();
        }
    }

    /// <summary>A Win32 HICON of the mark (caller destroys it with DestroyIcon).</summary>
    public static nint CreateHIcon(int size)
    {
        GdiPlus.Acquire();
        var stride = size * 4;
        var buffer = (byte*)NativeMemory.AllocZeroed((nuint)(stride * size));
        try
        {
            Draw(buffer, stride, size);
            GdiPlus.GdipCreateBitmapFromScan0(size, size, stride, GdiPlus.PixelFormat32bppPARGB, buffer, out var bitmap);
            GdiPlus.GdipCreateHICONFromBitmap(bitmap, out var icon);
            GdiPlus.GdipDisposeImage(bitmap);
            return icon;
        }
        finally { NativeMemory.Free(buffer); GdiPlus.Release(); }
    }

    private static nint RoundedRect(float x, float y, float w, float h, float r)
    {
        GdiPlus.GdipCreatePath(0, out var p);
        float d = r * 2;
        GdiPlus.GdipAddPathArc(p, x, y, d, d, 180, 90);
        GdiPlus.GdipAddPathArc(p, x + w - d, y, d, d, 270, 90);
        GdiPlus.GdipAddPathArc(p, x + w - d, y + h - d, d, d, 0, 90);
        GdiPlus.GdipAddPathArc(p, x, y + h - d, d, d, 90, 90);
        GdiPlus.GdipClosePathFigure(p);
        return p;
    }
}
