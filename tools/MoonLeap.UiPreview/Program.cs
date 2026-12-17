using System.IO.Compression;
using MoonLeap.Core.Settings;
using MoonLeap.Core.Ui;
using MoonLeap.Platform.Windows.Ui;

// Renders every notch state to PNG so the design can be reviewed without running the app.
//   MoonLeap.UiPreview <outDir> [scale]      notch sheet (sheet-dark.png, sheet-light.png)
//   MoonLeap.UiPreview --icon <file.ico>     writes the app icon (16/24/32/48/64/128/256 px)
if (args.Length >= 2 && args[0] == "--icon") { WriteIco(args[1]); Console.WriteLine($"wrote {args[1]}"); return; }

if (args.Length >= 1 && args[0] == "--live") { RunLive(); return; }
//   MoonLeap.UiPreview --companion <outDir>  renders every Moon companion state on dark and light backgrounds
if (args.Length >= 2 && args[0] == "--companion") { CompanionSheets(args[1]); return; }

var outDir = args.Length > 0 ? args[0] : ".";
var scale = args.Length > 1 ? float.Parse(args[1]) : 2f;
Directory.CreateDirectory(outDir);

NotchStatus[] states =
[
    new(NotchKind.Idle),
    new(NotchKind.Listening, "Listening…"),
    new(NotchKind.Listening, "open visual studio code and"),
    new(NotchKind.Thinking, "Understanding", "open chrome"),
    new(NotchKind.Working, "Opening", "Google Chrome"),
    new(NotchKind.Success, "Opened", "Google Chrome"),
    new(NotchKind.Warning, "Still open", "Cursor may be asking to save"),
    new(NotchKind.Error, "Not found", "no app called “Zorg”"),
    new(NotchKind.Question, "Close “Cursor”?", "Say yes or no, or press Y / N"),
];

using var renderer = new NotchRenderer();
foreach (var (name, light) in new[] { ("dark", false), ("light", true) })
    WritePng(Path.Combine(outDir, $"sheet-{name}.png"), Sheet(renderer, states, scale, light));
Console.WriteLine($"wrote sheets to {Path.GetFullPath(outDir)}");

static unsafe (int W, int H, byte[] Rgb) Sheet(NotchRenderer renderer, NotchStatus[] states, float scale, bool light)
{
    int rowH = (int)((NotchRenderer.MaxHeight + 22) * scale), width = (int)((NotchRenderer.MaxWidth + 60) * scale), height = rowH * states.Length;
    var rgb = new byte[width * height * 3];
    for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            // Stand-in desktop wallpaper: a soft gradient, with a faint boundary line between rows (= the screen top).
            var t = x / (float)width;
            byte r = (byte)((light ? 205 : 38) + (light ? 30 : 30) * t), g = (byte)((light ? 215 : 42) + (light ? 20 : 26) * (1 - t)), b = (byte)((light ? 235 : 70) + (light ? 15 : 60) * t);
            if (y % rowH == 0) { r = (byte)(r / 2); g = (byte)(g / 2); b = (byte)(b / 2); }
            var i = (y * width + x) * 3; rgb[i] = r; rgb[i + 1] = g; rgb[i + 2] = b;
        }

    var buffer = new byte[(int)((NotchRenderer.MaxWidth + 4) * scale) * (int)((NotchRenderer.MaxHeight + 4) * scale) * 4 + 64];
    int bw = (int)Math.Ceiling(NotchRenderer.MaxWidth * scale) + 4, bh = (int)Math.Ceiling(NotchRenderer.MaxHeight * scale) + 4;
    for (var row = 0; row < states.Length; row++)
    {
        var status = states[row];
        float w = status.Kind == NotchKind.Idle ? NotchRenderer.IdleWidth * scale : renderer.PreferredWidth(status, scale);
        float h = NotchRenderer.PreferredHeight(status.Kind) * scale;
        Array.Clear(buffer);
        fixed (byte* p = buffer)
            renderer.Draw(p, bw * 4, bw, bh, new NotchFrame(status, w, h, scale, 0.55, 0.7f, 1f, true));

        int left = (width - (int)w) / 2, top = row * rowH;
        for (var y = 0; y < (int)h + 1 && y < bh; y++)
            for (var x = 0; x < (int)w + 1 && x < bw; x++)
            {
                var s = (y * bw + x) * 4;
                float a = buffer[s + 3] / 255f;
                if (a <= 0) continue;
                var d = ((top + y) * width + left + x) * 3;
                rgb[d] = (byte)(buffer[s + 2] + rgb[d] * (1 - a));
                rgb[d + 1] = (byte)(buffer[s + 1] + rgb[d + 1] * (1 - a));
                rgb[d + 2] = (byte)(buffer[s] + rgb[d + 2] * (1 - a));
            }
    }
    return (width, height, rgb);
}

