using System.Diagnostics;
using MoonLeap.Core.Models;
using MoonLeap.Core.Settings;
using MoonLeap.Platform.Windows.Settings;
using MoonLeap.Core.Speech;
using MoonLeap.Platform.Windows.Audio;
using MoonLeap.Speech;

namespace MoonLeap.TrayHost;

/// <summary>
/// --wake-test file.wav [--model dir] [--sensitivity 0.5] [--no-transcribe]: runs the "Hey Moon" spotter and the command recorder over a
/// 16 kHz mono WAV, exactly as the live listener would (30 ms buffers), and prints each detection, the recorded command and, when a speech
/// model is installed, what it says once the wake phrase is cleaned off. Also prints the decoding cost as a share of one CPU core.
/// --wake-test --live 30: listens on the real microphone for that many seconds through the same WakeWordListener the host uses, prints
/// each detection and command, then the CPU the whole process used. Nothing is saved.
/// </summary>
internal static class WakeTest
{
    public static async Task<int> RunAsync(string[] args)
    {
        var at = Array.IndexOf(args, "--wake-test");
        var cfg = SettingsStore.LoadFromDisk().WakeWord;
        var modelDir = Arg(args, "--model") ?? WakeWordModel.Find(AppContext.BaseDirectory);
        if (modelDir is null) { Console.WriteLine("The wake word model is not installed (Settings > Speech > Hey Moon), and no --model folder was given."); return 2; }
        var sensitivity = double.TryParse(Arg(args, "--sensitivity"), System.Globalization.CultureInfo.InvariantCulture, out var s) ? s : cfg.Sensitivity;
        if (int.TryParse(Arg(args, "--live"), out var liveSeconds)) return await LiveAsync(modelDir, cfg.Phrase, sensitivity, cfg.EndSilenceSeconds, liveSeconds);
        if (at + 1 >= args.Length || !File.Exists(args[at + 1])) { Console.WriteLine("Usage: MoonLeap.TrayHost --wake-test <file.wav> [--model <dir>] [--sensitivity 0.5] [--no-transcribe] | --wake-test --live <seconds>"); return 2; }

        float[] audio;
        try { audio = ReadWav16kMono(args[at + 1]); }
        catch (Exception ex) { Console.WriteLine("Cannot read the WAV: " + ex.Message); return 2; }

        var loadTimer = Stopwatch.StartNew();
        using var spotter = new WakeWordSpotter(modelDir, cfg.Phrase, sensitivity);
        Console.WriteLine($"Model: {modelDir} (loaded in {loadTimer.ElapsedMilliseconds} ms)");
        Console.WriteLine($"Phrase \"{cfg.Phrase}\", sensitivity {sensitivity:0.##}; keywords:");
        foreach (var line in spotter.Keywords.Split('\n', StringSplitOptions.RemoveEmptyEntries)) Console.WriteLine("  " + line);
        Console.WriteLine($"Audio: {audio.Length / 16000.0:F2} s");

        var recorder = new WakeCommandRecorder(endSilenceSeconds: cfg.EndSilenceSeconds) { TrustLookback = cfg.StayAwakeSeconds > 0 };
        var quiet = new WakeGate();
        long decoded = 0;
        var commands = new List<(double WokeAt, WakeCommand Command)>();
        double wokeAt = 0;
        var cpu = TimeSpan.Zero;
        const int Buffer = 480; // 30 ms, as WaveInCapture delivers
        for (int i = 0; i < audio.Length; i += Buffer)
        {
            var chunk = audio[i..Math.Min(audio.Length, i + Buffer)];
            var t0 = Stopwatch.GetTimestamp();
            if (recorder.Push(chunk) is { } done) { commands.Add((wokeAt, done)); spotter.Reset(); quiet.Reset(); }
            else if (!recorder.Recording)
                foreach (var part in quiet.Admit(chunk, recorder.NoiseFloor))
                {
                    decoded += part.Length;
                    if (spotter.Feed(part) is not { Count: > 0 } found) continue;
                    foreach (var d in found.Where(d => WakeKeywords.IsDecoy(d.Keyword))) Console.WriteLine($"  (decoy \"{d.Keyword}\" at {(i + chunk.Length) / 16000.0:F2} s, ignored)");
                    found.RemoveAll(d => WakeKeywords.IsDecoy(d.Keyword));
                    if (found.Count == 0) continue;
                    foreach (var d in found) Console.WriteLine($"DETECTED \"{d.Keyword}\" at {(i + chunk.Length) / 16000.0:F2} s");
                    wokeAt = (i + chunk.Length) / 16000.0;
                    recorder.Wake();
                    quiet.Reset();
                    break;
                }
            cpu += Stopwatch.GetElapsedTime(t0);
        }
        // The file ended: let the recorder hear the silence that would follow.
        while (recorder.Recording) if (recorder.Push(new float[Buffer]) is { } done) commands.Add((wokeAt, done));
        Console.WriteLine($"Decoding took {cpu.TotalMilliseconds:F0} ms for {audio.Length / 16000.0:F1} s of audio: {100 * cpu.TotalSeconds / (audio.Length / 16000.0):F2}% of one core ({100.0 * decoded / audio.Length:F0}% of the audio passed the quiet gate).");
        if (commands.Count == 0) { Console.WriteLine("No wake phrase detected."); return 1; }

        ParakeetRecognizer? asr = null;
        if (!args.Contains("--no-transcribe") && (ModelLocations.Find("parakeet-unified", AppContext.BaseDirectory) ?? ModelLocations.Installed(AppContext.BaseDirectory).Select(m => m.Path).FirstOrDefault()) is { } asrDir)
            asr = new ParakeetRecognizer(asrDir, TimeSpan.FromMinutes(1));
        try
        {
            foreach (var (woke, cmd) in commands)
            {
                Console.WriteLine($"COMMAND after {woke:F2} s: {cmd.Samples.Length / 16000.0:F2} s recorded, ended by {cmd.End}, speech {(cmd.HeardSpeech ? "heard" : "not heard")}");
                if (asr is null || !cmd.HeardSpeech) continue;
                var raw = await asr.TranscribeAsync(cmd.Samples);
                Console.WriteLine($"  transcript \"{raw}\" -> command \"{WakeKeywords.StripWakePhrase(raw, cfg.Phrase)}\"");
            }
        }
        finally { asr?.Dispose(); }
        return 0;
    }

