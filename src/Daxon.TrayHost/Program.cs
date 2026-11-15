using System.Diagnostics;
using Daxon.Core.Apps;
using Daxon.Core.Audio;
using Daxon.Core.Input;
using Daxon.Core.Models;
using Daxon.Core.Nlu;
using Daxon.Core.Settings;
using Daxon.Core.Ui;
using Daxon.Platform.Windows.Apps;
using Daxon.Platform.Windows.Audio;
using Daxon.Platform.Windows.Input;
using Daxon.Platform.Windows.Settings;
using Daxon.Platform.Windows.Ui;
using Daxon.Speech;

// Usage: Daxon.TrayHost                      push-to-talk (Ctrl+Win)
//        Daxon.TrayHost --say "open chrome"  run a typed command; add --dry to only show what would happen
//        Daxon.TrayHost --import-contacts contacts.vcf [--country 91]  add phone contacts for WhatsApp
var dry = args.Contains("--dry");
if (await ElevatedHelper.RunIfHelperAsync(args) is { } helperExit) { Environment.Exit(helperExit); return; } // the one-shot administrator copy
if (args.Contains("--list-running"))
{
    foreach (var a in RunningApps.Snapshot(ProcessMap.Load(), AppCatalog.LoadCached().Apps, includeBackground: true)) Console.WriteLine($"{a.Id,-24} {a.DisplayName}");
    return;
}
var importIndex = Array.IndexOf(args, "--import-contacts");
if (importIndex >= 0)
{
    if (importIndex + 1 >= args.Length || !File.Exists(args[importIndex + 1])) { Console.WriteLine("Usage: Daxon.TrayHost --import-contacts <file.vcf> [--country 91]"); return; }
    var cIndex = Array.IndexOf(args, "--country");
    var (added, skipped) = Daxon.Platform.Windows.Apps.ContactStore.ImportVcf(args[importIndex + 1], cIndex >= 0 && cIndex + 1 < args.Length ? args[cIndex + 1] : "91");
    Console.WriteLine($"Imported {added} contacts ({skipped} skipped: already saved or no usable number) into {Daxon.Platform.Windows.Apps.ContactStore.FilePath}");
    return;
}
var sayIndex = Array.IndexOf(args, "--say");
string? typed = sayIndex >= 0 && sayIndex + 1 < args.Length ? args[sayIndex + 1] : null;

// Settings live in %APPDATA%\Daxon\settings.json (edited by Daxon.Settings.exe) and are re-read whenever the file changes.
using var settingsStore = SettingsStore.OpenAndWatch();
DaxonSettings Cfg() => settingsStore.Current;
INotch notch = NullNotch.Instance; // the real notch is created in push-to-talk mode below
bool paused = false;

// Voice confirmation: a command that needs a yes/no registers a pending answer; the next utterance (or a Y/N key) resolves it.
var pendingLock = new object();
TaskCompletionSource<bool>? pendingAnswer = null;
bool pendingSticky = false;           // a question that survives noise: empty or unrelated speech is ignored, not treated as "no"
bool pendingCorrectable = false;      // "no, Julian Glass" names the right contact instead of just declining
string? pendingCorrection = null;
TaskCompletionSource<string>? pendingDictation = null; // the next utterance is message text, not a command
LowLevelHotkeyHook? answerHook = null; // set once the keyboard hook exists; lets Y / N answer from any app
var commandGate = new SemaphoreSlim(1, 1); // one command at a time, so a question and the next utterance cannot collide
var usage = UsageStore.Load();

var loadTimer = Stopwatch.StartNew();
var catalog = AppCatalog.LoadCached();
var processMap = ProcessMap.Load();
if (catalog.HasCache)
{
    Console.WriteLine($"Loaded {catalog.Apps.Count} apps from cache in {loadTimer.ElapsedMilliseconds} ms (refreshing in background).");
    _ = catalog.RefreshAsync();
}
else
{
    await catalog.RefreshAsync();
    Console.WriteLine($"Indexed {catalog.Apps.Count} apps in {loadTimer.ElapsedMilliseconds} ms (cached for next time).");
}
IReadOnlyList<AppEntry> Running() => RunningApps.Snapshot(processMap, catalog.Apps);
IReadOnlyList<AppEntry> RunningAll() => RunningApps.Snapshot(processMap, catalog.Apps, includeBackground: true);

