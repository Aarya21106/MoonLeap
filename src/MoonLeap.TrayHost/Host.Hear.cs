using System.Diagnostics;
using System.Threading.Channels;
using MoonLeap.Core.Apps;
using MoonLeap.Core.Audio;
using MoonLeap.Core.Input;
using MoonLeap.Core.Models;
using MoonLeap.Core.Nlu;
using MoonLeap.Core.Settings;
using MoonLeap.Core.Speech;
using MoonLeap.Core.Ui;
using MoonLeap.Platform.Windows.Apps;
using MoonLeap.Platform.Windows.Audio;
using MoonLeap.Platform.Windows.Desktops;
using MoonLeap.Platform.Windows.Files;
using MoonLeap.Platform.Windows.Input;
using MoonLeap.Platform.Windows.Settings;
using MoonLeap.Platform.Windows.Ui;
using MoonLeap.Speech;

namespace MoonLeap.TrayHost;

// Hearing: speech model choice, live preview, and turning each recording into text that is routed onward.
internal sealed partial class MoonLeapHost
{
    // Models installed from Settings live under %LOCALAPPDATA%\MoonLeap\models; a models folder next to MoonLeap or above it works too.
    static string? TryFindModelDir(string name) => ModelLocations.Find(name, AppContext.BaseDirectory);

    static string FindModelDir(string name) =>
        TryFindModelDir(name) ?? throw new DirectoryNotFoundException($"Speech model \"{name}\" is not installed. Install one in Settings > Speech.");

    static double Db(double linear) => linear <= 1e-9 ? -99 : 20 * Math.Log10(linear);

    static void WriteWav(string path, List<float> samples)
    {
        using var w = new BinaryWriter(File.Create(path));
        int bytes = samples.Count * 2;
        w.Write("RIFF"u8); w.Write(36 + bytes); w.Write("WAVEfmt "u8);
        w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(16000); w.Write(32000); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(bytes);
        foreach (var f in samples) w.Write((short)Math.Clamp(f * 32767f, -32768f, 32767f));
    }

    // Automatic prefers the most accurate English model that is installed. On our recordings (quiet, far-from-mic speech) the
    // unified English model beat v2, and v2 beat the multilingual v3; see docs/FINDINGS.md section 10.
    // Chosen again each time the model loads, so installing or choosing a model in Settings needs no restart. Null: none installed.
    string? ResolveModelName()
    {
        var wanted = Cfg().Speech.Model;
        if (wanted != "auto" && TryFindModelDir(wanted) is not null) return wanted;
        return AutoModelOrder().FirstOrDefault(m => TryFindModelDir(m) is not null)
            ?? ModelLocations.Installed(AppContext.BaseDirectory).Select(m => m.Id).FirstOrDefault();
    }

    // A PC with little memory gets the 190 MB model first: the 0.6B ones need about 700 MB while you speak, and on a
    // machine that small Windows would be swapping other apps out to make room for them.
    static string[] AutoModelOrder()
    {
        bool lowMemory = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes < 6L * 1024 * 1024 * 1024;
        return lowMemory
            ? ["parakeet-110m", "parakeet-unified", "parakeet-v2", "parakeet-v3"]
            : ["parakeet-unified", "parakeet-v2", "parakeet-v3", "parakeet-110m"];
    }

    // Opt-in (MOONLEAP_HOTWORDS=1; beam search in sherpa-onnx 2.0.1 reportedly drops short NeMo clips): bias recognition towards names you use. Beam search costs some punctuation
    // quality and a long list changed ordinary words in testing, so it stays small: your most-used apps, apps MoonLeap learned or
    // launched. Contacts are deliberately left out: a few hundred phone-book names would bias every command, and they are only
    // looked up after "message / text / chat with ... on WhatsApp".
    IReadOnlyList<string> HotwordPhrases() =>
        usage.Top(12)
            .Concat(processMap.Entries().Select(e => e.App))
            .Concat(LearnedAliases.Load().Targets())
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    // MOONLEAP_DEBUG_WAV=1 keeps the last utterance in %TEMP%\moonleap-last.wav; =corpus keeps every one (raw audio plus what MoonLeap heard)
    // in %LOCALAPPDATA%\MoonLeap\corpus, for comparing recognition settings offline with tools/MoonLeap.Eval --variants.
    // The same modes are in Settings → Privacy & data; they are read for every utterance so turning them off applies at once.
    string? DebugAudioChoice() => Environment.GetEnvironmentVariable("MOONLEAP_DEBUG_WAV")
        ?? Cfg().Privacy.DebugAudio switch { DebugAudioMode.Last => "1", DebugAudioMode.All => "corpus", _ => null };
    // Software gain did not help in testing (the model normalises features itself and gain also lifts noise), so it is opt-in.
    bool Boost() => Environment.GetEnvironmentVariable("MOONLEAP_BOOST") == "1" || Cfg().Speech.BoostQuietAudio;

