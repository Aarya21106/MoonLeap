using System.Diagnostics;
using System.Threading.Channels;
using MoonLeap.Core.Apps;
using MoonLeap.Core.Audio;
using MoonLeap.Core.Input;
using MoonLeap.Core.Models;
using MoonLeap.Core.Nlu;
using MoonLeap.Core.Safety;
using MoonLeap.Core.Settings;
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

// Apps, windows and Windows settings pages: open, close, quit, force close, window state, and the administrator fallback.
internal sealed partial class MoonLeapHost
{
    /// <summary>Opens or closes a Windows settings page or tool. Closing asks for administrator rights if the tool needs them.</summary>
    async Task ExecuteSettingsAsync(SettingsTarget target, bool close)
    {
        if (!Cfg().Commands.SystemSettings) { Blocked("Windows settings"); return; }
        Console.WriteLine($"  -> {(close ? "Close" : "Open")} {target.Name}");
        notch.Show(NotchKind.Working, close ? "Closing" : "Opening", target.Name);
        if (!close)
        {
            // A brain's plan may never open a shell or an admin tool, and asks before opening any other page (by key, not voice).
            var gate = SafetyGate.Evaluate(new(ActionKind.OpenPlace, target.FileName, target.Arguments, origin, Name: target.Name));
            if (gate.Denied)
            {
                Console.WriteLine($"  Refused: {gate.Reason}");
                notch.Show(NotchKind.Warning, "Not allowed", NotchPolicy.TailForDisplay(gate.Reason, 44));
                return;
            }
            if (dry) { Console.WriteLine($"  (dry run) safety gate: {Describe(gate)}"); return; }
            if (gate.NeedsConfirmation && !await AskAsync($"Open {target.Name}?", keyOnly: SafetyGate.IsUntrusted(origin))) return;
            SettingsLauncher.Open(target);
            notch.Show(NotchKind.Success, "Opened", target.Name);
            return;
        }
        if (dry) return;

        var closed = await SettingsLauncher.CloseAsync(target);
        if (closed.Found == 0)
        {
            Console.WriteLine($"  {target.Name} is not open.");
            notch.Show(NotchKind.Warning, "Not open", target.Name);
        }
        else if (closed.Denied)
        {
            notch.Show(NotchKind.Warning, "Needs administrator", $"{target.Name} runs as admin");
            await CloseAsAdministratorAsync(target.Name, ElevatedHelper.CloseWindowFlag, target.WindowTitle);
        }
        else if (closed.Remaining > 0)
        {
            Console.WriteLine($"  {target.Name} did not close (it may be asking to save).");
            notch.Show(NotchKind.Warning, "Still open", target.Name);
        }
        else
        {
            Console.WriteLine($"  closed {target.Name}");
            notch.Show(NotchKind.Success, "Closed", target.Name);
        }
    }

    Func<AppEntry, double>? PriorOrNull() => Cfg().Commands.PreferFrequentApps ? usage.Prior : null;