async Task HandleAsync(string transcript)
{
    switch (IntentParser.Parse(transcript))
    {
        case WebSearchIntent search:
            if (!Cfg().Commands.ChromeSearch) { Blocked("Chrome search"); break; }
            Console.WriteLine($"  -> Search Chrome for \"{search.Query}\"");
            notch.Show(NotchKind.Working, "Searching Chrome", search.Query);
            if (!dry) ChromeSearch.Search(search.Query);
            notch.Show(NotchKind.Success, "Searched Chrome", search.Query);
            break;

        case WhatsAppMessageIntent msg:
            if (!Cfg().Commands.WhatsApp) { Blocked("WhatsApp"); break; }
            await WhatsAppAsync(msg.Contact, msg.Text, openOnly: false);
            break;

        case WhatsAppChatIntent chat:
            if (!Cfg().Commands.WhatsApp) { Blocked("WhatsApp"); break; }
            await WhatsAppAsync(chat.Contact, null, openOnly: true);
            break;

        case WhatsAppSearchIntent find:
            if (!Cfg().Commands.WhatsApp) { Blocked("WhatsApp"); break; }
            Console.WriteLine($"  -> Search WhatsApp for \"{find.Query}\"");
            notch.Show(NotchKind.Working, "Searching WhatsApp", find.Query);
            var whatsApp = AppMatcher.Rank("whatsapp", catalog.Apps).FirstOrDefault(m => m.Score >= CommandInterpreter.ExecuteThreshold)?.App;
            if (whatsApp is null)
            {
                Console.WriteLine("  WhatsApp is not installed.");
                notch.Show(NotchKind.Error, "WhatsApp not found", "It does not seem to be installed");
            }
            else if (!dry && !await WhatsAppBridge.SearchAsync(whatsApp, find.Query))
            {
                Console.WriteLine("  WhatsApp did not come to the front, so nothing was typed.");
                notch.Show(NotchKind.Warning, "Nothing typed", "WhatsApp did not come to the front");
            }
            else notch.Show(NotchKind.Success, "Searched WhatsApp", find.Query);
            break;

        case WhatsAppCallIntent call:
            if (!Cfg().Commands.WhatsApp) { Blocked("WhatsApp"); break; }
            await CallWhatsAppAsync(call.Contact, call.Video);
            break;

        case WhatsAppComposeIntent compose:
            if (!Cfg().Commands.WhatsApp) { Blocked("WhatsApp"); break; }
            await ComposeWhatsAppAsync(compose.Contact, mustBeContact: false);
            break;

        case WhatsAppLooseIntent loose:
            if (!Cfg().Commands.WhatsApp) { Blocked("WhatsApp"); break; }
            if (ContactResolver.SplitLeading(loose.Words, ContactStore.Load()) is { } split)
            {
                if (split.Body is null) await ComposeWhatsAppAsync(split.Name, mustBeContact: true);
                else await WhatsAppAsync(split.Name, split.Body, openOnly: false);
            }
            else
            {
                Console.WriteLine($"  -> NotFound: no contact sounds like \"{loose.Words}\"");
                notch.Show(NotchKind.Error, "No such contact", NotchPolicy.TailForDisplay(loose.Words, 40));
            }
            break;

        case WhatsAppGroupIntent grp:
            if (!Cfg().Commands.WhatsApp) { Blocked("WhatsApp"); break; }
            await WhatsAppByNameAsync(grp.Group, grp.Text);
            break;

        case SystemSettingsIntent sys:
            await ExecuteSettingsAsync(sys.Target, sys.Close);
            break;

        case AppIntent:
            await HandleAppAsync(transcript);
            break;

        default:
            var shown = transcript.Trim();
            Console.WriteLine($"  -> NotUnderstood: that was not a command I know{(shown.Length <= 60 ? $" (\"{shown}\")" : "")}.");
            notch.Show(NotchKind.Warning, shown.Length == 0 ? "Didn't catch that" : "Not a command I know", NotchPolicy.TailForDisplay(shown, 40));
            break;
    }
}

/// <summary>A command the user switched off in Settings: say so instead of silently doing nothing.</summary>
void Blocked(string what)
{
    Console.WriteLine($"  {what} is turned off in Settings.");
    notch.Show(NotchKind.Warning, $"{what} is off", "Turn it on in Settings");
}

bool Allowed(CommandVerb verb) => verb switch
{
    CommandVerb.Open => Cfg().Commands.OpenApps,
    CommandVerb.ForceClose => Cfg().Commands.ForceClose,
    _ => Cfg().Commands.CloseApps,
};

/// <summary>Opens a chat found by name in WhatsApp's own search (groups, or people with no saved number); a message is only typed, never sent.</summary>
async Task WhatsAppByNameAsync(string name, string? text)
{
    Console.WriteLine(text is null ? $"  -> Open WhatsApp chat \"{name}\" (by search)" : $"  -> WhatsApp \"{name}\" (by search): \"{text}\"");
    notch.Show(NotchKind.Working, "WhatsApp", $"Opening {name}");
    var waApp = AppMatcher.Rank("whatsapp", catalog.Apps).FirstOrDefault(m => m.Score >= CommandInterpreter.ExecuteThreshold)?.App;
    if (waApp is null)
    {
        Console.WriteLine("  WhatsApp is not installed.");
        notch.Show(NotchKind.Error, "WhatsApp not found", "It does not seem to be installed");
    }
    else if (!dry && !await WhatsAppBridge.OpenByNameAsync(waApp, name, text))
    {
        Console.WriteLine("  WhatsApp did not come to the front, so nothing was typed.");
        notch.Show(NotchKind.Warning, "Nothing typed", "WhatsApp did not come to the front");
    }
    else if (text is null) notch.Show(NotchKind.Success, "Chat opened", name);
    else if (!dry) await ConfirmAndSendAsync(waApp, name, text);
}