    void EndPreviewLine() { if (Interlocked.Exchange(ref previewLineOpen, 0) == 1) Console.WriteLine(); }

    async Task PreviewLoopAsync(CancellationToken ct)
    {
        string last = "";
        try
        {
            while (!ct.IsCancellationRequested)
            {
                await Task.Delay(700, ct);
                var audio = talk.Snapshot(16000 * 8); // latest 8 s keeps each preview fast
                if (audio is null || audio.Length < 9600) continue; // under 0.6 s: nothing worth showing
                if (Boost()) AudioGain.Normalize(audio);
                var text = await Task.Run(() => recognizer.TryPreview(audio), ct);
                if (string.IsNullOrEmpty(text) || text == last || ct.IsCancellationRequested) continue;
                last = text;
                notch.Show(NotchKind.Listening, "Listening", text);
                int width = 79;
                try { width = Console.WindowWidth - 1; } catch { }
                var tail = text.Length > width - 6 ? "…" + text[^(width - 7)..] : text;
                Console.Write("\r  … " + tail.PadRight(width - 6));
                Volatile.Write(ref previewLineOpen, 1);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Console.WriteLine($"  (live preview stopped: {ex.Message})"); }
    }

    // Never waited for: a preview that is mid-decode when the keys come up must not hold up the next press.
    void StopPreview()
    {
        previewCts?.Cancel();
        previewCts = null;
        EndPreviewLine();
    }

    /// <summary>Nothing usable was said and nobody was waiting for a reply: say so, instead of leaving the notch spinning.</summary>
    void NothingHeard(Utterance heard)
    {
        bool micSilent = heard.Peak < 0.001f; // under -60 dBFS: muted, unplugged or the wrong input
        Console.WriteLine(micSilent ? "  (no sound from the microphone)" : "  (nothing heard)");
        notch.Show(NotchKind.Warning, "Didn't catch that", micSilent ? "No sound from the microphone" : heard.Tag is DictationTarget ? "Hold Right Alt and speak" : "Hold Ctrl+Win and speak");
    }

    /// <summary>One finished recording: turn it into text, then give it to whoever is waiting for it (dictation, a question) or queue it as a command.</summary>
    async Task HearAsync(Utterance heard)
    {
        if (heard.Spoken < 4000 && heard.Tag is not WakeTag)
        {
            Console.WriteLine("  (too short, ignored)");
            var key = heard.Tag is DictationTarget ? "Right Alt" : "Ctrl+Win";
            if (!notch.Remind($"Too short · hold {key} while you speak")) notch.Show(NotchKind.Idle);
            return;
        }

        var audio = heard.Samples;
        var debugMode = DebugAudioChoice();
        var corpusDir = debugMode == "corpus" ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MoonLeap", "corpus") : null;
        if (corpusDir is not null) Directory.CreateDirectory(corpusDir);
        var wavPath = debugMode == "1" ? Path.Combine(Path.GetTempPath(), "moonleap-last.wav") : null;
        var raw = corpusDir is null ? null : (float[])audio.Clone();

        // Steady room noise with nothing standing out is not sent to the model: it has nothing to find there, and on pure
        // noise it sometimes invents a word.
        bool anySpeech = SpeechEndpoint.HasSpeech(audio);
        var gain = anySpeech && Boost() ? AudioGain.Normalize(audio) : 1f;
        string text;
        try { text = anySpeech ? await Task.Run(() => recognizer.TranscribeAsync(audio)) : ""; }
        catch (CloudSpeechException ex)
        {
            EndPreviewLine();
            Console.WriteLine($"  cloud speech failed: {ex.Message}");
            notch.Show(NotchKind.Error, "Cloud speech failed", ex.Message);
            return;
        }
        text = CleanWakeTranscript(heard, text); // "moon, open notepad" after Hey Moon is "Open notepad" (Host.Wake.cs)
        if (raw is not null)
        {
            var stem = Path.Combine(corpusDir!, DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
            WriteWav(stem + ".wav", new List<float>(raw));
            File.WriteAllText(stem + ".txt", text);
        }
        EndPreviewLine();
        Console.WriteLine($"> \"{text}\"");
        Console.WriteLine($"  {audio.Length / 16000.0:F1} s of audio, {(anySpeech ? "transcribed" : "no speech found")} {Stopwatch.GetElapsedTime(heard.ReleasedAt).TotalMilliseconds:F0} ms after release; mic peak {Db(heard.Peak):F0} dBFS{(gain > 1 ? $", boosted {Db(gain):F0} dB" : "")}");
        if (wavPath is not null) WriteWav(wavPath, new List<float>(audio));

        bool blank = string.IsNullOrWhiteSpace(text);
        if (heard.Tag is DictationTarget target)
        {
            // Dictation never becomes a command or an answer: what was said is what gets typed.
            if (blank) { NothingHeard(heard); return; }
            await DictateAsync(text, target.Window, target.App);
            return;
        }
        if (!blank) notch.Show(NotchKind.Thinking, "Understanding", NotchPolicy.TailForDisplay(text, 40));
        if (HandledAsDictation(text) || HandledAsAnswer(text)) return;
        // Inside a "Hey Moon" conversation: goodbyes, small talk and questions are answered here by voice (Host.Converse.cs).
        if (heard.Tag is ConverseTag && await ConverseTurnAsync(text)) return;
        if (blank) { NothingHeard(heard); return; }

        // "Yes" with no question open is not a command. If a command is still working it may be about to ask one, but a yes
        // said before the question was on screen must not count: the point of asking is that the user has seen it.
        if (ConfirmationParser.IsBareAnswer(text))
        {
            bool working = Volatile.Read(ref commandsInFlight) > 0;
            // In an open WhatsApp chat a plain "ok" or "yes" is something to say, not an answer to nothing. (Not while a command is still
            // working: it may be about to ask a question.)
            if (!working && await TryTypeInChatAsync(text)) return;
            Console.WriteLine(working ? "  (no question yet: answer once it is asked)" : "  (nothing to answer)");
            notch.Show(NotchKind.Warning, working ? "No question yet" : "Nothing to answer", working ? "Answer once it is asked" : $"Heard “{NotchPolicy.TailForDisplay(text, 24)}”");
            return;
        }
        text = RepairCommandTranscript(text);
        EnqueueCommand(text, wake: heard.Tag is WakeTag);
    }

    // Misheard command words and names, fixed by sound against the apps and contacts on this PC ("open no pad" is "open Notepad").
    // Only on the command path: dictation, answers and chat text never get here. The corpus keeps the raw transcript.
    string RepairCommandTranscript(string text)
    {
        if (!Cfg().Speech.RepairTranscripts || IsRuleText(text)) return text; // rule phrases stay as said (Host.Rules.cs)
        try
        {
            var vocabulary = new TranscriptVocabulary(catalog.Apps.Select(a => a.DisplayName), LoadContacts().Select(c => c.DisplayName));
            var repaired = TranscriptRepair.Repair(text, vocabulary);
            if (!repaired.Changed) return text;
            Console.WriteLine($"  heard as \"{repaired.Text}\" ({repaired.Reason})");
            return repaired.Text;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"  (transcript repair skipped: {ex.Message})");
            return text;
        }
    }

    async Task HearAllAsync(CancellationToken ct)
    {
        await foreach (var heard in talk.Utterances.ReadAllAsync(ct))
        {
            try { await HearAsync(heard); }
            catch (Exception ex)
            {
                // A model that will not load, a full disk: say so and keep listening for the next press.
                Console.WriteLine($"  error: {ex.Message}");
                notch.Show(NotchKind.Error, "Couldn't hear that", NotchPolicy.TailForDisplay(ex.Message, 44));
            }
            finally
            {
                if (Interlocked.Decrement(ref voiceInFlight) == 0) TrimSoon();
                SettleIfIdle();
            }
        }
    }
}
