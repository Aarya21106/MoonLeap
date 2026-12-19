using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using MoonLeap.Core.Agent;
using MoonLeap.Core.Nlu;
using MoonLeap.Core.Safety;
using MoonLeap.Core.Ui;
using MoonLeap.Platform.Windows.Automation;
using MoonLeap.Platform.Windows.Input;

namespace MoonLeap.TrayHost;

// Instant commands (Phase 6): "new tab", "scroll down", "erase it", "again". Keys and the wheel for the window in front, through the
// screen actor (which asks SafetyGate first). MoonLeap never takes the focus, so the window in front is the one the user was in.
internal sealed partial class MoonLeapHost
{
    readonly WindowsScreenActor instantActor = new();
    InstantIntent? lastInstant;
    DateTime lastInstantAt = DateTime.MinValue;

    // The window in front when the words were heard (hotkey pressed, wake word, or the typed line): an instant command acts on that one, or on nothing.
    long heardWindow, heardTicks;
    static readonly long HeardFreshMs = 20_000;

    /// <summary>Remembers the window in front now: where the command being spoken will land.</summary>
    void NoteHeard()
    {
        var window = DictationTyper.Foreground();
        if (window == 0) return;
        Volatile.Write(ref heardWindow, (long)window);
        Volatile.Write(ref heardTicks, Environment.TickCount64);
    }

    /// <summary>The window noted when the words were heard (once), or the one in front when nothing fresh was noted.</summary>
    nint TakeHeardWindow()
    {
        var noted = (nint)Interlocked.Exchange(ref heardWindow, 0);
        return noted != 0 && Environment.TickCount64 - Volatile.Read(ref heardTicks) <= HeardFreshMs ? noted : DictationTyper.Foreground();
    }

    /// <summary>"again" repeats the last instant command only this soon after it.</summary>
    static readonly TimeSpan RepeatWindow = TimeSpan.FromSeconds(60);

    static readonly HashSet<string> Browsers = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome", "msedge", "firefox", "brave", "opera", "opera_gx", "vivaldi", "arc", "chromium", "iexplore", "librewolf", "waterfox",
    };

    /// <summary>
    /// Runs an <see cref="InstantIntent"/> or <see cref="RepeatIntent"/>. False when it does not apply (switched off with something
    /// else to fall back on, a browser-only command with no browser in front, nothing to repeat): the caller then routes the words
    /// as they would be read without instant commands.
    /// </summary>
    async Task<bool> TryInstantAsync(Intent intent)
    {
        InstantIntent instant;
        if (intent is RepeatIntent repeat)
        {
            if (lastInstant is null || DateTime.UtcNow - lastInstantAt > RepeatWindow || !Cfg().Agent.InstantCommands) return false;
            instant = repeat.ALittle && lastInstant.Steps is [ScrollCommand scroll]
                ? lastInstant with { Command = scroll with { Amount = InstantCommands.ScrollLittle }, Then = null }
                : lastInstant;
            Console.WriteLine($"  -> again: {instant.Label}");
        }
        else instant = (InstantIntent)intent;

        if (!Cfg().Agent.InstantCommands)
        {
            if (instant.Fallback is not null) return false;
            Blocked("Instant commands");
            return true;
        }
        var app = KeyboardInjector.ForegroundProcessName() ?? "";
        if (instant.BrowserOnly && !Browsers.Contains(app)) return false; // "go to youtube.com" with no browser in front opens one the usual way

        var plan = string.Join(", ", instant.Steps.Select(CommandGrammar.Format));
        Console.WriteLine($"  -> instant: {instant.Label} [{plan}] in {(app.Length > 0 ? app : "the window in front")}");
        if (instant.NeedsTextField && DictationTyper.Check(DictationTyper.Foreground()) is not TypeOutcome.Typed and var why)
        {
            var reason = why == TypeOutcome.PasswordField ? "MoonLeap never touches password fields" : "Click in a text box first";
            Console.WriteLine($"  Not done: {instant.Label} only works in a text box ({why}).");
            notch.Show(NotchKind.Warning, "No text box in front", reason);
            return true;
        }
        if (dry)
        {
            foreach (var step in instant.Steps)
                if (Gated(step, app) is { } record) Console.WriteLine($"  gate for {CommandGrammar.Format(step)}: {Describe(SafetyGate.Evaluate(record))}");
            return true;
        }

        // The window the words were heard in: checked here, and again by the actor right before the keys go out.
        var target = TakeHeardWindow();
        if (target != 0 && DictationTyper.Foreground() != target)
        {
            Console.WriteLine($"  Not done: the window in front changed since you spoke ({instant.Label}).");
            notch.Show(NotchKind.Warning, "Window changed", "Say it again");
            return true;
        }
        var heard = target == 0 ? null : new UiSnapshot(app, "", target, [], DateTimeOffset.Now);

        var timer = Stopwatch.StartNew();
        foreach (var step in instant.Steps)
        {
            var result = await instantActor.ExecuteAsync(step, heard, origin, ActMode.Drive, CancellationToken.None);
            if (result.Status == ActStatus.NeedsConfirmation)
            {
                if (!await AskAsync($"{result.Detail} Go ahead?"))
                {
                    Console.WriteLine("  Not done: you said no.");
                    notch.Show(NotchKind.Warning, "Not done", instant.Label);
                    return true;
                }
                result = await instantActor.ExecuteConfirmedAsync(step, heard, origin, ActMode.Drive, CancellationToken.None);
            }
            if (result.Status != ActStatus.Done)
            {
                Console.WriteLine($"  {result.Status}: {result.Detail}");
                notch.Show(result.Status == ActStatus.Refused ? NotchKind.Warning : NotchKind.Error,
                    result.Status == ActStatus.Refused ? "Not allowed" : "Couldn't do that", NotchPolicy.TailForDisplay(result.Detail, 44));
                return true;
            }
        }
        timer.Stop();
        Console.WriteLine($"  done in {timer.ElapsedMilliseconds} ms");
        notch.Show(NotchKind.Success, "Done", instant.Label);
        lastInstant = instant;
        lastInstantAt = DateTime.UtcNow;
        return true;
    }

    /// <summary>The gate record a step will be checked with, for dry runs (the actor builds the same one).</summary>
    ActionRecord? Gated(AgentCommand step, string app) => step switch
    {
        PressCommand p => new ActionRecord(ActionKind.PressKeys, app.Length > 0 ? app : "window", p.Keys, origin, ActMode.Drive),
        TypeCommand t => new ActionRecord(ActionKind.TypeText, app.Length > 0 ? app : "window", t.Text, origin, ActMode.Drive),
        _ => null,
    };
}

