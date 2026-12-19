using System.Runtime.InteropServices;

namespace MoonLeap.Platform.Windows.Ui;

/// <summary>A screenshot ready for a vision brain: JPEG bytes, already downscaled.</summary>
/// <param name="Method">How it was taken: "window" (PrintWindow) or "screen" (copied from the screen).</param>
public sealed record ScreenShot(byte[] Jpeg, int Width, int Height, string Method)
{
    public const string MediaType = "image/jpeg";
}

/// <summary>
/// Takes a picture of the window in front (or of the monitor under the pointer) for "what's on my screen". The window is drawn with
/// PrintWindow(PW_RENDERFULLCONTENT), which works for Chrome, UWP and WinUI apps and leaves out MoonLeap's own notch and moon; if that
/// comes back black, the same area is copied from the screen instead. The picture is cropped to the visible frame, scaled to at most
/// <see cref="MaxSide"/> pixels on its long side (half-tone filtering) and saved as JPEG with GDI+. Flat P/Invoke only: AOT-safe.
/// Privacy: nothing is blurred or hidden. A password box shows only dots on screen, so no secret is in the picture, but whatever else
/// is visible is. Callers must not capture when a privacy app (Settings &gt; Brains &gt; Privacy apps) is in front, and the brain
/// router never sends anything to a cloud brain while one is. Nothing is written to disk.
/// </summary>
public static unsafe partial class ScreenCapture
{
    /// <summary>The longest side of the picture sent; enough to read normal text, small enough for a local model.</summary>
    public const int MaxSide = 1280;

    /// <summary>JPEG quality tried first; lowered if the file would be over <see cref="MaxBytes"/>.</summary>
    public const int Quality = 70;

    /// <summary>The most bytes a picture may have (the brain clients refuse more).</summary>
    public const int MaxBytes = 1_500_000;

    /// <summary>The window in front, or null if there is none, it is minimised, or it cannot be drawn.</summary>
    public static ScreenShot? CaptureForeground(int maxSide = MaxSide) => CaptureWindow(GetForegroundWindow(), maxSide);

    /// <summary>One window (its visible frame, without the invisible resize border).</summary>
    public static ScreenShot? CaptureWindow(nint hwnd, int maxSide = MaxSide)
    {
        if (hwnd == 0 || IsIconic(hwnd) || !IsWindowVisible(hwnd)) return null;
        var previous = SetThreadDpiAwarenessContext(-4); // per-monitor v2: real pixels, matching the UI Automation rectangles
        try
        {
            if (!GetWindowRect(hwnd, out var window)) return null;
            var frame = DwmGetWindowAttribute(hwnd, DwmwaExtendedFrameBounds, out var ext, sizeof(Rect)) == 0 && ext.Width > 0 && ext.Height > 0 ? ext : window;
            if (window.Width <= 0 || window.Height <= 0 || window.Width > 16384 || window.Height > 16384) return null;
            var printed = Grab(window.Width, window.Height, dc => PrintWindow(hwnd, dc, PwRenderFullContent));
            if (printed is not null && !printed.MostlyBlack())
            {
                using (printed)
                {
                    var crop = new Rect { Left = frame.Left - window.Left, Top = frame.Top - window.Top, Right = frame.Right - window.Left, Bottom = frame.Bottom - window.Top };
                    crop = Clip(crop, window.Width, window.Height);
                    return Encode(printed, crop, maxSide, "window");
                }
            }
            printed?.Dispose();
            return CaptureArea(frame, maxSide);
        }
        finally { SetThreadDpiAwarenessContext(previous); }
    }

    /// <summary>The whole monitor the mouse pointer is on (what the user sees, MoonLeap's own windows included).</summary>
    public static ScreenShot? CaptureMonitorUnderCursor(int maxSide = MaxSide)
    {
        var previous = SetThreadDpiAwarenessContext(-4);
        try
        {
            if (!GetCursorPos(out var p)) return null;
            var monitor = MonitorFromPoint(p, MonitorDefaultToNearest);
            var info = new MonitorInfo { Size = sizeof(MonitorInfo) };
            return monitor != 0 && GetMonitorInfoW(monitor, ref info) ? CaptureArea(info.Monitor, maxSide) : null;
        }
        finally { SetThreadDpiAwarenessContext(previous); }
    }

