using System.Diagnostics;
using System.Text.Json;
using Daxon.Speech;
using SherpaOnnx;

// Usage: Daxon.Eval --parse <in.jsonl> <out.jsonl>
// Reads {"text": ...} lines and writes what the regex parser makes of each, in the label shape of data/commands/utterances.jsonl.
// Also writes the valid Windows settings names next to the output (settings_names.json). Used by tools/label_corpus.py as a suggestion only.
if (args.Length >= 3 && args[0] == "--parse")
{
    var written = new List<string>();
    foreach (var line in File.ReadLines(args[1]).Where(l => l.Trim().Length > 0))
    {
        using var doc = JsonDocument.Parse(line);
        var text = doc.RootElement.GetProperty("text").GetString() ?? "";
        var (intent, slots) = Daxon.Core.Nlu.ParseLabel.Of(text);
        written.Add(JsonSerializer.Serialize(new { text, intent, slots }));
    }
    File.WriteAllLines(args[2], written);
    File.WriteAllText(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(args[2]))!, "settings_names.json"),
        JsonSerializer.Serialize(Daxon.Core.Nlu.SystemSettings.Entries.Select(e => e.DisplayName).Order().ToArray()));
    Console.WriteLine($"parsed {written.Count} lines");
    return;
}

// Usage: Daxon.Eval <wav> <startSec> <endSec> <modelDir> [hotwordsFile]
// Runs one clip through an offline NeMo transducer (Parakeet) model, optionally with a hotwords file.

// Usage: Daxon.Eval --variants <wav or folder> <modelDir> [otherModelDir]
// Decodes each recording several ways (as is, padded with silence, boosted 12 dB, both, and optionally another model) so settings can be compared on your own voice.
if (args.Length >= 3 && args[0] == "--variants")
{
    var files = Directory.Exists(args[1]) ? Directory.GetFiles(args[1], "*.wav").Order().ToArray() : [args[1]];
    var models = args.Skip(2).Select(d => (Name: Path.GetFileName(d), Rec: MakeRecognizer(d))).ToList();
    float[]? previous = null;
    foreach (var file in files)
    {
        var audio = ReadWav(file);
        var heard = File.Exists(Path.ChangeExtension(file, ".txt")) ? File.ReadAllText(Path.ChangeExtension(file, ".txt")).Trim() : "";
        Console.WriteLine($"{Path.GetFileName(file)}  ({audio.Length / 16000.0:F1} s)  live: \"{heard}\"");
        foreach (var (name, rec) in models)
        {
            foreach (var (label, data) in new (string, float[])[]
            {
                ("raw", audio), ("pad", Pad(audio)), ("boost12", Gain(audio, 4f)), ("pad+boost12", Pad(Gain(audio, 4f))),
            })
            {
                using var st = rec.CreateStream();
                st.AcceptWaveform(16000, data);
                rec.Decode(st);
                Console.WriteLine($"   {name,-12} {label,-12} {st.Result.Text.Trim()}");
            }
            // ctx: the previous recording plus a short gap in front, as if the model had just heard you speak. The previous words are cut from the result.
            if (previous is not null)
            {
                var joined = previous.Concat(new float[4800]).Concat(audio).ToArray();
                using var pst = rec.CreateStream(); pst.AcceptWaveform(16000, previous); rec.Decode(pst);
                var prefix = pst.Result.Text.Trim();
                using var st = rec.CreateStream(); st.AcceptWaveform(16000, joined); rec.Decode(st);
                var full = st.Result.Text.Trim();
                var cut = full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? full[prefix.Length..].Trim() : $"[prefix not found] {full}";
                Console.WriteLine($"   {name,-12} {"ctx",-12} {cut}");
            }
        }
        previous = audio;
    }
    return;
}

// Usage: Daxon.Eval --live <wav or folder> <modelDir>
// Runs recordings through the same ParakeetRecognizer the app uses (silence padding, long audio cut at pauses).
if (args.Length >= 3 && args[0] == "--live")
{
    // DAXON_EVAL_HOTWORDS="Discord;Google Chrome" biases decoding like the app's name hotwords; DAXON_EVAL_SCORE sets the boost.
    var evalWords = Environment.GetEnvironmentVariable("DAXON_EVAL_HOTWORDS")?.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    float evalScore = float.TryParse(Environment.GetEnvironmentVariable("DAXON_EVAL_SCORE"), System.Globalization.CultureInfo.InvariantCulture, out var sc) ? sc : 2.0f;
    using var live = new ParakeetRecognizer(args[2], TimeSpan.FromMinutes(5), evalWords is { Length: > 0 } ? () => evalWords : null, evalScore);
    await live.Prepare();
    foreach (var file in Directory.Exists(args[1]) ? Directory.GetFiles(args[1], "*.wav").Order().ToArray() : [args[1]])
    {
        var liveSw = Stopwatch.StartNew();
        var text = await live.TranscribeAsync(ReadWav(file));
        Console.WriteLine($"{Path.GetFileName(file)} ({liveSw.ElapsedMilliseconds} ms): {text}");
    }
    var liveProc = Process.GetCurrentProcess();
    Console.WriteLine($"peak working set {liveProc.PeakWorkingSet64 / (1024 * 1024)} MB");
    return;
}