    async Task HandleAppAsync(string transcript)
    {
        // "minimize this window", "maximize it": the window in front, not an app to look up.
        if (CommandParser.Parse(transcript) is { } windowCommand && ParsedCommand.IsWindowVerb(windowCommand.Verb) && CommandParser.IsForegroundReference(windowCommand.Target))
        {
            if (!Allowed(windowCommand.Verb)) { Blocked("Window control"); return; }
            Console.WriteLine($"  -> {windowCommand.Verb} the window in front");
            if (dry) return;
            ReportWindow(await WindowState.ApplyToForegroundAsync(windowCommand.Verb), windowCommand.Verb, "This window");
            return;
        }

        var result = CommandInterpreter.Interpret(transcript, catalog.Apps, RunningAll, PriorOrNull(), Cfg().Commands.SystemSettings ? catalog.ApplyLearned(SystemSettings.Entries) : null);
        if (result is { Kind: InterpretationKind.NotFound, Verb: CommandVerb.Open })
        {
            await catalog.RefreshAsync(); // the app may have been installed since the cache was built
            result = CommandInterpreter.Interpret(transcript, catalog.Apps, RunningAll, PriorOrNull(), Cfg().Commands.SystemSettings ? catalog.ApplyLearned(SystemSettings.Entries) : null);
        }

        if (ChatDictation.IsPlainSpeech(transcript, result) && await TryTypeInChatAsync(transcript)) return;
        Console.WriteLine($"  -> {result.Kind}: {result.Message}");
        if (result.Kind is InterpretationKind.Execute or InterpretationKind.Confirm && !Allowed(result.Verb))
        {
            Blocked(result.Verb switch
            {
                CommandVerb.Open => "Opening apps",
                CommandVerb.ForceClose => "Force close",
                _ when ParsedCommand.IsWindowVerb(result.Verb) => "Window control",
                _ => "Closing apps",
            });
            return;
        }
        switch (result.Kind)
        {
            case InterpretationKind.NotFound:
                notch.Show(NotchKind.Error, "Not found", NotchPolicy.TailForDisplay(result.Message, 44));
                break;
            case InterpretationKind.NotUnderstood:
                if (await TryBrainRewriteAsync(transcript)) break;
                notch.Show(NotchKind.Warning, "Didn't catch that", NotchPolicy.TailForDisplay(transcript, 40));
                break;
            case InterpretationKind.Execute:
                await ExecuteAsync(result.Verb, result.Apps, result.Then);
                break;
            case InterpretationKind.Confirm:
                foreach (var candidate in result.Apps)
                {
                    if (!await AskAsync($"{result.Verb} \"{candidate.DisplayName}\"?"))
                    {
                        if (QuestionSuperseded()) break; // they said another command (often the app's name again): do not ask about the other candidates
                        continue;
                    }
                    // Learn what the user calls it, but only after the same confirmation happens twice (one odd mishearing must not stick).
                    var spokenTarget = CommandParser.Parse(transcript)?.Target ?? CommandParser.GuessVerbs(transcript).FirstOrDefault().Command?.Target;
                    if (Cfg().Commands.LearnNicknames && spokenTarget is { } spoken && AliasPolicy.IsLearnable(spoken))
                    {
                        Console.WriteLine(catalog.Learn(spoken, candidate.DisplayName)
                            ? $"  (learned: \"{spoken}\" means {candidate.DisplayName})"
                            : $"  (noted: if \"{spoken}\" means {candidate.DisplayName} again, I will remember it)");
                    }
                    await ExecuteAsync(result.Verb, [candidate], result.Then);
                    break;
                }
                break;
        }
    }

