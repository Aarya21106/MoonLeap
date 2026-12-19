using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using MoonLeap.Core.Models;
using MoonLeap.Core.Nlu;
using MoonLeap.Core.Speech;
using MoonLeap.Speech;

/// <summary>
/// Usage: MoonLeap.Eval --stt-eval &lt;folder&gt; [--model &lt;dir or id&gt;]... [--lang en|auto] [--noise &lt;snr dB&gt;] [--tail &lt;frames&gt;] [--repair] [--out &lt;file.tsv&gt;]
/// Transcribes every WAV in the folder (16 kHz mono 16-bit) that has a .txt reference next to it, with each model in turn, and
/// prints word error rate, how often the transcript means the same command as the reference (same intent and slots from the
/// parser), and latency. --noise mixes in pink noise at that signal-to-noise ratio (fixed seed, so runs compare). --repair also
/// scores the transcripts after TranscriptRepair, with the command words and the app names in the references as vocabulary.
/// </summary>
internal static class SttEval
{
    public static async Task<int> RunAsync(string[] args)
    {
        var folder = args[1];
        var models = Values(args, "--model").ToList();
        if (models.Count == 0) models.Add("parakeet-unified");
        var language = Value(args, "--lang") ?? WhisperRecognizer.English;
        double? snr = Value(args, "--noise") is { } n ? double.Parse(n, CultureInfo.InvariantCulture) : null;
        int tail = int.TryParse(Value(args, "--tail"), out var t) ? t : 1000;
        bool repair = args.Contains("--repair");
        var outFile = Value(args, "--out");

        var items = Directory.EnumerateFiles(folder, "*.wav").Order(StringComparer.OrdinalIgnoreCase)
            .Select(w => (Wav: w, Txt: Path.ChangeExtension(w, ".txt"))).Where(x => File.Exists(x.Txt))
            .Select(x => (Name: Path.GetFileNameWithoutExtension(x.Wav), Audio: AddNoise(ReadWav(x.Wav), snr, x.Wav), Reference: File.ReadAllText(x.Txt).Trim()))
            .ToList();
        if (items.Count == 0) { Console.WriteLine($"No .wav files with a .txt reference in {folder}."); return 1; }

        var vocabulary = repair ? TestVocabulary(items.Select(i => i.Reference)) : null;
        var rows = new List<string> { "model\tlang\tsnr\tfile\tms\treference\theard\twer\tsame_command" + (repair ? "\trepaired\trepaired_wer\trepaired_same" : "") };
        Console.WriteLine($"{items.Count} recordings, {items.Average(i => i.Audio.Length) / 16000.0:F1} s on average{(snr is null ? "" : $", pink noise at {snr} dB SNR")}");

        foreach (var model in models)
        {
            var dir = Directory.Exists(model) ? model : ModelLocations.Find(model, AppContext.BaseDirectory) ?? throw new DirectoryNotFoundException(model);
            var kind = ModelLocations.KindOf(dir) ?? throw new InvalidOperationException($"{dir} holds no complete speech model.");
            var name = Path.GetFileName(dir.TrimEnd('\\', '/'));
            var label = kind == SpeechModelKind.Whisper ? $"{name} [{language}, tail {tail}]" : name;

            using var process = Process.GetCurrentProcess();
            process.Refresh();
            long before = process.PrivateMemorySize64;
            var sw = Stopwatch.StartNew();
            ISpeechRecognizer recognizer = kind == SpeechModelKind.Whisper
                ? new WhisperRecognizer(dir, language, TimeSpan.FromHours(1), tail)
                : new ParakeetRecognizer(dir, TimeSpan.FromHours(1));
            await recognizer.Prepare();
            var loadMs = sw.ElapsedMilliseconds;
            sw.Restart();
            await recognizer.TranscribeAsync(items[0].Audio); // first decode allocates the arena; not counted
            var firstMs = sw.ElapsedMilliseconds;
            process.Refresh();
            long loaded = process.PrivateMemorySize64;

            int errors = 0, words = 0, same = 0, rErrors = 0, rSame = 0;
            var latencies = new List<double>();
            var latencyPer3s = new List<double>();
            foreach (var item in items)
            {
                sw.Restart();
                var heard = await recognizer.TranscribeAsync(item.Audio);
                var ms = sw.Elapsed.TotalMilliseconds;
                latencies.Add(ms);
                latencyPer3s.Add(ms / Math.Max(1, item.Audio.Length / 16000.0) * 3);
                var (e, w) = WordErrorRate.Score(item.Reference, heard);
                errors += e; words += w;
                bool sameCommand = SameCommand(item.Reference, heard);
                if (sameCommand) same++;
                var row = $"{name}\t{language}\t{snr?.ToString(CultureInfo.InvariantCulture) ?? "clean"}\t{item.Name}\t{ms:F0}\t{item.Reference}\t{heard}\t{(w == 0 ? 0 : (double)e / w):F2}\t{sameCommand}";
                if (vocabulary is not null)
                {
                    var fixedText = TranscriptRepair.Repair(heard, vocabulary).Text;
                    var (re, _) = WordErrorRate.Score(item.Reference, fixedText);
                    rErrors += re;
                    bool rs = SameCommand(item.Reference, fixedText);
                    if (rs) rSame++;
                    row += $"\t{fixedText}\t{(w == 0 ? 0 : (double)re / w):F2}\t{rs}";
                }
                rows.Add(row);
            }
            process.Refresh();
            latencies.Sort();
            Console.WriteLine();
            Console.WriteLine($"{label}: load {loadMs} ms, first decode {firstMs} ms, memory +{(Math.Max(loaded, process.PrivateMemorySize64) - before) >> 20} MB");
            Console.WriteLine($"  WER {100.0 * errors / words:F1}%   same command {same}/{items.Count}   latency median {latencies[latencies.Count / 2]:F0} ms, p90 {latencies[(int)(latencies.Count * 0.9)]:F0} ms, max {latencies[^1]:F0} ms, per 3 s of audio {latencyPer3s.Average():F0} ms");
            if (vocabulary is not null) Console.WriteLine($"  after repair: WER {100.0 * rErrors / words:F1}%   same command {rSame}/{items.Count}");
            (recognizer as IDisposable)?.Dispose();
            GC.Collect();
        }
        if (outFile is not null) { File.WriteAllLines(outFile, rows, new UTF8Encoding(false)); Console.WriteLine($"\nPer-file results: {outFile}"); }
        return 0;
    }