static void WritePng(string path, (int W, int H, byte[] Rgb) image) => File.WriteAllBytes(path, EncodePng(image.W, image.H, image.Rgb, 3));

static byte[] EncodePng(int width, int height, byte[] pixels, int channels)
{
    using var raw = new MemoryStream();
    for (var y = 0; y < height; y++) { raw.WriteByte(0); raw.Write(pixels, y * width * channels, width * channels); }
    using var compressed = new MemoryStream();
    using (var z = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true)) z.Write(raw.GetBuffer(), 0, (int)raw.Length);

    using var png = new MemoryStream();
    png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
    var header = new byte[13];
    WriteBe(header, 0, width); WriteBe(header, 4, height);
    header[8] = 8; header[9] = (byte)(channels == 4 ? 6 : 2);
    Chunk(png, "IHDR", header);
    Chunk(png, "IDAT", compressed.ToArray());
    Chunk(png, "IEND", []);
    return png.ToArray();
}

static void WriteBe(byte[] b, int at, int v) { b[at] = (byte)(v >> 24); b[at + 1] = (byte)(v >> 16); b[at + 2] = (byte)(v >> 8); b[at + 3] = (byte)v; }

static void Chunk(Stream s, string type, byte[] data)
{
    var len = new byte[4]; WriteBe(len, 0, data.Length); s.Write(len);
    var body = new byte[4 + data.Length];
    for (var i = 0; i < 4; i++) body[i] = (byte)type[i];
    data.CopyTo(body, 4);
    s.Write(body);
    uint crc = 0xFFFFFFFF;
    foreach (var by in body) { crc ^= by; for (var k = 0; k < 8; k++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1; }
    var c = new byte[4]; WriteBe(c, 0, (int)~crc); s.Write(c);
}

static unsafe void WriteIco(string path)
{
    int[] sizes = [16, 24, 32, 48, 64, 128, 256];
    var images = new List<byte[]>();
    foreach (var size in sizes)
    {
        var bgra = new byte[size * size * 4];
        fixed (byte* p = bgra) BrandIcon.Draw(p, size * 4, size);
        var rgba = new byte[bgra.Length]; // un-premultiply, BGRA -> RGBA
        for (var i = 0; i < bgra.Length; i += 4)
        {
            var a = bgra[i + 3];
            rgba[i] = a == 0 ? (byte)0 : (byte)Math.Min(255, bgra[i + 2] * 255 / a);
            rgba[i + 1] = a == 0 ? (byte)0 : (byte)Math.Min(255, bgra[i + 1] * 255 / a);
            rgba[i + 2] = a == 0 ? (byte)0 : (byte)Math.Min(255, bgra[i] * 255 / a);
            rgba[i + 3] = a;
        }
        images.Add(EncodePng(size, size, rgba, 4));
    }

    using var ico = new MemoryStream();
    using var w = new BinaryWriter(ico);
    w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
    var offset = 6 + 16 * sizes.Length;
    for (var i = 0; i < sizes.Length; i++)
    {
        w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i])); w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
        w.Write((byte)0); w.Write((byte)0); w.Write((short)1); w.Write((short)32);
        w.Write(images[i].Length); w.Write(offset);
        offset += images[i].Length;
    }
    foreach (var img in images) w.Write(img);
    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
    File.WriteAllBytes(path, ico.ToArray());
    File.WriteAllBytes(Path.ChangeExtension(path, ".png"), images[^1]);
}

