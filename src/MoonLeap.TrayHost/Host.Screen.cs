using System.Diagnostics;
using MoonLeap.Core.Agent;
using MoonLeap.Core.Brain;
using MoonLeap.Core.Safety;
using MoonLeap.Core.Settings;
using MoonLeap.Core.Ui;
using MoonLeap.Platform.Windows.Apps;
using MoonLeap.Platform.Windows.Audio;
using MoonLeap.Platform.Windows.Automation;
using MoonLeap.Platform.Windows.Input;
using MoonLeap.Platform.Windows.Ui;

namespace MoonLeap.TrayHost;

// Questions about the screen ("what's on my screen", "which button saves", "explain this error") and lessons ("how do I turn on
// bluetooth"). A question is answered from the window's element table, plus a screenshot only when the question needs eyes; the answer
// goes to the console, the notch and the moon's bubble (and is read aloud when General.SpeakAnswers is on), and if it names an element
// the moon flies there. A lesson runs the agent in teach mode: it points at one step at a time and waits for the user; it never clicks.
internal sealed partial class MoonLeapHost
{
    /// <summary>How long the moon keeps pointing at the element an answer names.</summary>
    static readonly TimeSpan PointFor = TimeSpan.FromSeconds(10);

    /// <summary>What one screen question cost and returned.</summary>
    sealed record ScreenAsk(ScreenAnswer? Answer, BrainReply? Reply, BrainTier Tier, bool ImageSent, bool ImageDropped, int ImageBytes,
        int Elements, string Notes, long Milliseconds);

    /// <summary>
    /// Runs before the intent parser (which would read "read this" as "open this"): screen questions and lessons, said by the user.
    /// False means it is neither, or no brain may take it, and the normal routing goes on.
    /// </summary>
    async Task<bool> TryScreenAsync(string transcript)
    {
        if (SafetyGate.IsUntrusted(origin)) return false;
        var cfg = Cfg();
        var app = KeyboardInjector.ForegroundAppName();
        if (AgentPrompt.IsTeachGoal(transcript))
        {
            if (!(cfg.Agent.Enabled && cfg.Brains.Enabled && agentRun is null && BrainDesk.CanRoute(cfg.Brains, BrainTask.Agent, app))) return false;
            Console.WriteLine("  -> teach: one step at a time, you do each one");
            return await RunAgentAsync(transcript) is not null;
        }
        if (!ScreenQuestion.IsScreenQuestion(transcript)) return false;
        if (!cfg.Brains.Enabled || !BrainDesk.CanRoute(cfg.Brains, BrainTask.Answer, app))
        {
            Console.WriteLine("  -> a screen question, but no brain is set up (Settings > Brains)");
            notch.Show(NotchKind.Warning, "No brain to ask", "Set one up in Settings > Brains");
            return true;
        }
        var result = await AskAboutScreenAsync(transcript, cfg.Brains, speak: cfg.General.SpeakAnswers);
        return result is not null;
    }