    async Task ExecuteAsync(CommandVerb verb, IReadOnlyList<AppEntry> apps, CommandVerb? then = null)
    {
        if (dry)
        {
            Console.WriteLine($"  (dry run) would {verb}: {string.Join(", ", apps.Select(a => a.DisplayName))}");
            foreach (var app in apps)
                Console.WriteLine($"  (dry run) safety gate for {app.DisplayName}: {Describe(SafetyGate.Evaluate(new(SafetyGate.KindOf(verb), app.Id, Origin: origin, Name: app.DisplayName)))}");
            return;
        }
        foreach (var app in apps)
        {
            if (SystemSettings.FromEntry(app) is { } tool) { await ExecuteSettingsAsync(tool, verb != CommandVerb.Open); continue; }
            // Refusals happen here, before anything starts; questions are asked at the step that needs them (force close, administrator).
            var gate = SafetyGate.Evaluate(new(SafetyGate.KindOf(verb), app.Id, Origin: origin, Name: app.DisplayName));
            if (gate.Denied)
            {
                Console.WriteLine($"  Refused: {gate.Reason}");
                notch.Show(NotchKind.Warning, "Not allowed", NotchPolicy.TailForDisplay(gate.Reason, 44));
                continue;
            }
            // A brain's rewrite may close something only after a yes (force close and administrator ask at their own step below).
            // An agent's open asks too, answered by key only (a voice "yes" could come from the screen or the room).
            if (gate.NeedsConfirmation && origin != ActionOrigin.Reflex && verb is CommandVerb.Close or CommandVerb.Quit or CommandVerb.Open
                && !await AskAsync($"{verb.ToString().ToLowerInvariant()} {app.DisplayName}?", keyOnly: verb == CommandVerb.Open && SafetyGate.IsUntrusted(origin))) continue;
            if (Cfg().Privacy.RememberUsage) usage.Record(app.DisplayName); // remembered as a hint for which app a mishearing probably meant
            switch (verb)
            {
                case CommandVerb.Open:
                {
                    notch.Show(NotchKind.Working, "Opening", app.DisplayName);
                    // Already open? Bring it to the front instead of starting a second copy.
                    var alreadyOpen = RunningOf(app);
                    if (alreadyOpen is not null)
                    {
                        var focus = await Task.Run(() => WindowFocuser.Focus(alreadyOpen));
                        if (focus == FocusResult.Done)
                        {
                            Console.WriteLine($"  {app.DisplayName} is already open; brought it to the front");
                            notch.Show(NotchKind.Success, "Switched to", app.DisplayName);
                            if (then is { } already) await ChangeWindowAsync(alreadyOpen, already);
                            break;
                        }
                        if (focus == FocusResult.Blocked)
                        {
                            // It is open: starting another copy would not help. Say so instead of claiming it is in front.
                            Console.WriteLine($"  {app.DisplayName} is open, but Windows would not bring it to the front");
                            notch.Show(NotchKind.Warning, "Couldn't switch", $"{app.DisplayName} is open · click it in the taskbar");
                            break;
                        }
                    }

                    var tracker = AppTracker.Begin(app, catalog.Apps);
                    tracker.Launched(AppLauncher.Launch(app));

                    // Report success only once a window really appears.
                    bool shown = false;
                    // Another command is already waiting: do not make it sit through this app's start-up.
                    for (int i = 0; i < 12 && !shown && !OthersWaiting(); i++)
                    {
                        await Task.Delay(500);
                        shown = RunningOf(app) is not null;
                    }
                    if (shown)
                    {
                        Console.WriteLine($"  opened {app.DisplayName}");
                        notch.Show(NotchKind.Success, "Opened", app.DisplayName);
                        if (then is { } next && RunningOf(app) is { } opened) await ChangeWindowAsync(opened, next);
                    }
                    else if (OthersWaiting())
                    {
                        Console.WriteLine($"  launched {app.DisplayName} (moving on to the next command)");
                        notch.Show(NotchKind.Success, "Launched", app.DisplayName);
                    }
                    else
                    {
                        Console.WriteLine($"  launched {app.DisplayName}, but no window has appeared yet");
                        notch.Show(NotchKind.Warning, "Launched", $"{app.DisplayName} · no window yet");
                    }

                    // Learn which processes belong to this app so it can be closed later even if no process shares its name.
                    var tracking = tracker.CompleteAsync(processMap, TimeSpan.FromSeconds(typed is not null ? 6 : 20))
                        .ContinueWith(t =>
                        {
                            if (t.IsCompletedSuccessfully && t.Result.Count > 0)
                                Console.WriteLine($"  (learned processes of {app.DisplayName}: {string.Join(", ", t.Result)})");
                        });
                    if (typed is not null) await tracking; // typed mode exits right after, so wait for it
                    break;
                }
                case CommandVerb.Close:
                case CommandVerb.Quit:
                {
                    notch.Show(NotchKind.Working, verb == CommandVerb.Quit ? "Quitting" : "Closing", app.DisplayName);
                    var r = await WindowCloser.CloseAsync(app.Id, TimeSpan.FromSeconds(2.5), app.DisplayName);
                    if (r.NotFound)
                    {
                        Console.WriteLine($"  could not find a running {app.DisplayName} to close.");
                        notch.Show(NotchKind.Warning, "Not found", $"No running {app.DisplayName}");
                    }
                    else if (r.AccessDenied)
                    {
                        notch.Show(NotchKind.Warning, "Needs administrator", $"{app.DisplayName} runs as admin");
                        await CloseAsAdministratorAsync(app.DisplayName, ElevatedHelper.CloseAppFlag, app.Id, app.DisplayName);
                    }
                    else if (r.WindowsLeft > 0)
                    {
                        Console.WriteLine(r.Hung
                            ? $"  {app.DisplayName} is not responding. Say \"force close {app.DisplayName}\" to end it."
                            : $"  {app.DisplayName} still has {r.WindowsLeft} window(s) open (it may be asking to save). Answer it, or say \"force close {app.DisplayName}\".");
                        notch.Show(NotchKind.Warning, r.Hung ? "Not responding" : "Still open", r.Hung ? $"Say “force close {app.DisplayName}”" : $"{app.DisplayName} may be asking to save");
                    }
                    else if (r.BackgroundProcesses > 0 && verb == CommandVerb.Close)
                    {
                        Console.WriteLine($"  closed {app.DisplayName}'s window; it keeps running in the background ({r.BackgroundProcesses} process(es)). Say \"quit {app.DisplayName}\" to end it completely.");
                        notch.Show(NotchKind.Success, "Closed", $"{app.DisplayName} · still running in background");
                    }
                    else if (r.BackgroundProcesses > 0)
                    {
                        int alive = await WindowCloser.EndBackgroundAsync(app.Id, TimeSpan.FromSeconds(3));
                        if (alive == 0)
                        {
                            Console.WriteLine($"  quit {app.DisplayName}");
                            notch.Show(NotchKind.Success, "Quit", app.DisplayName);
                        }
                        else if (await PassGateAsync(new(ActionKind.EndBackground, app.Id, Name: app.DisplayName), $"{app.DisplayName} still has {alive} background process(es). Force end them?"))
                            await ForceEndAsync(app);
                    }
                    else
                    {
                        Console.WriteLine($"  closed {app.DisplayName}");
                        notch.Show(NotchKind.Success, verb == CommandVerb.Quit ? "Quit" : "Closed", app.DisplayName);
                    }
                    break;
                }
                case CommandVerb.ForceClose:
                    if (await PassGateAsync(new(ActionKind.ForceClose, app.Id, Name: app.DisplayName), $"force close {app.DisplayName}? Unsaved work will be lost."))
                        await ForceEndAsync(app);
                    break;
                case CommandVerb.Maximize:
                case CommandVerb.Minimize:
                case CommandVerb.FullScreen:
                case CommandVerb.Restore:
                case CommandVerb.Shrink:
                    await ChangeWindowAsync(app, verb);
                    break;
            }
        }
    }