/// <summary>The message is already in WhatsApp's box. Ask, and press Enter there only on a yes.</summary>
async Task ConfirmAndSendAsync(AppEntry whatsApp, string who, string text)
{
    Console.WriteLine($"  Message is typed in WhatsApp: \"{text}\"");
    if (!await AskAsync($"send this message to {who}?", sticky: true))
    {
        Console.WriteLine("  Not sent. The message is still in the box.");
        notch.Show(NotchKind.Idle);
        return;
    }
    if (await WhatsAppBridge.SendDraftAsync(whatsApp))
    {
        Console.WriteLine("  Sent.");
        notch.Show(NotchKind.Success, "Sent", $"to {who}");
    }
    else
    {
        Console.WriteLine("  WhatsApp did not come to the front, so nothing was sent.");
        notch.Show(NotchKind.Warning, "Not sent", "WhatsApp did not come to the front");
    }
}

async Task WhatsAppAsync(string contactName, string? text, bool openOnly)
{
    var contacts = ContactStore.Load();
    var resolved = contacts.Count == 0 ? null : ContactResolver.Resolve(contactName, contacts);
    if (resolved is null || resolved.Kind == ContactResolution.NotFound)
    {
        // Not a saved contact: it may be a group or someone never imported, so let WhatsApp's own search find it.
        await WhatsAppByNameAsync(contactName, text);
        return;
    }

    var contact = await ConfirmContactAsync(resolved, contacts);
    if (contact is null) return;

    Console.WriteLine(openOnly
        ? $"  -> Open WhatsApp chat with {contact.DisplayName}"
        : $"  -> WhatsApp {contact.DisplayName}: \"{text}\"");
    notch.Show(NotchKind.Working, "WhatsApp", openOnly ? $"Opening chat with {contact.DisplayName}" : $"Message to {contact.DisplayName}");
    if (dry) return;

    WhatsAppBridge.OpenChat(contact.Id, openOnly ? null : text);
    if (openOnly) { notch.Show(NotchKind.Success, "Chat opened", contact.DisplayName); return; }

    var whatsApp = AppMatcher.Rank("whatsapp", catalog.Apps).FirstOrDefault(m => m.Score >= CommandInterpreter.ExecuteThreshold)?.App;
    if (whatsApp is null) { notch.Show(NotchKind.Success, "Message ready", $"to {contact.DisplayName} · press Enter to send"); return; }
    await Task.Delay(1500); // let WhatsApp open the chat and show the draft
    await ConfirmAndSendAsync(whatsApp, contact.DisplayName, text!);
}

/// <summary>Opens or closes a Windows settings page or tool. Closing asks for administrator rights if the tool needs them.</summary>
async Task ExecuteSettingsAsync(SettingsTarget target, bool close)
{
    if (!Cfg().Commands.SystemSettings) { Blocked("Windows settings"); return; }
    Console.WriteLine($"  -> {(close ? "Close" : "Open")} {target.Name}");
    notch.Show(NotchKind.Working, close ? "Closing" : "Opening", target.Name);
    if (dry) return;
    if (!close) { SettingsLauncher.Open(target); notch.Show(NotchKind.Success, "Opened", target.Name); return; }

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
    var result = CommandInterpreter.Interpret(transcript, catalog.Apps, RunningAll, PriorOrNull(), Cfg().Commands.SystemSettings ? catalog.ApplyLearned(SystemSettings.Entries) : null);
    if (result is { Kind: InterpretationKind.NotFound, Verb: CommandVerb.Open })
    {
        await catalog.RefreshAsync(); // the app may have been installed since the cache was built
        result = CommandInterpreter.Interpret(transcript, catalog.Apps, RunningAll, PriorOrNull(), Cfg().Commands.SystemSettings ? catalog.ApplyLearned(SystemSettings.Entries) : null);
    }

    Console.WriteLine($"  -> {result.Kind}: {result.Message}");
    if (result.Kind is InterpretationKind.Execute or InterpretationKind.Confirm && !Allowed(result.Verb))
    {
        Blocked(result.Verb switch { CommandVerb.Open => "Opening apps", CommandVerb.ForceClose => "Force close", _ => "Closing apps" });
        return;
    }
    switch (result.Kind)
    {
        case InterpretationKind.NotFound:
            notch.Show(NotchKind.Error, "Not found", NotchPolicy.TailForDisplay(result.Message, 44));
            break;
        case InterpretationKind.NotUnderstood:
            notch.Show(NotchKind.Warning, "Didn't catch that", NotchPolicy.TailForDisplay(transcript, 40));
            break;
        case InterpretationKind.Execute:
            await ExecuteAsync(result.Verb, result.Apps);
            break;
        case InterpretationKind.Confirm:
            foreach (var candidate in result.Apps)
            {
                if (!await AskAsync($"{result.Verb} \"{candidate.DisplayName}\"?")) continue;
                // Learn what the user calls it, but only after the same confirmation happens twice (one odd mishearing must not stick).
                var spokenTarget = CommandParser.Parse(transcript)?.Target ?? CommandParser.GuessVerbs(transcript).FirstOrDefault().Command?.Target;
                if (Cfg().Commands.LearnNicknames && spokenTarget is { } spoken && AliasPolicy.IsLearnable(spoken))
                {
                    Console.WriteLine(catalog.Learn(spoken, candidate.DisplayName)
                        ? $"  (learned: \"{spoken}\" means {candidate.DisplayName})"
                        : $"  (noted: if \"{spoken}\" means {candidate.DisplayName} again, I will remember it)");
                }
                await ExecuteAsync(result.Verb, [candidate]);
                break;
            }
            break;
    }
}