    /// <summary>Reads the window in front, asks the brain, shows (and maybe speaks) the answer.</summary>
    async Task<ScreenAsk?> AskAboutScreenAsync(string question, BrainSettings brains, bool speak, bool monitor = false)
    {
        var timer = Stopwatch.StartNew();
        var app = KeyboardInjector.ForegroundAppName();
        notch.Show(NotchKind.Working, "Looking at your screen", NotchPolicy.TailForDisplay(question, 40));
        var snapshot = await Task.Run(() => UiaSnapshotReader.CaptureForeground());
        for (int retry = 0; snapshot is null && retry < 3; retry++) // the focus may still be moving (a window just came to the front)
        {
            await Task.Delay(250);
            snapshot = await Task.Run(() => UiaSnapshotReader.CaptureForeground());
        }

        // A privacy app in front (a password manager): no picture at all. The router already keeps every cloud brain away then.
        bool privacy = BrainRouter.IsPrivacyApp(brains.PrivacyApps, app);
        ScreenShot? shot = null;
        if (!privacy && ScreenQuestion.WantsImage(question, snapshot))
            // The picture is of the same window the table was read from, even if the focus moved in between.
            shot = await Task.Run(() => monitor ? ScreenCapture.CaptureMonitorUnderCursor()
                : snapshot is { WindowHandle: not 0 } s ? ScreenCapture.CaptureWindow((nint)s.WindowHandle) : ScreenCapture.CaptureForeground());
        var image = shot is null ? null : new BrainImage(ScreenShot.MediaType, shot.Jpeg);
        var table = snapshot is null ? "(the window in front could not be read)" : TreeText.Render(snapshot);
        Console.WriteLine($"  screen: {snapshot?.App ?? app ?? "?"} \"{AgentPrompt.OneLine(snapshot?.Title, 50)}\", {snapshot?.Elements.Count ?? 0} elements"
            + (shot is null ? (privacy ? ", no screenshot (privacy app)" : ", no screenshot") : $", screenshot {shot.Width}x{shot.Height} {shot.Jpeg.Length / 1024} KB ({shot.Method})"));

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(brains.TimeoutSeconds + 10));
        var outcome = await BrainDesk.AskAsync(brains, BrainTask.Answer, ScreenQuestion.Build(question, table, image), app, cts.Token);
        bool dropped = false;
        if (outcome.Reply is null && image is not null && !cts.IsCancellationRequested)
        {
            // A brain that cannot read pictures (a text-only model, a built-in brain without the vision add-on) refuses the whole
            // request. Ask again with the table alone.
            Console.WriteLine($"  (no brain took the screenshot: {AgentPrompt.OneLine(outcome.Notes, 160)}; asking with the table alone)");
            dropped = true;
            outcome = await BrainDesk.AskAsync(brains, BrainTask.Answer, ScreenQuestion.Build(question, table, null), app, cts.Token);
        }
        if (outcome.Reply is not { } reply)
        {
            Console.WriteLine($"  -> no brain answered: {outcome.Notes}");
            notch.Show(NotchKind.Warning, "No answer", NotchPolicy.TailForDisplay(outcome.Notes, 44));
            return new ScreenAsk(null, null, outcome.Tier, image is not null && !dropped, dropped, shot?.Jpeg.Length ?? 0, snapshot?.Elements.Count ?? 0, outcome.Notes, timer.ElapsedMilliseconds);
        }

        var answer = ScreenQuestion.Parse(reply.Text, snapshot);
        if (answer.Target is not null && !ScreenQuestion.WantsPoint(question)) answer = answer with { Target = null, PointedRef = null };
        var text = answer.Text.Length > 0 ? answer.Text : "I could not tell from what is on screen.";
        Console.WriteLine($"  brain {reply.Model} ({outcome.Tier.ToString().ToLowerInvariant()}) {reply.Elapsed.TotalMilliseconds:0} ms, {reply.InputTokens}+{reply.OutputTokens} tokens"
            + (image is not null && !dropped ? ", with screenshot" : ""));
        Console.WriteLine($"  answer: {text}");
        notch.Show(NotchKind.Success, ScreenQuestion.FirstSentence(text, 44), "");
        if (answer.Target is { } t)
        {
            Console.WriteLine($"  -> point at #{t.Ref} {t.Role} \"{AgentPrompt.OneLine(t.Name, 40)}\"");
            companion?.FlyTo(t.X + t.Width / 2, t.Y + t.Height / 2, CompanionDirector.Shorten(t.Name.Length > 0 ? t.Name : ScreenQuestion.FirstSentence(text, 30)));
            var moon = companion;
            _ = Task.Delay(PointFor).ContinueWith(_ => { try { moon?.Rest(); } catch (Exception) { } }, TaskScheduler.Default);
        }
        if (speak && !dry)
        {
            try { SapiVoice.Speak(text); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { Console.WriteLine($"  (could not speak: {ex.Message})"); }
        }
        return new ScreenAsk(answer with { Text = text }, reply, outcome.Tier, image is not null && !dropped, dropped, shot?.Jpeg.Length ?? 0,
            snapshot?.Elements.Count ?? 0, outcome.Notes, timer.ElapsedMilliseconds);
    }