    static ScreenShot? CaptureArea(Rect area, int maxSide)
    {
        if (area.Width <= 0 || area.Height <= 0) return null;
        var screen = GetDC(0);
        if (screen == 0) return null;
        try
        {
            using var copy = Grab(area.Width, area.Height, dc => BitBlt(dc, 0, 0, area.Width, area.Height, screen, area.Left, area.Top, SrcCopy | CaptureBlt));
            return copy is null ? null : Encode(copy, new Rect { Right = area.Width, Bottom = area.Height }, maxSide, "screen");
        }
        finally { ReleaseDC(0, screen); }
    }

    static Rect Clip(Rect r, int width, int height) => new()
    {
        Left = Math.Clamp(r.Left, 0, width - 1),
        Top = Math.Clamp(r.Top, 0, height - 1),
        Right = Math.Clamp(r.Right, 1, width),
        Bottom = Math.Clamp(r.Bottom, 1, height),
    };

    /// <summary>A 32-bit top-down DIB in its own memory DC, filled by <paramref name="draw"/>. Null if GDI refuses.</summary>
    static Dib? Grab(int width, int height, Func<nint, bool> draw)
    {
        var dib = Dib.Create(width, height);
        if (dib is null) return null;
        if (!draw(dib.Dc)) { dib.Dispose(); return null; }
        return dib;
    }

    static ScreenShot? Encode(Dib source, Rect crop, int maxSide, string method)
    {
        int cw = crop.Width, ch = crop.Height;
        if (cw <= 0 || ch <= 0) return null;
        double scale = Math.Min(1.0, (double)Math.Max(64, maxSide) / Math.Max(cw, ch));
        int tw = Math.Max(1, (int)Math.Round(cw * scale)), th = Math.Max(1, (int)Math.Round(ch * scale));
        using var target = Dib.Create(tw, th);
        if (target is null) return null;
        SetStretchBltMode(target.Dc, Halftone);
        SetBrushOrgEx(target.Dc, 0, 0, 0);
        if (!StretchBlt(target.Dc, 0, 0, tw, th, source.Dc, crop.Left, crop.Top, cw, ch, SrcCopy)) return null;

        GdiPlus.Acquire();
        try
        {
            if (GdiPlus.GdipCreateBitmapFromScan0(tw, th, tw * 4, PixelFormat32bppRgb, (byte*)target.Bits, out var bitmap) != 0) return null;
            try
            {
                if (JpegEncoder() is not { } clsid) return null;
                foreach (var quality in new[] { Quality, 50, 35 })
                {
                    var bytes = SaveJpeg(bitmap, clsid, quality);
                    if (bytes is null) return null;
                    if (bytes.Length <= MaxBytes) return new ScreenShot(bytes, tw, th, method);
                }
                return null;
            }
            finally { GdiPlus.GdipDisposeImage(bitmap); }
        }
        finally { GdiPlus.Release(); }
    }

    static Guid? cachedJpeg;

    /// <summary>The JPEG encoder's CLSID, looked up by MIME type (not hard-coded).</summary>
    static Guid? JpegEncoder()
    {
        if (cachedJpeg is { } known) return known;
        if (GdipGetImageEncodersSize(out var count, out var size) != 0 || count == 0 || size == 0) return null;
        var buffer = (byte*)NativeMemory.Alloc(size);
        try
        {
            if (GdipGetImageEncoders(count, size, buffer) != 0) return null;
            var codecs = (ImageCodecInfo*)buffer;
            for (int i = 0; i < count; i++)
            {
                var mime = Marshal.PtrToStringUni(codecs[i].MimeType);
                if (string.Equals(mime, "image/jpeg", StringComparison.OrdinalIgnoreCase)) return cachedJpeg = codecs[i].Clsid;
            }
            return null;
        }
        finally { NativeMemory.Free(buffer); }
    }