    /// <summary>Same intent and slots from the parser, case-insensitively; "none" never counts, so a transcript that is no command is not a match.</summary>
    private static bool SameCommand(string reference, string heard)
    {
        var a = ParseLabel.Of(reference);
        var b = ParseLabel.Of(heard);
        if (a.Intent == "none" || a.Intent != b.Intent) return false;
        return string.Equals(JsonSerializer.Serialize(a.Slots), JsonSerializer.Serialize(b.Slots), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>For --repair: the names a user's PC would supply (apps, contacts) as they appear in the references.</summary>
    private static TranscriptVocabulary TestVocabulary(IEnumerable<string> references)
    {
        string[] apps = ["Notepad", "Spotify", "Chrome", "WhatsApp", "File Explorer", "YouTube", "Settings", "Calculator", "Visual Studio Code", "Downloads", "Documents"];
        string[] contacts = ["Amma", "Karthik"];
        _ = references;
        return new TranscriptVocabulary(apps, contacts);
    }

    private static string? Value(string[] args, string name) { var i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }

    private static IEnumerable<string> Values(string[] args, string name)
    {
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == name) yield return args[i + 1];
    }

    /// <summary>Reads a 16 kHz mono 16-bit PCM WAV, walking the chunks (SAPI and other writers add chunks before "data").</summary>
    private static float[] ReadWav(string path)
    {
        using var r = new BinaryReader(File.OpenRead(path));
        if (Encoding.ASCII.GetString(r.ReadBytes(4)) != "RIFF") throw new InvalidDataException(path + " is not a WAV file.");
        r.ReadInt32();
        r.ReadBytes(4); // WAVE
        int channels = 1, rate = 16000, bits = 16;
        while (r.BaseStream.Position + 8 <= r.BaseStream.Length)
        {
            var id = Encoding.ASCII.GetString(r.ReadBytes(4));
            int size = r.ReadInt32();
            if (id == "fmt ")
            {
                var fmt = r.ReadBytes(size);
                channels = BitConverter.ToInt16(fmt, 2); rate = BitConverter.ToInt32(fmt, 4); bits = BitConverter.ToInt16(fmt, 14);
            }
            else if (id == "data")
            {
                if (channels != 1 || rate != 16000 || bits != 16) throw new InvalidDataException($"{path}: need 16 kHz mono 16-bit, got {rate} Hz, {channels} ch, {bits} bit.");
                var bytes = r.ReadBytes(size);
                var samples = new float[bytes.Length / 2];
                for (int i = 0; i < samples.Length; i++) samples[i] = BitConverter.ToInt16(bytes, i * 2) / 32768f;
                return samples;
            }
            else r.BaseStream.Seek(size + (size & 1), SeekOrigin.Current);
        }
        throw new InvalidDataException(path + " has no audio.");
    }

    /// <summary>Pink noise (Paul Kellet's filter over white noise) scaled to the given SNR against the speech's loud part. Seeded per file.</summary>
    private static float[] AddNoise(float[] speech, double? snrDb, string seedName)
    {
        if (snrDb is null) return speech;
        var rng = new Random(StringComparer.Ordinal.GetHashCode(Path.GetFileName(seedName)) & 0x7fffffff);
        var noise = new double[speech.Length];
        double b0 = 0, b1 = 0, b2 = 0, b3 = 0, b4 = 0, b5 = 0, b6 = 0;
        for (int i = 0; i < noise.Length; i++)
        {
            double white = rng.NextDouble() * 2 - 1;
            b0 = 0.99886 * b0 + white * 0.0555179; b1 = 0.99332 * b1 + white * 0.0750759; b2 = 0.96900 * b2 + white * 0.1538520;
            b3 = 0.86650 * b3 + white * 0.3104856; b4 = 0.55000 * b4 + white * 0.5329522; b5 = -0.7616 * b5 - white * 0.0168980;
            noise[i] = b0 + b1 + b2 + b3 + b4 + b5 + b6 + white * 0.5362;
            b6 = white * 0.115926;
        }
        // Speech power over its louder half of 20 ms frames, so leading and trailing silence does not make the noise quieter.
        var frames = Enumerable.Range(0, speech.Length / 320).Select(f => { double s = 0; for (int i = f * 320; i < f * 320 + 320; i++) s += speech[i] * speech[i]; return s / 320; })
            .OrderDescending().ToList();
        double speechPower = frames.Take(Math.Max(1, frames.Count / 2)).Average();
        double noisePower = noise.Average(x => x * x);
        double scale = Math.Sqrt(speechPower / (noisePower * Math.Pow(10, snrDb.Value / 10)));
        var mixed = new float[speech.Length];
        for (int i = 0; i < mixed.Length; i++) mixed[i] = (float)Math.Clamp(speech[i] + noise[i] * scale, -1, 1);
        return mixed;
    }
}