    private static async Task<int> LiveAsync(string modelDir, string phrase, double sensitivity, double endSilence, int seconds)
    {
        using var mic = new WaveInCapture();
        using var listener = new WakeWordListener(mic, () => false);
        var started = Stopwatch.StartNew();
        listener.Woke += d => Console.WriteLine($"{started.Elapsed.TotalSeconds,6:F1} s  DETECTED \"{d.Keyword}\"");
        listener.Failed += m => Console.WriteLine("FAILED: " + m);
        listener.Start(modelDir, phrase, sensitivity, endSilence);
        Console.WriteLine($"Listening for \"{phrase}\" for {seconds} s (sensitivity {sensitivity:0.##})…");
        await Task.Delay(3000); // the model loads with the first audio; the cost of listening is measured after that
        var cpuBefore = Process.GetCurrentProcess().TotalProcessorTime;
        var busyBefore = listener.ProcessingTime;
        var measured = Stopwatch.StartNew();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
        try
        {
            await foreach (var c in listener.Commands.ReadAllAsync(stop.Token))
                Console.WriteLine($"{started.Elapsed.TotalSeconds,6:F1} s  COMMAND {c.Samples.Length / 16000.0:F2} s, ended by {c.End}, speech {(c.HeardSpeech ? "heard" : "not heard")}");
        }
        catch (OperationCanceledException) { }
        listener.Stop();
        var cpu = Process.GetCurrentProcess().TotalProcessorTime - cpuBefore;
        var wall = measured.Elapsed.TotalSeconds;
        Console.WriteLine($"After the model loaded: process CPU {cpu.TotalSeconds:F2} s over {wall:F1} s = {100 * cpu.TotalSeconds / wall:F2}% of one core ({100 * cpu.TotalSeconds / wall / Environment.ProcessorCount:F2}% of all {Environment.ProcessorCount}); decoding thread busy {100 * (listener.ProcessingTime - busyBefore).TotalSeconds / wall:F2}%; {100 * listener.DecodedShare:F0}% of the audio was loud enough to decode, noise floor {20 * Math.Log10(Math.Max(1e-6, listener.NoiseFloor)):F0} dBFS.");
        return 0;
    }

    private static string? Arg(string[] args, string name)
    {
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    /// <summary>A plain 16-bit PCM WAV at 16 kHz, mono.</summary>
    private static float[] ReadWav16kMono(string path)
    {
        using var r = new BinaryReader(File.OpenRead(path));
        if (new string(r.ReadChars(4)) != "RIFF") throw new InvalidDataException("not a RIFF file");
        r.ReadInt32();
        if (new string(r.ReadChars(4)) != "WAVE") throw new InvalidDataException("not a WAVE file");
        short channels = 0, bits = 0; int rate = 0;
        while (r.BaseStream.Position + 8 <= r.BaseStream.Length)
        {
            var id = new string(r.ReadChars(4));
            int size = r.ReadInt32();
            if (id == "fmt ")
            {
                var format = r.ReadInt16(); channels = r.ReadInt16(); rate = r.ReadInt32(); r.ReadInt32(); r.ReadInt16(); bits = r.ReadInt16();
                if (format != 1) throw new InvalidDataException("only PCM is supported");
                r.BaseStream.Position += size - 16;
            }
            else if (id == "data")
            {
                if (rate != 16000 || channels != 1 || bits != 16) throw new InvalidDataException($"need 16 kHz mono 16-bit, got {rate} Hz, {channels} ch, {bits}-bit");
                var count = Math.Min(size, (int)(r.BaseStream.Length - r.BaseStream.Position)) / 2;
                var samples = new float[count];
                for (int i = 0; i < count; i++) samples[i] = r.ReadInt16() / 32768f;
                return samples;
            }
            else r.BaseStream.Position += size + (size & 1);
        }
        throw new InvalidDataException("no audio data");
    }
}