// Shows the real notch window (and tray icon) for ~25 s, stepping through every state, so it can be screenshotted.
static void RunLive()
{
    using var notch = new NotchWindow(() => new MoonLeapSettings());
    notch.SettingsRequested += () => Console.WriteLine("tray: settings requested");
    notch.QuitRequested += () => Console.WriteLine("tray: quit requested");
    notch.Start();
    (NotchKind, string, string)[] script =
    [
        (NotchKind.Idle, "", ""), (NotchKind.Listening, "Listening", ""), (NotchKind.Listening, "Listening", "open visual studio code"),
        (NotchKind.Thinking, "Understanding", "open chrome"), (NotchKind.Working, "Opening", "Google Chrome"), (NotchKind.Success, "Opened", "Google Chrome"),
        (NotchKind.Question, "Close “Cursor”?", "Say yes or no, or press Y / N"), (NotchKind.Error, "Not found", "no app called “Zorg”"),
    ];
    Thread.Sleep(2000);
    foreach (var (kind, title, detail) in script)
    {
        Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff} {kind}");
        notch.Show(kind, title, detail);
        for (var i = 0; i < 30; i++) { notch.SetLevel(0.4f + 0.5f * MathF.Abs(MathF.Sin(i * 0.7f))); Thread.Sleep(100); }
    }
    notch.Show(NotchKind.Idle);
    Thread.Sleep(1500);
}

static unsafe void CompanionSheets(string outDir)
{
    Directory.CreateDirectory(outDir);
    const float scale = 2f;
    (CompanionState State, string Label, double? Heading, float Level, float Shake)[] rows =
    [
        (CompanionState.Idle, "", null, 0, 0),
        (CompanionState.Listening, "", null, 0.8f, 0),
        (CompanionState.Thinking, "Understanding", null, 0, 0),
        (CompanionState.Working, "Opening Chrome", 0.6, 0, 0),
        (CompanionState.Paused, "Paused", null, 0, 0),
        (CompanionState.Error, "Not found", null, 0, 5),
        (CompanionState.Done, "Done", null, 0, 0),
    ];
    using var renderer = new CompanionRenderer();
    int bw = (int)Math.Ceiling(CompanionRenderer.CanvasWidth * scale), bh = (int)Math.Ceiling(CompanionRenderer.CanvasHeight * scale);
    var buffer = new byte[bw * bh * 4];
    foreach (var (name, light) in new[] { ("dark", false), ("light", true) })
    {
        int rowH = bh + 16, width = bw + 40, height = rowH * rows.Length;
        var rgb = new byte[width * height * 3];
        for (var i = 0; i < rgb.Length; i += 3)
        {
            var t = (i / 3 % width) / (float)width;
            rgb[i] = (byte)(light ? 225 + 20 * t : 30 + 20 * t); rgb[i + 1] = (byte)(light ? 230 : 34); rgb[i + 2] = (byte)(light ? 240 : 52 + 40 * t);
        }
        for (var row = 0; row < rows.Length; row++)
        {
            var r = rows[row];
            Array.Clear(buffer);
            fixed (byte* p = buffer)
                renderer.Draw(p, bw * 4, bw, bh, new CompanionFrame(r.State, scale, 0.8, r.Level, r.Heading, 1f, r.Shake, r.Label, r.Label.Length, false, true));
            int left = 20, top = row * rowH + 8;
            for (var y = 0; y < bh; y++)
                for (var x = 0; x < bw; x++)
                {
                    var s = (y * bw + x) * 4;
                    float a = buffer[s + 3] / 255f;
                    if (a <= 0) continue;
                    var d = ((top + y) * width + left + x) * 3;
                    rgb[d] = (byte)Math.Min(255, buffer[s + 2] + rgb[d] * (1 - a));
                    rgb[d + 1] = (byte)Math.Min(255, buffer[s + 1] + rgb[d + 1] * (1 - a));
                    rgb[d + 2] = (byte)Math.Min(255, buffer[s] + rgb[d + 2] * (1 - a));
                }
        }
        WritePng(Path.Combine(outDir, $"companion-{name}.png"), (width, height, rgb));
    }
    Console.WriteLine($"wrote companion sheets to {Path.GetFullPath(outDir)}");
}