    static byte[]? SaveJpeg(nint bitmap, Guid clsid, int quality)
    {
        if (CreateStreamOnHGlobal(0, 1, out var stream) != 0 || stream == 0) return null;
        try
        {
            uint value = (uint)quality; // EncoderQuality takes one 32-bit value
            var parameters = new EncoderParameters
            {
                Count = 1,
                Parameter = new EncoderParameter { Guid = EncoderQuality, NumberOfValues = 1, Type = EncoderParameterValueTypeLong, Value = (nint)(&value) },
            };
            if (GdipSaveImageToStream(bitmap, stream, in clsid, &parameters) != 0) return null;
            var vtable = *(nint**)stream;
            ulong length;
            var seek = (delegate* unmanaged[Stdcall]<nint, long, uint, ulong*, int>)vtable[5]; // IStream::Seek
            if (seek(stream, 0, StreamSeekCur, &length) != 0 || length == 0 || length > int.MaxValue) return null;
            if (GetHGlobalFromStream(stream, out var global) != 0) return null;
            var data = GlobalLock(global);
            if (data == 0) return null;
            try
            {
                var bytes = new byte[(int)length];
                Marshal.Copy(data, bytes, 0, bytes.Length);
                return bytes;
            }
            finally { GlobalUnlock(global); }
        }
        finally { Marshal.Release(stream); }
    }

    /// <summary>A top-down 32-bit DIB section selected into a memory DC.</summary>
    sealed class Dib : IDisposable
    {
        public nint Dc { get; private init; }
        public nint Bits { get; private init; }
        public int Width { get; private init; }
        public int Height { get; private init; }
        nint bitmap, old;

        public static Dib? Create(int width, int height)
        {
            var dc = CreateCompatibleDC(0);
            if (dc == 0) return null;
            var header = new BitmapInfoHeader { Size = (uint)sizeof(BitmapInfoHeader), Width = width, Height = -height, Planes = 1, BitCount = 32 };
            var bmp = CreateDIBSection(dc, &header, 0, out var bits, 0, 0);
            if (bmp == 0 || bits == 0) { DeleteDC(dc); return null; }
            return new Dib { Dc = dc, Bits = bits, Width = width, Height = height, bitmap = bmp, old = SelectObject(dc, bmp) };
        }

        /// <summary>PrintWindow on a window that does not draw itself (some games, protected video) gives black: sample a grid.</summary>
        public bool MostlyBlack()
        {
            var px = (uint*)Bits;
            int dark = 0, total = 0;
            for (int y = Height / 10; y < Height; y += Math.Max(1, Height / 10))
                for (int x = Width / 10; x < Width; x += Math.Max(1, Width / 10))
                {
                    total++;
                    if ((px[(long)y * Width + x] & 0x00FFFFFF) == 0) dark++;
                }
            return total == 0 || dark * 10 >= total * 9;
        }

        public void Dispose()
        {
            if (Dc == 0) return;
            SelectObject(Dc, old);
            DeleteObject(bitmap);
            DeleteDC(Dc);
        }
    }

    // ---- Win32 -----------------------------------------------------------------------------------------------------------------

    const uint PwRenderFullContent = 2;
    const uint SrcCopy = 0x00CC0020, CaptureBlt = 0x40000000;
    const int Halftone = 4;
    const int DwmwaExtendedFrameBounds = 9;
    const uint MonitorDefaultToNearest = 2;
    const int PixelFormat32bppRgb = 0x00022009;
    const uint EncoderParameterValueTypeLong = 4;
    const uint StreamSeekCur = 1;
    static readonly Guid EncoderQuality = new("1d5be4b5-fa4a-452d-9cdd-5db35105e7eb");