// Usage: Daxon.Eval --mem <modelDir>
// Shows what loading and unloading one model does to this process's memory.
if (args.Length >= 2 && args[0] == "--mem")
{
    var memProc = Process.GetCurrentProcess();
    long Ws() { memProc.Refresh(); return memProc.WorkingSet64 / (1024 * 1024); }
    long Priv() { memProc.Refresh(); return memProc.PrivateMemorySize64 / (1024 * 1024); }
    Console.WriteLine($"before load      working set {Ws()} MB, private {Priv()} MB");
    var memSw = Stopwatch.StartNew();
    var memRec = MakeRecognizer(args[1]);
    Console.WriteLine($"loaded ({memSw.ElapsedMilliseconds} ms)  working set {Ws()} MB, private {Priv()} MB");
    foreach (var seconds in new[] { 2, 8, 15 })
    {
        memSw.Restart();
        using (var st = memRec.CreateStream()) { st.AcceptWaveform(16000, new float[16000 * seconds]); memRec.Decode(st); }
        Console.WriteLine($"decoded {seconds,2} s ({memSw.ElapsedMilliseconds} ms)  working set {Ws()} MB, private {Priv()} MB");
    }
    // Trim: hand every page back to Windows (it keeps them cached while memory is free), then see what the next decodes cost.
    for (int round = 0; round < 2; round++)
    {
        Native.EmptyWorkingSet(memProc.Handle);
        Console.WriteLine($"trimmed          working set {Ws()} MB, private {Priv()} MB");
        foreach (var n in new[] { 1, 2 })
        {
            memSw.Restart();
            using (var st = memRec.CreateStream()) { st.AcceptWaveform(16000, new float[16000 * 2]); memRec.Decode(st); }
            Console.WriteLine($"decode {n} after trim, 2 s ({memSw.ElapsedMilliseconds} ms)  working set {Ws()} MB, private {Priv()} MB");
        }
    }
    memRec.Dispose(); GC.Collect();
    Console.WriteLine($"unloaded         working set {Ws()} MB, private {Priv()} MB");
    return;
}

