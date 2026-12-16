using System.Runtime.InteropServices;

namespace MoonLeap.Platform.Windows.Ui;

/// <summary>
/// Notch text, drawn by GDI with ClearType: the same hinted, sub-pixel rendering native Windows UI uses, which stays
/// sharp at small sizes where GDI+ grayscale anti-aliasing turns soft. GDI cannot draw into a per-pixel-alpha buffer
/// (it discards alpha), so each string is rendered white-on-black into a private mask and the mask's per-channel
/// coverage is then blended into the target in the wanted colour.
/// </summary>
internal sealed unsafe partial class GdiText : IDisposable
{
    private const string Face = "Segoe UI";
    private const int WeightRegular = 400, WeightSemibold = 600;
    private const uint ClearTypeQuality = 5, DefaultCharset = 1;
    private const int Transparent = 1;
    private const uint DtCenter = 0x1, DtVCenter = 0x4, DtSingleLine = 0x20, DtNoClip = 0x100, DtNoPrefix = 0x800, DtEndEllipsis = 0x8000;
    private const int Bleed = 2; // ClearType fringes and overhangs may fall just outside the layout box

    private nint _dc, _dib, _oldBitmap, _oldFont, _primary, _secondary;
    private byte* _mask;
    private int _maskW, _maskH;
    private float _scale;

    public GdiText()
    {
        _dc = CreateCompatibleDC(0);
        SetBkMode(_dc, Transparent);
        SetTextColor(_dc, 0x00FFFFFF);
    }

    /// <summary>Creates the two fonts at whole-pixel sizes for this scale (title semibold, detail regular).</summary>
    public void SetScale(float scale)
    {
        if (_primary != 0 && Math.Abs(_scale - scale) < 0.001f) return;
        DeleteFonts();
        _primary = NewFont(13f * scale, WeightSemibold);
        _secondary = NewFont(12.5f * scale, WeightRegular);
        _scale = scale;
    }

    private static nint NewFont(float pixels, int weight) =>
        CreateFontW(-(int)MathF.Round(pixels, MidpointRounding.AwayFromZero), 0, 0, 0, weight, 0, 0, 0, DefaultCharset, 0, 0, ClearTypeQuality, 0, Face);

    private void Select(bool primary)
    {
        var previous = SelectObject(_dc, primary ? _primary : _secondary);
        if (_oldFont == 0) _oldFont = previous;
    }

    public float Measure(string text, bool primary)
    {
        if (text.Length == 0) return 0;
        Select(primary);
        return GetTextExtentPoint32W(_dc, text, text.Length, out var size) ? size.X : 0;
    }

    /// <summary>
    /// Draws one line, vertically centred in the box, into a top-down premultiplied BGRA buffer. Text that does not fit
    /// ends with "…". The alpha of <paramref name="argb"/> fades the text.
    /// </summary>
    public void Draw(byte* pixels, int stride, int width, int height, string text, bool primary, int x, int y, int w, int h, uint argb, bool center)
    {
        var alpha = (int)(argb >> 24);
        if (text.Length == 0 || w < 4 || alpha == 0 || !EnsureMask(width, height)) return;

        int x0 = Math.Max(0, x - Bleed), x1 = Math.Min(width, x + w + Bleed), y0 = Math.Max(0, y), y1 = Math.Min(height, y + h);
        if (x0 >= x1 || y0 >= y1) return;
        for (var row = y0; row < y1; row++) new Span<byte>(_mask + (row * _maskW + x0) * 4, (x1 - x0) * 4).Clear();

        Select(primary);
        var box = new Rect { Left = x, Top = y, Right = x + w, Bottom = y + h };
        DrawTextW(_dc, text, text.Length, ref box, DtSingleLine | DtVCenter | DtNoPrefix | DtNoClip | (center ? DtCenter : DtEndEllipsis));
        GdiFlush();

        int cb = (int)(argb & 0xFF), cg = (int)(argb >> 8 & 0xFF), cr = (int)(argb >> 16 & 0xFF);
        for (var row = y0; row < y1; row++)
        {
            var m = _mask + (row * _maskW + x0) * 4;
            var d = pixels + row * stride + x0 * 4;
            for (var col = x0; col < x1; col++, m += 4, d += 4)
            {
                if ((m[0] | m[1] | m[2]) == 0) continue;
                // Each colour channel has its own coverage: that is the sub-pixel sharpness.
                int kb = m[0] * alpha / 255, kg = m[1] * alpha / 255, kr = m[2] * alpha / 255;
                d[0] = (byte)((cb * kb + d[0] * (255 - kb) + 127) / 255);
                d[1] = (byte)((cg * kg + d[1] * (255 - kg) + 127) / 255);
                d[2] = (byte)((cr * kr + d[2] * (255 - kr) + 127) / 255);
                d[3] = (byte)(d[3] + (255 - d[3]) * Math.Max(kb, Math.Max(kg, kr)) / 255);
            }
        }
    }

