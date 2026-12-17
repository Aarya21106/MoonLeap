using System.Runtime.InteropServices;

namespace MoonLeap.Platform.Windows.Ui;

/// <summary>
/// The few GDI+ flat-API calls the notch needs. GDI+ gives anti-aliased shapes and text into a premultiplied-alpha buffer,
/// which a layered window can show per pixel. Hand-written LibraryImport keeps it AOT-friendly and avoids System.Drawing.
/// </summary>
internal static unsafe partial class GdiPlus
{
    private const string Lib = "gdiplus.dll";

    public const int PixelFormat32bppPARGB = 0x000E200B;
    public const int SmoothingAntiAlias = 4;
    public const int TextAntiAlias = 4;
    /// <summary>Hinted grayscale anti-aliasing: stems snap to whole pixels, which is what keeps small text sharp.</summary>
    public const int TextAntiAliasGridFit = 3;
    public const int StringFormatNoClip = 0x4000;
    public const int UnitPixel = 2;
    public const int FontStyleRegular = 0;
    public const int FontStyleBold = 1;
    public const int LineCapRound = 2;
    public const int LineJoinRound = 2;
    public const int CombineModeReplace = 0, CombineModeExclude = 4;
    public const int StringFormatNoWrap = 0x1000;
    public const int StringFormatMeasureTrailingSpaces = 0x0800;

    [StructLayout(LayoutKind.Sequential)]
    public struct StartupInput
    {
        public uint Version;
        public nint DebugCallback;
        public int SuppressBackgroundThread;
        public int SuppressExternalCodecs;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RectF
    {
        public float X, Y, Width, Height;
        public RectF(float x, float y, float w, float h) { X = x; Y = y; Width = w; Height = h; }
    }

    [LibraryImport(Lib)] public static partial int GdiplusStartup(out nuint token, in StartupInput input, nint output);
    [LibraryImport(Lib)] public static partial void GdiplusShutdown(nuint token);

    [LibraryImport(Lib)] public static partial int GdipCreateBitmapFromScan0(int width, int height, int stride, int format, byte* scan0, out nint bitmap);
    [LibraryImport(Lib)] public static partial int GdipGetImageGraphicsContext(nint image, out nint graphics);
    [LibraryImport(Lib)] public static partial int GdipDisposeImage(nint image);
    [LibraryImport(Lib)] public static partial int GdipDeleteGraphics(nint graphics);
    [LibraryImport(Lib)] public static partial int GdipGraphicsClear(nint graphics, uint argb);
    [LibraryImport(Lib)] public static partial int GdipFlush(nint graphics, int intention);
    [LibraryImport(Lib)] public static partial int GdipSetSmoothingMode(nint graphics, int mode);
    [LibraryImport(Lib)] public static partial int GdipSetTextRenderingHint(nint graphics, int hint);
    [LibraryImport(Lib)] public static partial int GdipSetClipPath(nint graphics, nint path, int combineMode);
    [LibraryImport(Lib)] public static partial int GdipResetClip(nint graphics);

    [LibraryImport(Lib)] public static partial int GdipCreatePath(int fillMode, out nint path);
    [LibraryImport(Lib)] public static partial int GdipDeletePath(nint path);
    [LibraryImport(Lib)] public static partial int GdipAddPathLine(nint path, float x1, float y1, float x2, float y2);
    [LibraryImport(Lib)] public static partial int GdipAddPathArc(nint path, float x, float y, float w, float h, float startAngle, float sweepAngle);
    [LibraryImport(Lib)] public static partial int GdipClosePathFigure(nint path);
    [LibraryImport(Lib)] public static partial int GdipAddPathEllipse(nint path, float x, float y, float w, float h);

    [LibraryImport(Lib)] public static partial int GdipCreateSolidFill(uint argb, out nint brush);
    [LibraryImport(Lib)] public static partial int GdipSetSolidFillColor(nint brush, uint argb);
    [LibraryImport(Lib)] public static partial int GdipDeleteBrush(nint brush);
    [LibraryImport(Lib)] public static partial int GdipFillPath(nint graphics, nint brush, nint path);
    [LibraryImport(Lib)] public static partial int GdipFillEllipse(nint graphics, nint brush, float x, float y, float w, float h);

    [LibraryImport(Lib)] public static partial int GdipCreatePen1(uint argb, float width, int unit, out nint pen);
    [LibraryImport(Lib)] public static partial int GdipSetPenColor(nint pen, uint argb);
    [LibraryImport(Lib)] public static partial int GdipSetPenWidth(nint pen, float width);
    [LibraryImport(Lib)] public static partial int GdipSetPenLineCap197819(nint pen, int startCap, int endCap, int dashCap);
    [LibraryImport(Lib)] public static partial int GdipSetPenLineJoin(nint pen, int join);
    [LibraryImport(Lib)] public static partial int GdipDeletePen(nint pen);
    [LibraryImport(Lib)] public static partial int GdipDrawArc(nint graphics, nint pen, float x, float y, float w, float h, float startAngle, float sweepAngle);
    [LibraryImport(Lib)] public static partial int GdipDrawLine(nint graphics, nint pen, float x1, float y1, float x2, float y2);
    [LibraryImport(Lib)] public static partial int GdipDrawEllipse(nint graphics, nint pen, float x, float y, float w, float h);
    [LibraryImport(Lib)] public static partial int GdipDrawPath(nint graphics, nint pen, nint path);

    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf16)] public static partial int GdipCreateFontFamilyFromName(string name, nint collection, out nint family);
    [LibraryImport(Lib)] public static partial int GdipDeleteFontFamily(nint family);
    [LibraryImport(Lib)] public static partial int GdipCreateFont(nint family, float emSize, int style, int unit, out nint font);
    [LibraryImport(Lib)] public static partial int GdipDeleteFont(nint font);
    [LibraryImport(Lib)] public static partial int GdipCreateStringFormat(int formatAttributes, int language, out nint format);
    [LibraryImport(Lib)] public static partial int GdipDeleteStringFormat(nint format);
    [LibraryImport(Lib)] public static partial int GdipSetStringFormatFlags(nint format, int flags);
    [LibraryImport(Lib)] public static partial int GdipSetStringFormatLineAlign(nint format, int align);
    [LibraryImport(Lib)] public static partial int GdipSetStringFormatAlign(nint format, int align);
    [LibraryImport(Lib)] public static partial int GdipSetStringFormatTrimming(nint format, int trimming);

    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf16)]
    public static partial int GdipDrawString(nint graphics, string text, int length, nint font, in RectF layout, nint format, nint brush);

    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf16)]
    public static partial int GdipMeasureString(nint graphics, string text, int length, nint font, in RectF layout, nint format, out RectF bounds, out int codepointsFitted, out int linesFilled);

    [LibraryImport(Lib)] public static partial int GdipCreateHICONFromBitmap(nint bitmap, out nint hicon);

    private static readonly object StartupLock = new();
    private static int _users;
    private static nuint _token;

    /// <summary>Reference-counted startup, so the notch, the tray icon and the preview tool can each use GDI+.</summary>
    public static void Acquire()
    {
        lock (StartupLock)
        {
            if (_users++ > 0) return;
            var input = new StartupInput { Version = 1 };
            if (GdiplusStartup(out _token, in input, 0) != 0) { _users = 0; throw new InvalidOperationException("GDI+ failed to start."); }
        }
    }

    public static void Release()
    {
        lock (StartupLock)
        {
            if (_users == 0 || --_users > 0) return;
            GdiplusShutdown(_token);
        }
    }
}