// Usage: Daxon.Eval --bench <wav> <modelDir> [hotwordsFile]
// Splits a recording at pauses into command-sized clips and decodes each one several ways with ONE model, reporting load time,
// decode time and memory. Run once per model so the memory numbers are not mixed.
if (args.Length >= 3 && args[0] == "--bench")
{
    var whole = ReadWav(args[1]);
    var dir = args[2];
    var proc = Process.GetCurrentProcess();
    long Mb(long b) => b / (1024 * 1024);
    proc.Refresh(); long baseWs = proc.WorkingSet64, basePriv = proc.PrivateMemorySize64;
    var loadSw = Stopwatch.StartNew();
    var greedy = MakeRecognizer(dir);
    using (var warm = greedy.CreateStream()) { warm.AcceptWaveform(16000, new float[16000]); greedy.Decode(warm); }
    proc.Refresh();
    Console.WriteLine($"## {Path.GetFileName(dir)}: load+warm {loadSw.ElapsedMilliseconds} ms, working set +{Mb(proc.WorkingSet64 - baseWs)} MB, private +{Mb(proc.PrivateMemorySize64 - basePriv)} MB");
    OfflineRecognizer? beam = args.Length > 3 && args[3] != "-" ? MakeRecognizer(dir, args[3]) : null;

    // Optional 5th argument: a speech-denoiser model (gtcrn*.onnx or dpdfnet*.onnx). The whole recording is cleaned first.
    float[]? cleaned = null;
    if (args.Length > 4)
    {
        var dc = new OfflineSpeechDenoiserConfig();
        if (Path.GetFileName(args[4]).StartsWith("gtcrn", StringComparison.OrdinalIgnoreCase)) dc.Model.Gtcrn.Model = args[4];
        else dc.Model.Dpdfnet.Model = args[4];
        dc.Model.NumThreads = 1;
        using var denoiser = new OfflineSpeechDenoiser(dc);
        var dsw = Stopwatch.StartNew();
        var outAudio = denoiser.Run(whole, 16000);
        cleaned = outAudio.Samples;
        Console.WriteLine($"## denoiser {Path.GetFileName(args[4])}: {dsw.ElapsedMilliseconds} ms for {whole.Length / 16000.0:F0} s, output {outAudio.SampleRate} Hz, {cleaned.Length} samples (in {whole.Length})");
    }

    var clips = SplitAtPauses(whole);
    var times = new List<double>();
    string Run(OfflineRecognizer r, float[] x, bool time = false)
    {
        var sw = Stopwatch.StartNew();
        using var st = r.CreateStream(); st.AcceptWaveform(16000, x); r.Decode(st);
        if (time) times.Add(sw.Elapsed.TotalMilliseconds);
        return st.Result.Text.Trim();
    }
    float[] Norm(float[] x) { var y = (float[])x.Clone(); Daxon.Core.Audio.AudioGain.Normalize(y); return y; }
    foreach (var (from, seg) in clips)
    {
        Console.WriteLine($"[{from / 16000.0,5:F1}s {seg.Length / 16000.0:F1}s]");
        Console.WriteLine($"   raw       {Run(greedy, seg)}");
        Console.WriteLine($"   pad       {Run(greedy, Pad(seg), time: true)}");
        Console.WriteLine($"   pad+norm  {Run(greedy, Pad(Norm(seg)))}");
        if (beam is not null)
        {
            Console.WriteLine($"   hot       {Run(beam, seg)}");
            Console.WriteLine($"   hot+pad+n {Run(beam, Pad(Norm(seg)))}");
        }
        if (cleaned is not null)
        {
            var den = cleaned[from..Math.Min(cleaned.Length, from + seg.Length)];
            Console.WriteLine($"   den+pad   {Run(greedy, Pad(den))}");
            Console.WriteLine($"   den+pad+n {Run(greedy, Pad(Norm(den)))}");
            if (beam is not null) Console.WriteLine($"   den+hot+n {Run(beam, Pad(Norm(den)))}");
        }
    }
    times.Sort();
    proc.Refresh();
    Console.WriteLine($"## {clips.Count} clips, decode median {times[times.Count / 2]:F0} ms, max {times[^1]:F0} ms, peak working set {Mb(proc.PeakWorkingSet64)} MB");
    return;
}

// Speech runs separated by at least 0.45 s of quiet, each kept with 0.15 s of margin (like a held hotkey).
static List<(int From, float[] Clip)> SplitAtPauses(float[] x)
{
    const int frame = 320;
    int n = x.Length / frame;
    var rms = new float[n];
    for (int f = 0; f < n; f++) { double s = 0; for (int i = f * frame; i < (f + 1) * frame; i++) s += x[i] * x[i]; rms[f] = (float)Math.Sqrt(s / frame); }
    var sorted = (float[])rms.Clone(); Array.Sort(sorted);
    float threshold = Math.Max(0.003f, sorted[n / 10] * 4f);
    var result = new List<(int, float[])>();
    int start = -1, lastLoud = -1;
    for (int f = 0; f <= n; f++)
    {
        bool loud = f < n && rms[f] > threshold;
        if (loud) { if (start < 0) start = f; lastLoud = f; }
        else if (start >= 0 && (f == n || f - lastLoud > 22))
        {
            if (lastLoud - start >= 12)
            {
                int a = Math.Max(0, (start - 8) * frame), b = Math.Min(x.Length, (lastLoud + 9) * frame);
                result.Add((a, x[a..b]));
            }
            start = -1;
        }
    }
    return result;
}

static float[] Pad(float[] x) { var y = new float[4000 + x.Length + 6400]; x.CopyTo(y, 4000); return y; }
static float[] Gain(float[] x, float g) => x.Select(v => Math.Clamp(v * g, -1f, 1f)).ToArray();
static OfflineRecognizer MakeRecognizer(string modelDir, string? hotwordsFile = null)
{
    if (hotwordsFile is not null)
    {
        var h = new OfflineRecognizerConfig();
        h.FeatConfig.SampleRate = 16000; h.FeatConfig.FeatureDim = 80;
        h.ModelConfig.Transducer.Encoder = Path.Combine(modelDir, "encoder.int8.onnx");
        h.ModelConfig.Transducer.Decoder = Path.Combine(modelDir, "decoder.int8.onnx");
        h.ModelConfig.Transducer.Joiner = Path.Combine(modelDir, "joiner.int8.onnx");
        h.ModelConfig.Tokens = Path.Combine(modelDir, "tokens.txt");
        h.ModelConfig.ModelType = "nemo_transducer";
        h.ModelConfig.NumThreads = 4;
        var vocab = Path.Combine(Path.GetTempPath(), $"daxon-bench-{Path.GetFileName(modelDir)}.vocab");
        HotwordBuilder.WriteBpeVocab(h.ModelConfig.Tokens, vocab);
        h.ModelConfig.ModelingUnit = "bpe"; h.ModelConfig.BpeVocab = vocab;
        h.DecodingMethod = "modified_beam_search"; h.MaxActivePaths = 4; h.HotwordsFile = hotwordsFile;
        return new OfflineRecognizer(h);
    }
    var c = new OfflineRecognizerConfig();
    c.FeatConfig.SampleRate = 16000; c.FeatConfig.FeatureDim = 80;
    c.ModelConfig.Transducer.Encoder = Path.Combine(modelDir, "encoder.int8.onnx");
    c.ModelConfig.Transducer.Decoder = Path.Combine(modelDir, "decoder.int8.onnx");
    c.ModelConfig.Transducer.Joiner = Path.Combine(modelDir, "joiner.int8.onnx");
    c.ModelConfig.Tokens = Path.Combine(modelDir, "tokens.txt");
    c.ModelConfig.ModelType = "nemo_transducer";
    c.ModelConfig.NumThreads = 4;
    return new OfflineRecognizer(c);
}