async Task ExecuteAsync(CommandVerb verb, IReadOnlyList<AppEntry> apps)
{
    if (dry) { Console.WriteLine($"  (dry run) would {verb}: {string.Join(", ", apps.Select(a => a.DisplayName))}"); return; }
    foreach (var app in apps)
    {
        if (SystemSettings.FromEntry(app) is { } tool) { await ExecuteSettingsAsync(tool, verb != CommandVerb.Open); continue; }
        if (Cfg().Privacy.RememberUsage) usage.Record(app.DisplayName); // remembered as a hint for which app a mishearing probably meant
        switch (verb)
        {
            case CommandVerb.Open:
            {
                notch.Show(NotchKind.Working, "Opening", app.DisplayName);
                // Already open? Bring it to the front instead of starting a second copy.
                var alreadyOpen = Running().FirstOrDefault(r => r.DisplayName.Equals(app.DisplayName, StringComparison.OrdinalIgnoreCase));
                if (alreadyOpen is not null && WindowFocuser.Focus(alreadyOpen))
                {
                    Console.WriteLine($"  {app.DisplayName} is already open; brought it to the front");
                    notch.Show(NotchKind.Success, "Switched to", app.DisplayName);
                    break;
                }

                var tracker = AppTracker.Begin(app);
                AppLauncher.Launch(app);

                // Report success only once a window really appears.
                bool shown = false;
                for (int i = 0; i < 12 && !shown; i++)
                {
                    await Task.Delay(500);
                    shown = Running().Any(r => r.DisplayName.Equals(app.DisplayName, StringComparison.OrdinalIgnoreCase));
                }
                Console.WriteLine(shown ? $"  opened {app.DisplayName}" : $"  launched {app.DisplayName}, but no window has appeared yet");
                if (shown) notch.Show(NotchKind.Success, "Opened", app.DisplayName);
                else notch.Show(NotchKind.Warning, "Launched", $"{app.DisplayName} · no window yet");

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
                    else if (await AskAsync($"{app.DisplayName} still has {alive} background process(es). Force end them?"))
                    {
                        WindowCloser.ForceKill(app.Id);
                        Console.WriteLine($"  force ended {app.DisplayName}");
                        notch.Show(NotchKind.Success, "Force ended", app.DisplayName);
                    }
                }
                else
                {
                    Console.WriteLine($"  closed {app.DisplayName}");
                    notch.Show(NotchKind.Success, verb == CommandVerb.Quit ? "Quit" : "Closed", app.DisplayName);
                }
                break;
            }
            case CommandVerb.ForceClose:
                if (await AskAsync($"force close {app.DisplayName}? Unsaved work will be lost."))
                {
                    notch.Show(NotchKind.Working, "Force closing", app.DisplayName);
                    var killed = WindowCloser.ForceKill(app.Id);
                    Console.WriteLine(killed
                        ? $"  force closed {app.DisplayName}"
                        : $"  {app.DisplayName} is a Store app and cannot be force closed from here. Close it yourself or use Task Manager.");
                    if (killed) notch.Show(NotchKind.Success, "Force closed", app.DisplayName);
                    else notch.Show(NotchKind.Warning, "Can't force close", $"{app.DisplayName} is a Store app · use Task Manager");
                }
                break;
        }
    }
}