    [StructLayout(LayoutKind.Sequential)]
    struct Rect
    {
        public int Left, Top, Right, Bottom;
        public readonly int Width => Right - Left;
        public readonly int Height => Bottom - Top;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Point { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    struct MonitorInfo { public int Size; public Rect Monitor; public Rect Work; public uint Flags; }

    [StructLayout(LayoutKind.Sequential)]
    struct BitmapInfoHeader
    {
        public uint Size; public int Width; public int Height; public ushort Planes; public ushort BitCount;
        public uint Compression; public uint SizeImage; public int XPelsPerMeter; public int YPelsPerMeter; public uint ClrUsed; public uint ClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct ImageCodecInfo
    {
        public Guid Clsid, FormatId;
        public nint CodecName, DllName, FormatDescription, FilenameExtension, MimeType;
        public uint Flags, Version, SigCount, SigSize;
        public nint SigPattern, SigMask;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct EncoderParameter { public Guid Guid; public uint NumberOfValues; public uint Type; public nint Value; }

    [StructLayout(LayoutKind.Sequential)]
    struct EncoderParameters { public uint Count; public EncoderParameter Parameter; }

    [LibraryImport("user32.dll")] private static partial nint GetForegroundWindow();
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool IsIconic(nint hwnd);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool IsWindowVisible(nint hwnd);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetWindowRect(nint hwnd, out Rect rect);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool PrintWindow(nint hwnd, nint hdc, uint flags);
    [LibraryImport("user32.dll")] private static partial nint GetDC(nint hwnd);
    [LibraryImport("user32.dll")] private static partial int ReleaseDC(nint hwnd, nint hdc);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetCursorPos(out Point point);
    [LibraryImport("user32.dll")] private static partial nint MonitorFromPoint(Point point, uint flags);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetMonitorInfoW(nint monitor, ref MonitorInfo info);
    [LibraryImport("user32.dll")] private static partial nint SetThreadDpiAwarenessContext(nint context);
    [LibraryImport("dwmapi.dll")] private static partial int DwmGetWindowAttribute(nint hwnd, int attribute, out Rect value, int size);

    [LibraryImport("gdi32.dll")] private static partial nint CreateCompatibleDC(nint hdc);
    [LibraryImport("gdi32.dll")] private static partial nint CreateDIBSection(nint hdc, BitmapInfoHeader* info, uint usage, out nint bits, nint section, uint offset);
    [LibraryImport("gdi32.dll")] private static partial nint SelectObject(nint hdc, nint obj);
    [LibraryImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DeleteObject(nint obj);
    [LibraryImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DeleteDC(nint hdc);
    [LibraryImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool BitBlt(nint dst, int x, int y, int w, int h, nint src, int sx, int sy, uint rop);
    [LibraryImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool StretchBlt(nint dst, int x, int y, int w, int h, nint src, int sx, int sy, int sw, int sh, uint rop);
    [LibraryImport("gdi32.dll")] private static partial int SetStretchBltMode(nint hdc, int mode);
    [LibraryImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetBrushOrgEx(nint hdc, int x, int y, nint previous);

    [LibraryImport("gdiplus.dll")] private static partial int GdipGetImageEncodersSize(out uint count, out uint size);
    [LibraryImport("gdiplus.dll")] private static partial int GdipGetImageEncoders(uint count, uint size, byte* encoders);
    [LibraryImport("gdiplus.dll")] private static partial int GdipSaveImageToStream(nint image, nint stream, in Guid clsid, EncoderParameters* parameters);

    [LibraryImport("ole32.dll")] private static partial int CreateStreamOnHGlobal(nint global, int deleteOnRelease, out nint stream);
    [LibraryImport("ole32.dll")] private static partial int GetHGlobalFromStream(nint stream, out nint global);
    [LibraryImport("kernel32.dll")] private static partial nint GlobalLock(nint global);
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GlobalUnlock(nint global);
}