var wav = args[0];
double start = double.Parse(args[1]), end = double.Parse(args[2]);
var modelDir = args[3];
var hotwords = args.Length > 4 ? args[4] : null;   // a hotwords file, or "apps" to build one from the app cache
var score = args.Length > 5 ? float.Parse(args[5]) : 2.0f;

var all = ReadWav(wav);
var clip = all.Skip((int)(start * 16000)).Take((int)((end - start) * 16000)).ToArray();

var cfg = new OfflineRecognizerConfig();
cfg.FeatConfig.SampleRate = 16000; cfg.FeatConfig.FeatureDim = 80;
cfg.ModelConfig.Transducer.Encoder = Path.Combine(modelDir, "encoder.int8.onnx");
cfg.ModelConfig.Transducer.Decoder = Path.Combine(modelDir, "decoder.int8.onnx");
cfg.ModelConfig.Transducer.Joiner = Path.Combine(modelDir, "joiner.int8.onnx");
cfg.ModelConfig.Tokens = Path.Combine(modelDir, "tokens.txt");
cfg.ModelConfig.ModelType = "nemo_transducer";
cfg.ModelConfig.NumThreads = 4;
if (hotwords == "apps")
{
    var cache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Daxon", "apps-cache.json");
    using var doc = JsonDocument.Parse(File.ReadAllText(cache));
    var phrases = doc.RootElement.GetProperty("apps").EnumerateArray().Select(a => a.GetProperty("name").GetString()!).ToList();
    hotwords = Path.Combine(Path.GetTempPath(), "daxon-eval-hotwords.txt");
    var bpeVocab = Path.Combine(Path.GetTempPath(), "daxon-eval-bpe.vocab");
    HotwordBuilder.WritePlainHotwords(phrases, hotwords, score);
    HotwordBuilder.WriteBpeVocab(cfg.ModelConfig.Tokens, bpeVocab);
    cfg.ModelConfig.ModelingUnit = "bpe";
    cfg.ModelConfig.BpeVocab = bpeVocab;
    Console.WriteLine($"  {File.ReadAllLines(hotwords).Length} hotword lines");
}
if (hotwords is not null && hotwords != "apps" && File.Exists(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "artifacts", "bpe.vocab")) && cfg.ModelConfig.BpeVocab is null)
{
    cfg.ModelConfig.ModelingUnit = "bpe";
    cfg.ModelConfig.BpeVocab = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "artifacts", "bpe.vocab"));
}
if (hotwords is not null)
{
    cfg.DecodingMethod = "modified_beam_search";
    cfg.MaxActivePaths = 4;
    cfg.HotwordsFile = hotwords;
}

var load = Stopwatch.StartNew();
using var recognizer = new OfflineRecognizer(cfg);
Console.WriteLine($"[{Path.GetFileName(modelDir)}{(hotwords is null ? "" : " +hotwords")}] loaded in {load.ElapsedMilliseconds} ms");
var sw = Stopwatch.StartNew();
using var s = recognizer.CreateStream();
s.AcceptWaveform(16000, clip);
recognizer.Decode(s);
Console.WriteLine($"  {s.Result.Text}  ({sw.ElapsedMilliseconds} ms)");

static float[] ReadWav(string path)
{
    var b = File.ReadAllBytes(path);
    var f = new float[(b.Length - 44) / 2];
    for (int i = 0; i < f.Length; i++) f[i] = BitConverter.ToInt16(b, 44 + i * 2) / 32768f;
    return f;
}

static class Native
{
    [System.Runtime.InteropServices.DllImport("psapi.dll")] public static extern bool EmptyWorkingSet(IntPtr process);
}