    /// <summary>
    /// --screen-ask "question": one screen question (or, for "how do I…", one lesson) about the window in front, then exit. --app id brings
    /// that running app to the front first; --monitor sends the whole monitor instead of the window; --local / --cloud force where the
    /// brain runs; --model picks another model of the local server; --speak reads the answer aloud; --save-shot path keeps the picture.
    /// </summary>
    public async Task<int> RunScreenAskCliAsync(string[] args)
    {
        var question = typed ?? "";
        if (string.IsNullOrWhiteSpace(question))
        {
            Console.WriteLine("Usage: MoonLeap.TrayHost --screen-ask \"what's on my screen\" [--app calculator] [--monitor] [--local|--cloud] [--model name] [--speak] [--save-shot file.jpg]");
            return 2;
        }
        var brains = MoonLeapSettings.Parse(Cfg().ToJson()).Brains; // a copy: the flags never change the saved settings
        brains.Enabled = true;
        brains.TimeoutSeconds = Math.Max(brains.TimeoutSeconds, 90); // a cold model may still be loading
        if (args.Contains("--local")) brains.Mode = BrainMode.LocalOnly;
        if (args.Contains("--cloud")) brains.Mode = BrainMode.CloudOnly;
        if (CliValue(args, "--model") is { } model)
            foreach (var p in brains.Providers.Where(p => p.Provider == brains.LocalProvider)) p.Model = model;
        if (CliValue(args, "--app") is { } wanted && !await FocusForCliAsync(wanted)) return 1;

        var front = UiaSnapshotReader.CaptureForeground();
        Console.WriteLine($"In front: {front?.App ?? "nothing"} \"{front?.Title}\"");
        try
        {
            if (AgentPrompt.IsTeachGoal(question))
            {
                Console.WriteLine($"> teach \"{question}\"");
                var lesson = await RunAgentAsync(question, null, brains);
                return lesson is { Success: true } ? 0 : 1;
            }
            Console.WriteLine($"> screen question \"{question}\"{(ScreenQuestion.IsScreenQuestion(question) ? "" : " (not recognised as one by voice routing; asked anyway)")}");
            if (CliValue(args, "--save-shot") is { } path && ScreenCapture.CaptureForeground() is { } saved)
            {
                await File.WriteAllBytesAsync(path, saved.Jpeg);
                Console.WriteLine($"  saved {saved.Width}x{saved.Height} ({saved.Jpeg.Length / 1024} KB) to {path}");
            }
            var result = await AskAboutScreenAsync(question, brains, speak: false, monitor: args.Contains("--monitor"));
            if (result is null) return 1;
            Console.WriteLine($"result: image {(result.ImageSent ? $"sent ({result.ImageBytes / 1024} KB)" : result.ImageDropped ? "dropped (brain refused it)" : "not sent")}"
                + $" · {result.Elements} elements · {(result.Reply is { } r ? $"{r.InputTokens}+{r.OutputTokens} tokens · brain {r.Elapsed.TotalMilliseconds:0} ms" : "no reply")}"
                + $" · total {result.Milliseconds} ms · point {(result.Answer?.PointedRef is { } n ? "#" + n.ToString(System.Globalization.CultureInfo.InvariantCulture) : "none")}");
            if (args.Contains("--speak") && result.Answer is { } spoken)
            {
                var hr = await SapiVoice.SpeakAndWaitAsync(spoken.Text, TimeSpan.FromSeconds(30));
                Console.WriteLine($"  spoken (SAPI hr=0x{hr:X8}, volume self-check {SapiVoice.CheckVolume()})");
            }
            return result.Answer is null ? 1 : 0;
        }
        finally { BrainDesk.Shutdown(); }
    }

    static string? CliValue(string[] args, string flag)
    {
        var i = Array.IndexOf(args, flag);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    /// <summary>Brings a running app to the front for a command-line run; false (and says why) if it is not running or will not come.</summary>
    async Task<bool> FocusForCliAsync(string wanted)
    {
        var running = RunningAll();
        var entry = running.FirstOrDefault(a => a.Id.Equals(wanted, StringComparison.OrdinalIgnoreCase))
            ?? running.FirstOrDefault(a => a.DisplayName.Equals(wanted, StringComparison.OrdinalIgnoreCase));
        if (entry is null || WindowFocuser.Focus(entry) != FocusResult.Done)
        {
            Console.WriteLine($"Could not bring {wanted} to the front; nothing was asked.");
            return false;
        }
        for (int i = 0; i < 10 && UiaSnapshotReader.CaptureForeground() is null; i++) await Task.Delay(200);
        return true;
    }
}