    AppEntry? RunningOf(AppEntry app) => RunningApps.Find(Running(), app);

    async Task ChangeWindowAsync(AppEntry app, CommandVerb verb)
    {
        notch.Show(NotchKind.Working, WindowVerbing(verb), app.DisplayName);
        ReportWindow(await WindowState.ApplyAsync(app, verb), verb, app.DisplayName);
    }

    string WindowVerbing(CommandVerb verb) => verb switch { CommandVerb.Maximize => "Maximizing", CommandVerb.Minimize => "Minimizing", CommandVerb.FullScreen => "Going full screen", CommandVerb.Shrink => "Shrinking", _ => "Restoring" };
    string WindowVerbed(CommandVerb verb) => verb switch { CommandVerb.Maximize => "Maximized", CommandVerb.Minimize => "Minimized", CommandVerb.FullScreen => "Full screen", CommandVerb.Shrink => "Made smaller", _ => "Restored" };

    void ReportWindow(WindowOutcome outcome, CommandVerb verb, string name)
    {
        switch (outcome)
        {
            case WindowOutcome.Done:
                Console.WriteLine($"  {WindowVerbed(verb).ToLowerInvariant()} {name}");
                notch.Show(NotchKind.Success, WindowVerbed(verb), name);
                break;
            case WindowOutcome.AlreadyDone:
                Console.WriteLine($"  {name} is already {WindowVerbed(verb).ToLowerInvariant()}");
                notch.Show(NotchKind.Success, $"Already {WindowVerbed(verb).ToLowerInvariant()}", name);
                break;
            case WindowOutcome.NoWindow:
                Console.WriteLine($"  {name} has no window to change.");
                notch.Show(NotchKind.Warning, "No window", name);
                break;
            case WindowOutcome.Denied:
                Console.WriteLine($"  {name} runs as administrator, so MoonLeap cannot change its window.");
                notch.Show(NotchKind.Warning, "Needs administrator", $"{name} runs as admin");
                break;
            default:
                Console.WriteLine($"  {name} did not respond to {verb}.");
                notch.Show(NotchKind.Warning, "Didn't change", $"{name} ignored the request");
                break;
        }
    }

