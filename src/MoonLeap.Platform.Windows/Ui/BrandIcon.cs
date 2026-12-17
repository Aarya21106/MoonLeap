using System.Runtime.InteropServices;

namespace MoonLeap.Platform.Windows.Ui;

/// <summary>
/// The MoonLeap mark: a blue rounded tile with a warm crescent moon and a small four-point spark beside it.
/// Drawn in code (any size, no image file), and the same drawing is exported to MoonLeap.ico by tools/MoonLeap.UiPreview.
/// </summary>
public static unsafe class BrandIcon
{
    private const uint Tile = 0xFF4C8DFF, TileDeep = 0xFF2F6FE6, Moon = 0xFFFFF3D6, Spark = 0xFFFFFFFF;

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
            // A deeper blue along the bottom right gives the flat tile a little light.
            GdiPlus.GdipSetSolidFillColor(brush, TileDeep);
            GdiPlus.GdipFillEllipse(g, brush, 22 * u, 26 * u, 62 * u, 62 * u);
            GdiPlus.GdipResetClip(g);

            // Crescent: a disc with an offset disc cut away, opening to the upper right.
            GdiPlus.GdipCreatePath(0, out var bite);
            GdiPlus.GdipAddPathEllipse(bite, 26.5f * u, 9.5f * u, 30 * u, 30 * u);
            GdiPlus.GdipSetClipPath(g, bite, GdiPlus.CombineModeExclude);
            GdiPlus.GdipSetSolidFillColor(brush, Moon);
            GdiPlus.GdipFillEllipse(g, brush, 13 * u, 15 * u, 36 * u, 36 * u);
            GdiPlus.GdipResetClip(g);
            GdiPlus.GdipDeletePath(bite);

            // Four-point spark, upper right.
            GdiPlus.GdipSetSolidFillColor(brush, Spark);
            GdiPlus.GdipCreatePath(0, out var spark);
            float sx = 47 * u, sy = 17 * u, arm = (size >= 32 ? 7.5f : 9f) * u, waist = 1.7f * u;
            GdiPlus.GdipAddPathLine(spark, sx, sy - arm, sx + waist, sy - waist);
            GdiPlus.GdipAddPathLine(spark, sx + waist, sy - waist, sx + arm, sy);
            GdiPlus.GdipAddPathLine(spark, sx + arm, sy, sx + waist, sy + waist);
            GdiPlus.GdipAddPathLine(spark, sx + waist, sy + waist, sx, sy + arm);
            GdiPlus.GdipAddPathLine(spark, sx, sy + arm, sx - waist, sy + waist);
            GdiPlus.GdipAddPathLine(spark, sx - waist, sy + waist, sx - arm, sy);
            GdiPlus.GdipAddPathLine(spark, sx - arm, sy, sx - waist, sy - waist);
            GdiPlus.GdipClosePathFigure(spark);
            GdiPlus.GdipFillPath(g, brush, spark);
            GdiPlus.GdipDeletePath(spark);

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