    private bool EnsureMask(int width, int height)
    {
        if (_dib != 0 && _maskW == width && _maskH == height) return true;
        ReleaseMask();
        var info = new BitmapInfoHeader { Size = (uint)sizeof(BitmapInfoHeader), Width = width, Height = -height /* top-down */, Planes = 1, BitCount = 32 };
        void* bits;
        _dib = CreateDIBSection(0, in info, 0, &bits, 0, 0);
        if (_dib == 0) return false;
        _mask = (byte*)bits;
        _maskW = width; _maskH = height;
        _oldBitmap = SelectObject(_dc, _dib);
        return true;
    }

    private void ReleaseMask()
    {
        if (_dib == 0) return;
        SelectObject(_dc, _oldBitmap);
        DeleteObject(_dib);
        _dib = 0; _mask = null;
    }

    private void DeleteFonts()
    {
        if (_oldFont != 0) { SelectObject(_dc, _oldFont); _oldFont = 0; }
        if (_primary != 0) { DeleteObject(_primary); DeleteObject(_secondary); _primary = _secondary = 0; }
    }

    public void Dispose()
    {
        if (_dc == 0) return;
        DeleteFonts();
        ReleaseMask();
        DeleteDC(_dc);
        _dc = 0;
    }

    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public uint Size; public int Width, Height; public ushort Planes, BitCount;
        public uint Compression, SizeImage; public int XPelsPerMeter, YPelsPerMeter; public uint ClrUsed, ClrImportant;
    }

    [LibraryImport("gdi32.dll")] private static partial nint CreateCompatibleDC(nint hdc);
    [LibraryImport("gdi32.dll")] private static partial int DeleteDC(nint hdc);
    [LibraryImport("gdi32.dll")] private static partial nint CreateDIBSection(nint hdc, in BitmapInfoHeader info, uint usage, void** bits, nint section, uint offset);
    [LibraryImport("gdi32.dll")] private static partial nint SelectObject(nint hdc, nint obj);
    [LibraryImport("gdi32.dll")] private static partial int DeleteObject(nint obj);
    [LibraryImport("gdi32.dll")] private static partial int SetBkMode(nint hdc, int mode);
    [LibraryImport("gdi32.dll")] private static partial uint SetTextColor(nint hdc, uint color);
    [LibraryImport("gdi32.dll")] private static partial int GdiFlush();

    [LibraryImport("gdi32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateFontW(int height, int width, int escapement, int orientation, int weight, uint italic, uint underline, uint strikeOut,
        uint charSet, uint outPrecision, uint clipPrecision, uint quality, uint pitchAndFamily, string face);

    [LibraryImport("gdi32.dll", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetTextExtentPoint32W(nint hdc, string text, int count, out Point size);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int DrawTextW(nint hdc, string text, int count, ref Rect box, uint format);
}