    /// <summary>Finds the app a command names, asking "did you mean...?" when unsure. Null when nothing was chosen (the notch already says why).</summary>
    async Task<IReadOnlyList<AppEntry>?> ResolveAppsAsync(ParsedCommand cmd)
    {
        var result = CommandInterpreter.Interpret(cmd, catalog.Apps, RunningAll, PriorOrNull());
        if (result is { Kind: InterpretationKind.NotFound, Verb: CommandVerb.Open })
        {
            await catalog.RefreshAsync();
            result = CommandInterpreter.Interpret(cmd, catalog.Apps, RunningAll, PriorOrNull());
        }
        Console.WriteLine($"  -> {result.Kind}: {result.Message}");
        switch (result.Kind)
        {
            case InterpretationKind.Execute:
                return result.Apps;
            case InterpretationKind.Confirm:
                foreach (var candidate in result.Apps)
                {
                    if (await AskAsync($"{(cmd.Verb == CommandVerb.Move ? "move" : "open")} \"{candidate.DisplayName}\"?")) return [candidate];
                    if (QuestionSuperseded()) break;
                }
                return null;
            case InterpretationKind.NotFound:
                notch.Show(NotchKind.Error, "Not found", NotchPolicy.TailForDisplay(result.Message, 44));
                return null;
            default:
                notch.Show(NotchKind.Warning, "Didn't catch that", NotchPolicy.TailForDisplay(cmd.Target, 40));
                return null;
        }
    }

    /// <summary>Ends an app without letting it save (after the user said yes), and reports what really happened.</summary>
    async Task ForceEndAsync(AppEntry app)
    {
        notch.Show(NotchKind.Working, "Force closing", app.DisplayName);
        var k = await Task.Run(() => WindowCloser.ForceKill(app.Id));
        if (!k.Supported)
        {
            Console.WriteLine($"  {app.DisplayName} is part of Windows itself and cannot be force closed. Close its windows instead.");
            notch.Show(NotchKind.Warning, "Can't force close", $"{app.DisplayName} is part of Windows");
        }
        else if (k.Survivors > 0 && k.AccessDenied)
        {
            notch.Show(NotchKind.Warning, "Needs administrator", $"{app.DisplayName} runs as admin");
            await CloseAsAdministratorAsync(app.DisplayName, ElevatedHelper.ForceKillFlag, app.Id);
        }
        else if (k.Survivors > 0)
        {
            Console.WriteLine($"  {k.Survivors} process(es) of {app.DisplayName} did not end.");
            notch.Show(NotchKind.Error, "Still running", app.DisplayName);
        }
        else if (k.Ended == 0)
        {
            Console.WriteLine($"  {app.DisplayName} is not running.");
            notch.Show(NotchKind.Warning, "Not found", $"No running {app.DisplayName}");
        }
        else
        {
            Console.WriteLine($"  force closed {app.DisplayName}");
            notch.Show(NotchKind.Success, "Force closed", app.DisplayName);
        }
    }

    /// <summary>An app refused to be closed because it runs as administrator: ask, then close it through a one-shot elevated copy of MoonLeap.</summary>
    async Task CloseAsAdministratorAsync(string name, params string[] helperArgs)
    {
        var target = helperArgs.Length > 1 ? helperArgs[1] : name; // the app id or process name the helper will act on
        if (!await PassGateAsync(new(ActionKind.CloseAsAdministrator, target, Name: name), $"{name} runs as administrator. Close it as administrator? Windows will ask you to approve.")) return;
        notch.Show(NotchKind.Working, "Waiting for Windows", "Approve the administrator prompt");
        var outcome = await Task.Run(() => ElevatedHelper.Run(helperArgs));
        switch (outcome)
        {
            case ElevatedOutcome.Closed:
                Console.WriteLine($"  closed {name} as administrator");
                notch.Show(NotchKind.Success, "Closed", $"{name} · as administrator");
                break;
            case ElevatedOutcome.Declined:
                Console.WriteLine($"  administrator prompt declined; {name} is still open");
                notch.Show(NotchKind.Warning, "Not approved", $"{name} is still open");
                break;
            case ElevatedOutcome.StillOpen:
                Console.WriteLine($"  {name} did not close (it may be asking to save).");
                notch.Show(NotchKind.Warning, "Still open", name);
                break;
            case ElevatedOutcome.NotFound:
                Console.WriteLine($"  {name} is no longer open.");
                notch.Show(NotchKind.Idle);
                break;
            default:
                Console.WriteLine($"  could not close {name} as administrator.");
                notch.Show(NotchKind.Error, "Could not close", name);
                break;
        }
    }
}