/// <summary>An app refused to be closed because it runs as administrator: ask, then close it through a one-shot elevated copy of Daxon.</summary>
async Task CloseAsAdministratorAsync(string name, params string[] helperArgs)
{
    if (!await AskAsync($"{name} runs as administrator. Close it as administrator? Windows will ask you to approve.")) return;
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

/// <summary>Asks a yes/no question. Answer by voice ("yes", "no"), or press Y / N (Esc = no). No answer in 20 s counts as no.</summary>
async Task<bool> AskAsync(string question, bool sticky = false, bool correctable = false)
{
    if (typed is not null || Console.IsInputRedirected)
    {
        if (Console.IsInputRedirected) { Console.WriteLine($"  ? {question} (no console, assuming no)"); return false; }
        Console.Write($"  ? {question} [y/n] ");
        var k = Console.ReadKey(intercept: true).Key;
        Console.WriteLine(k == ConsoleKey.Y ? "y" : "n");
        return k == ConsoleKey.Y;
    }

    var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    lock (pendingLock) { pendingAnswer?.TrySetResult(false); pendingAnswer = answer; pendingSticky = sticky; pendingCorrectable = correctable; pendingCorrection = null; }
    Console.WriteLine($"  ? {question}  Say yes or no (or press Y / N)");
    notch.Show(NotchKind.Question, char.ToUpperInvariant(question[0]) + question[1..], Cfg().Commands.VoiceAnswers ? "Say yes or no, or press Y / N" : "Press Y or N");

    answerHook?.CaptureAnswers(yes => answer.TrySetResult(yes));
    _ = Task.Run(async () =>
    {
        while (!answer.Task.IsCompleted)
        {
            try
            {
                if (Console.KeyAvailable)
                {
                    var key = Console.ReadKey(intercept: true).Key;
                    if (key == ConsoleKey.Y) answer.TrySetResult(true);
                    else if (key is ConsoleKey.N or ConsoleKey.Escape) answer.TrySetResult(false);
                }
            }
            catch (InvalidOperationException) { return; }
            await Task.Delay(40);
        }
    });

    var finished = await Task.WhenAny(answer.Task, Task.Delay(TimeSpan.FromSeconds(sticky ? Math.Max(45, Cfg().Commands.AnswerTimeoutSeconds) : Cfg().Commands.AnswerTimeoutSeconds)));
    bool yes = finished == answer.Task && answer.Task.Result;
    answer.TrySetResult(false); // timed out or answered: stop the key reader
    answerHook?.CaptureAnswers(null);
    lock (pendingLock) { if (pendingAnswer == answer) { pendingAnswer = null; pendingSticky = false; pendingCorrectable = false; } }
    if (finished != answer.Task)
    {
        Console.WriteLine("  (no answer, cancelled)");
        notch.Show(NotchKind.Warning, "No answer", "Cancelled");
    }
    else if (!yes) notch.Show(NotchKind.Idle);
    return yes;
}

/// <summary>If a question is waiting and the utterance is a yes/no, answer it. A different command cancels the question.</summary>
bool HandledAsDictation(string text)
{
    TaskCompletionSource<string>? waiting;
    lock (pendingLock) waiting = pendingDictation;
    return waiting is not null && waiting.TrySetResult(text);
}

/// <summary>Asks what to say and takes the next utterance verbatim. Null if the user cancels, says nothing twice, or does not answer in time.</summary>
async Task<string?> ListenForMessageAsync(string who)
{
    for (int attempt = 0; attempt < 2; attempt++)
    {
        var said = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (pendingLock) pendingDictation = said;
        Console.WriteLine($"  ? What should the message to {who} say?  Hold the hotkey and speak (say \"cancel\" to stop)");
        notch.Show(NotchKind.Question, $"Message to {who}", "Hold Ctrl+Win and say your message");
        var finished = await Task.WhenAny(said.Task, Task.Delay(TimeSpan.FromSeconds(Math.Max(30, Cfg().Commands.AnswerTimeoutSeconds))));
        lock (pendingLock) { if (pendingDictation == said) pendingDictation = null; }
        if (finished != said.Task)
        {
            Console.WriteLine("  (no message, cancelled)");
            notch.Show(NotchKind.Warning, "No message", "Cancelled");
            return null;
        }
        var text = said.Task.Result.Trim();
        if (text.Length == 0) continue; // nothing heard: ask once more
        if (ConfirmationParser.Parse(text) == Answer.No)
        {
            Console.WriteLine("  Cancelled.");
            notch.Show(NotchKind.Idle);
            return null;
        }
        return MessageText.Clean(text);
    }
    notch.Show(NotchKind.Warning, "Didn't catch that", "Message cancelled");
    return null;
}

/// <summary>Found: the contact. Ambiguous: ask, and accept "no, Julian Glass" as a correction. Null when declined, unknown or unanswered.</summary>
async Task<AppEntry?> ConfirmContactAsync(ContactResult resolved, IReadOnlyList<AppEntry> contacts)
{
    for (int attempt = 0; attempt < 3; attempt++)
    {
        if (resolved.Kind == ContactResolution.Found) return resolved.Contact;
        if (resolved.Kind != ContactResolution.Ambiguous) return null;
        if (await AskAsync($"use contact \"{resolved.Contact!.DisplayName}\"?", sticky: true, correctable: true)) return resolved.Contact;
        string? correction; lock (pendingLock) { correction = pendingCorrection; pendingCorrection = null; }
        if (correction is null) return null;
        Console.WriteLine($"  -> Looking for \"{correction}\" instead");
        resolved = ContactResolver.Resolve(correction, contacts);
        if (resolved.Kind == ContactResolution.NotFound)
        {
            notch.Show(NotchKind.Error, "No such contact", NotchPolicy.TailForDisplay(correction, 40));
            return null;
        }
    }
    return null;
}

/// <summary>"Call X": open the chat, ask, and ring only on a yes. Calls need a saved number, so groups and unknown names are refused.</summary>
async Task CallWhatsAppAsync(string spokenName, bool video)
{
    var kind = video ? "video call" : "call";
    var contacts = ContactStore.Load();
    var resolved = contacts.Count == 0 ? null : ContactResolver.Resolve(spokenName, contacts);
    if (resolved is null || resolved.Kind == ContactResolution.NotFound)
    {
        Console.WriteLine($"  -> NotFound: no saved contact sounds like \"{spokenName}\" (calls need a number in contacts.json)");
        notch.Show(NotchKind.Error, "No such contact", NotchPolicy.TailForDisplay(spokenName, 40));
        return;
    }
    var contact = await ConfirmContactAsync(resolved, contacts);
    if (contact is null) return;

    if (!dry && !WhatsAppBridge.CallsGoToWhatsApp(video))
    {
        Console.WriteLine($"  Windows is not set to open WhatsApp for {kind}s, so nothing was started.");
        notch.Show(NotchKind.Error, "Can't start the call", "Windows does not send calls to WhatsApp");
        return;
    }

    Console.WriteLine($"  -> WhatsApp {kind} to {contact.DisplayName}");
    notch.Show(NotchKind.Working, "WhatsApp", $"Opening {contact.DisplayName}");
    if (dry) return;
    WhatsAppBridge.OpenChat(contact.Id); // so you can see who you are about to ring
    await Task.Delay(1200);

    if (!await AskAsync($"{kind} {contact.DisplayName} on WhatsApp?", sticky: true))
    {
        Console.WriteLine("  Call cancelled.");
        notch.Show(NotchKind.Idle);
        return;
    }
    if (WhatsAppBridge.StartCall(contact.Id, video))
    {
        Console.WriteLine($"  Calling {contact.DisplayName}.");
        notch.Show(NotchKind.Success, video ? "Video calling" : "Calling", contact.DisplayName);
    }
    else notch.Show(NotchKind.Error, "Can't start the call", "Windows does not send calls to WhatsApp");
}

/// <summary>"Send a message to X": open the chat, listen for the words, put them in the box, ask, then send.</summary>
async Task ComposeWhatsAppAsync(string spokenName, bool mustBeContact)
{
    var contacts = ContactStore.Load();
    var resolved = contacts.Count == 0 ? null : ContactResolver.Resolve(spokenName, contacts);
    AppEntry? contact = null;
    if (resolved is not null && resolved.Kind != ContactResolution.NotFound)
    {
        contact = await ConfirmContactAsync(resolved, contacts);
        if (contact is null) return; // declined, corrected to nobody, or no answer
    }
    if (contact is null && mustBeContact)
    {
        Console.WriteLine($"  -> NotFound: no contact sounds like \"{spokenName}\"");
        notch.Show(NotchKind.Error, "No such contact", NotchPolicy.TailForDisplay(spokenName, 40));
        return;
    }

    var searchName = System.Text.RegularExpressions.Regex.Replace(spokenName, @"^the\s+|\s+group$", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Trim();
    var who = contact?.DisplayName ?? searchName;
    var waApp = AppMatcher.Rank("whatsapp", catalog.Apps).FirstOrDefault(m => m.Score >= CommandInterpreter.ExecuteThreshold)?.App;
    if (waApp is null) { notch.Show(NotchKind.Error, "WhatsApp not found", "It does not seem to be installed"); return; }

    Console.WriteLine($"  -> Message {who} (open the chat, then listen)");
    notch.Show(NotchKind.Working, "WhatsApp", $"Opening {who}");
    if (dry) return;
    if (contact is not null) WhatsAppBridge.OpenChat(contact.Id);
    else if (!await WhatsAppBridge.OpenByNameAsync(waApp, searchName))
    {
        Console.WriteLine("  WhatsApp did not come to the front, so nothing was typed.");
        notch.Show(NotchKind.Warning, "Nothing typed", "WhatsApp did not come to the front");
        return;
    }

    var body = await ListenForMessageAsync(who);
    if (body is null) return;

    Console.WriteLine($"  -> WhatsApp {who}: \"{body}\"");
    notch.Show(NotchKind.Working, "WhatsApp", $"Message to {who}");
    if (contact is not null) { WhatsAppBridge.OpenChat(contact.Id, body); await Task.Delay(1500); }
    else if (!await WhatsAppBridge.TypeDraftAsync(waApp, body))
    {
        Console.WriteLine("  WhatsApp did not come to the front, so nothing was typed.");
        notch.Show(NotchKind.Warning, "Nothing typed", "WhatsApp did not come to the front");
        return;
    }
    await ConfirmAndSendAsync(waApp, who, body);
}

bool HandledAsAnswer(string text)
{
    TaskCompletionSource<bool>? waiting; bool sticky, correctable;
    lock (pendingLock) { waiting = pendingAnswer; sticky = pendingSticky; correctable = pendingCorrectable; }
    if (waiting is null) return false;
    if (!Cfg().Commands.VoiceAnswers) { waiting.TrySetResult(false); return false; } // keyboard-only: speech is a new command

    // Silence or a cough is not an answer and not a new command: keep the question open.
    if (string.IsNullOrWhiteSpace(text)) { Console.WriteLine("  (nothing heard, still waiting for your answer)"); return true; }

    switch (ConfirmationParser.Parse(text))
    {
        case Answer.Yes: waiting.TrySetResult(true); return true;
        case Answer.No: waiting.TrySetResult(false); return true;
    }
    if (correctable && ConfirmationParser.Correction(text) is { } name)
    {
        lock (pendingLock) pendingCorrection = name;
        waiting.TrySetResult(false);
        return true;
    }
    if (sticky)
    {
        // Something else was said (a misheard word, a side remark). Do not forget the question.
        Console.WriteLine($"  (still waiting: say yes or no, or press Y / N)");
        notch.Show(NotchKind.Question, "Still waiting", "Say yes or no, or press Y / N");
        return true;
    }
    waiting.TrySetResult(false); // something else was said: drop the question, run the new command
    return false;
}

async Task RunCommandAsync(string text)
{
    await commandGate.WaitAsync();
    try { await HandleAsync(text); }
    catch (Exception ex)
    {
        Console.WriteLine($"  error: {ex.Message}");
        notch.Show(NotchKind.Error, "Something went wrong", NotchPolicy.TailForDisplay(ex.Message, 44));
    }
    finally { commandGate.Release(); }
}

if (typed is not null)
{
    Console.WriteLine($"> \"{typed}\"");
    await HandleAsync(typed);
    return;
}

// Models installed from Settings live under %LOCALAPPDATA%\Daxon\models; a models folder next to Daxon or above it works too.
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

// Opt-in (DAXON_HOTWORDS=1; beam search in sherpa-onnx 2.0.1 reportedly drops short NeMo clips): bias recognition towards names you use. Beam search costs some punctuation
// quality and a long list changed ordinary words in testing, so it stays small: your most-used apps, apps Daxon learned or
// launched. Contacts are deliberately left out: a few hundred phone-book names would bias every command, and they are only
// looked up after "message / text / chat with ... on WhatsApp".
IReadOnlyList<string> HotwordPhrases() =>
    usage.Top(12)
        .Concat(processMap.Entries().Select(e => e.App))
        .Concat(LearnedAliases.Load().Targets())
        .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
bool settingsOpenedForModel = false;
bool useHotwords = Environment.GetEnvironmentVariable("DAXON_HOTWORDS") == "1" || Cfg().Speech.NameHotwords;
using var recognizer = new ParakeetRecognizer(() => FindModelDir(ResolveModelName() ?? "none"), idleUnload: TimeSpan.FromMinutes(Cfg().Speech.UnloadAfterMinutes),
    hotwordPhrases: useHotwords ? HotwordPhrases : null);
Console.WriteLine($"Speech model: {ResolveModelName() ?? "none installed (Settings > Speech)"}{(useHotwords ? " with name hotwords" : "")}");

// Between commands the loaded model is handed back to Windows (see WorkingSet), a few seconds after the last transcription.
// The next command pays about 35 ms to touch it again.
using var trimTimer = new Timer(_ => WorkingSet.Trim(), null, Timeout.Infinite, Timeout.Infinite);
void TrimSoon() => trimTimer.Change(TimeSpan.FromSeconds(3), Timeout.InfiniteTimeSpan);
void HoldTrim() => trimTimer.Change(Timeout.Infinite, Timeout.Infinite);

using var mic = new WaveInCapture();
using var hook = new LowLevelHotkeyHook();
hook.Start();
answerHook = hook;
// No warm start: the model loads when the hotkey first goes down (about a second, overlapping with speech), so Daxon
// costs no speech memory until it is used.
Console.WriteLine("Daxon: hold Ctrl+Win and speak; release to finish. Ctrl+C to quit.");

var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };

// The notch (top-centre status pill) and the tray icon. If they cannot start, Daxon still works from the console.
NotchWindow? window = null;
try
{
    window = new NotchWindow(Cfg);
    window.SettingsRequested += () =>
    {
        if (SettingsApp.Open() is { } error) { Console.WriteLine("  " + error); notch.Show(NotchKind.Error, "Settings unavailable", "Build Daxon.Settings first"); }
    };
    window.PauseToggled += isPaused =>
    {
        // Pause is the "Enabled" setting, so the tray and the settings page always agree.
        var updated = DaxonSettings.Parse(Cfg().ToJson());
        updated.General.Enabled = !isPaused;
        SettingsStore.Save(updated);
    };
    window.QuitRequested += () => cts.Cancel();
    settingsStore.Changed += cfg =>
    {
        paused = !cfg.General.Enabled;
        window.SetPaused(paused);
        window.Reconfigure();
    };
    paused = !Cfg().General.Enabled;
    window.SetPaused(paused);
    window.Start();
    notch = window;
    notch.Show(NotchKind.Success, "Daxon is ready", "Hold Ctrl+Win to talk");
}
catch (Exception ex)
{
    Console.WriteLine($"Notch unavailable ({ex.Message}); continuing without it.");
    window?.Dispose();
    window = null;
}
using var windowLifetime = window; // disposed when the loop ends
bool capturing = false;

// DAXON_DEBUG_WAV=1 keeps the last utterance in %TEMP%\daxon-last.wav; =corpus keeps every one (raw audio plus what Daxon heard)
// in %LOCALAPPDATA%\Daxon\corpus, for comparing recognition settings offline with tools/Daxon.Eval --variants.
// The same modes are in Settings → Privacy & data; they are read for every utterance so turning them off applies at once.
string? DebugAudioChoice() => Environment.GetEnvironmentVariable("DAXON_DEBUG_WAV")
    ?? Cfg().Privacy.DebugAudio switch { DebugAudioMode.Last => "1", DebugAudioMode.All => "corpus", _ => null };
// Software gain did not help in testing (the model normalises features itself and gain also lifts noise), so it is opt-in.
bool Boost() => Environment.GetEnvironmentVariable("DAXON_BOOST") == "1" || Cfg().Speech.BoostQuietAudio;
var recorded = new List<float>();
var recordedLock = new object();
float peak = 0;

mic.SamplesAvailable += samples =>
{
    lock (recordedLock)
    {
        recorded.AddRange(samples);
        foreach (var v in samples) peak = Math.Max(peak, Math.Abs(v));
    }
    double sum = 0;
    foreach (var v in samples) sum += v * v;
    notch.SetLevel(MathF.Min(1f, MathF.Sqrt((float)Math.Sqrt(sum / Math.Max(1, samples.Length))) * 2.4f)); // speech RMS is small; sqrt spreads it over 0..1
};

// Live preview: while the keys are held, re-read the latest speech every ~0.7 s and show it on one line.
CancellationTokenSource? previewCts = null;
Task previewTask = Task.CompletedTask;
bool previewShown = false;

async Task PreviewLoopAsync(CancellationToken ct)
{
    string last = "";
    try
    {
        while (!ct.IsCancellationRequested)
        {
            await Task.Delay(700, ct);
            float[] audio;
            lock (recordedLock)
            {
                int n = recorded.Count;
                if (n < 9600) continue;                 // under 0.6 s: nothing worth showing
                int take = Math.Min(n, 16000 * 8);      // latest 8 s keeps each preview fast
                audio = recorded.GetRange(n - take, take).ToArray();
            }
            if (Boost()) AudioGain.Normalize(audio);
            var text = await Task.Run(() => recognizer.TryPreview(audio), ct);
            if (string.IsNullOrEmpty(text) || text == last || ct.IsCancellationRequested) continue;
            last = text;
            notch.Show(NotchKind.Listening, "Listening", text);
            int width = 79;
            try { width = Console.WindowWidth - 1; } catch { }
            var tail = text.Length > width - 6 ? "…" + text[^(width - 7)..] : text;
            Console.Write("\r  … " + tail.PadRight(width - 6));
            previewShown = true;
        }
    }
    catch (OperationCanceledException) { }
}

async Task StopPreviewAsync()
{
    previewCts?.Cancel();
    await previewTask;
    previewCts?.Dispose();
    previewCts = null;
    if (previewShown) { Console.WriteLine(); previewShown = false; }
}

try
{
    await foreach (var signal in hook.Signals.ReadAllAsync(cts.Token))
    {
        switch (signal)
        {
            case ChordSignal.Started:
                if (paused || !Cfg().General.Enabled) break; // paused from the tray or switched off in Settings
                if (ResolveModelName() is null)
                {
                    // First run: there is nothing to listen with yet. Say so and open the page that installs one.
                    notch.Show(NotchKind.Error, "No speech model", "Install one in Settings > Speech");
                    if (!settingsOpenedForModel) { settingsOpenedForModel = true; SettingsApp.Open("Speech"); }
                    break;
                }
                capturing = true;
                lock (recordedLock) { recorded.Clear(); peak = 0; }
                HoldTrim();
                _ = recognizer.Prepare();
                mic.Start();
                Console.WriteLine("LISTENING");
                notch.Show(NotchKind.Listening, "Listening");
                if (Cfg().Speech.LivePreview)
                {
                    previewCts = new CancellationTokenSource();
                    previewTask = PreviewLoopAsync(previewCts.Token);
                }
                break;

            case ChordSignal.Released:
            {
                if (!capturing) break;
                capturing = false;
                var released = Stopwatch.GetTimestamp();
                notch.Show(NotchKind.Thinking, "Understanding");
                // Keep recording briefly after the keys come up so the end of the last word is not clipped.
                await Task.Delay(TimeSpan.FromMilliseconds(Cfg().General.ReleaseTailMs));
                mic.Stop();
                await StopPreviewAsync();
                float[] audio; float pk;
                lock (recordedLock) { audio = recorded.ToArray(); pk = peak; }
                if (audio.Length < 4000) { TrimSoon(); Console.WriteLine("  (too short, ignored)"); notch.Show(NotchKind.Idle); break; }

                var debugMode = DebugAudioChoice();
                var corpusDir = debugMode == "corpus" ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Daxon", "corpus") : null;
                if (corpusDir is not null) Directory.CreateDirectory(corpusDir);
                var wavPath = debugMode == "1" ? Path.Combine(Path.GetTempPath(), "daxon-last.wav") : null;
                var raw = corpusDir is null ? null : (float[])audio.Clone();
                var gain = Boost() ? AudioGain.Normalize(audio) : 1f;
                var text = await recognizer.TranscribeAsync(audio);
                TrimSoon();
                if (!string.IsNullOrWhiteSpace(text)) notch.Show(NotchKind.Thinking, "Understanding", NotchPolicy.TailForDisplay(text, 40));
                if (raw is not null)
                {
                    var stem = Path.Combine(corpusDir!, DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
                    WriteWav(stem + ".wav", new List<float>(raw));
                    File.WriteAllText(stem + ".txt", text);
                }
                Console.WriteLine($"> \"{text}\"");
                Console.WriteLine($"  {audio.Length / 16000.0:F1} s of audio, transcribed {Stopwatch.GetElapsedTime(released).TotalMilliseconds:F0} ms after release; mic peak {Db(pk):F0} dBFS{(gain > 1 ? $", boosted {Db(gain):F0} dB" : "")}");
                if (wavPath is not null) WriteWav(wavPath, new List<float>(audio));
                if (!HandledAsDictation(text) && !HandledAsAnswer(text)) _ = RunCommandAsync(text);
                break;
            }

            case ChordSignal.Aborted:
                if (!capturing) break;
                capturing = false;
                mic.Stop();
                await StopPreviewAsync();
                TrimSoon();
                Console.WriteLine("ABORTED (another key pressed)");
                notch.Show(NotchKind.Idle);
                break;
        }
    }
}
catch (OperationCanceledException) { }