/// <summary>
/// <c>--act "&lt;line&gt;" [--act "&lt;line&gt;" …] [--expect notepad] [--title "part of the title"] [--background] [--now]</c>: runs agent command lines once against the
/// window in front after 3 seconds (time to click into it), and prints each result and how long it took. Refuses when the window in
/// front is not the expected app, so a test never types into the wrong window.
/// </summary>
internal static class ActCli
{
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextW(nint hwnd, char[] text, int max);

    public static async Task<int> RunAsync(string[] args)
    {
        var lines = new List<string>();
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--act") lines.Add(args[i + 1]);
        var commands = new List<AgentCommand>();
        foreach (var line in lines)
        {
            if (CommandGrammar.Parse(line) is not { } command) { Console.WriteLine($"Not a command: {line}"); return 2; }
            commands.Add(command);
        }
        if (commands.Count == 0) { Console.WriteLine("Usage: MoonLeap.TrayHost --act \"press ctrl+t\" [--act \"type \\\"hi\\\"\"] [--expect chrome] [--title \"part of the title\"] [--background] [--now]"); return 2; }
        var expectIndex = Array.IndexOf(args, "--expect");
        var expect = expectIndex >= 0 && expectIndex + 1 < args.Length ? args[expectIndex + 1] : null;
        var titleIndex = Array.IndexOf(args, "--title");
        var mustTitle = titleIndex >= 0 && titleIndex + 1 < args.Length ? args[titleIndex + 1] : null;
        var mode = args.Contains("--background") ? ActMode.Background : args.Contains("--dryrun") ? ActMode.DryRun : ActMode.Drive;
        if (!args.Contains("--now")) { Console.WriteLine("Acting on the window in front in 3 s..."); await Task.Delay(3000); }

        var actor = new WindowsScreenActor();
        UiSnapshot? snapshot = null;
        foreach (var command in commands)
        {
            var app = KeyboardInjector.ForegroundProcessName() ?? "";
            var title = Title();
            if (expect is not null && !string.Equals(app, expect, StringComparison.OrdinalIgnoreCase))
            {
                Console.WriteLine($"Refused: {app} (\"{title}\") is in front, not {expect}. Nothing was done.");
                return 3;
            }
            if (mustTitle is not null && !title.Contains(mustTitle, StringComparison.OrdinalIgnoreCase))
            {
                Console.WriteLine($"Refused: the window in front is \"{title}\", which does not contain \"{mustTitle}\". Nothing was done.");
                return 3;
            }
            var timer = Stopwatch.StartNew();
            if (NeedsSnapshot(command) && snapshot is null) snapshot = await actor.PerceiveAsync(CancellationToken.None);
            var result = await actor.ExecuteAsync(command, snapshot, ActionOrigin.Reflex, mode, CancellationToken.None);
            timer.Stop();
            Console.WriteLine($"{CommandGrammar.Format(command),-36} -> {result.Status}: {result.Detail}  ({timer.ElapsedMilliseconds} ms, {app} \"{title}\")");
            if (result.Status != ActStatus.Done) return 1;
            if (command is ClickCommand or TypeCommand { Ref: not null }) snapshot = null; // the screen changed
        }
        return 0;
    }

    private static bool NeedsSnapshot(AgentCommand c) => c is ClickCommand or TypeCommand { Ref: not null } or ScrollCommand { Ref: not null } or PointCommand;

    private static string Title()
    {
        var buffer = new char[256];
        int n = GetWindowTextW(GetForegroundWindow(), buffer, buffer.Length);
        return new StringBuilder().Append(buffer, 0, Math.Max(0, n)).ToString();
    }
}
