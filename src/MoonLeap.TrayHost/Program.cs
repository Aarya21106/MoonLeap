using System.Diagnostics;
using System.Threading.Channels;
using MoonLeap.Core.Apps;
using MoonLeap.Core.Audio;
using MoonLeap.Core.Input;
using MoonLeap.Core.Models;
using MoonLeap.Core.Nlu;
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

// Usage: MoonLeap.TrayHost                      push-to-talk (Ctrl+Win)
//        MoonLeap.TrayHost --say "open chrome"  run a typed command; add --dry to only show what would happen
//        MoonLeap.TrayHost --import-contacts contacts.vcf [--country 91]  add phone contacts for WhatsApp
ParentConsole.Attach(); // before any Console.WriteLine: the host has no console window of its own
var dry = args.Contains("--dry");
if (await ElevatedHelper.RunIfHelperAsync(args) is { } helperExit) { Environment.Exit(helperExit); return; } // the one-shot administrator copy
if (args.Contains("--explorer")) // what File Explorer reports for the folder in front and the selection (read only)
{
    foreach (var line in FileCommands.Describe()) Console.WriteLine(line);
    return;
}
if (args.Contains("--list-running"))
{
    foreach (var a in RunningApps.Snapshot(ProcessMap.Load(), AppCatalog.LoadCached().Apps, includeBackground: true)) Console.WriteLine($"{a.Id,-24} {a.DisplayName}");
    return;
}
var importIndex = Array.IndexOf(args, "--import-contacts");
if (importIndex >= 0)
{
    if (importIndex + 1 >= args.Length || !File.Exists(args[importIndex + 1])) { Console.WriteLine("Usage: MoonLeap.TrayHost --import-contacts <file.vcf> [--country 91]"); return; }
    var cIndex = Array.IndexOf(args, "--country");
    var (added, skipped) = MoonLeap.Platform.Windows.Apps.ContactStore.ImportVcf(args[importIndex + 1], cIndex >= 0 && cIndex + 1 < args.Length ? args[cIndex + 1] : "91");
    Console.WriteLine($"Imported {added} contacts ({skipped} skipped: already saved or no usable number) into {MoonLeap.Platform.Windows.Apps.ContactStore.FilePath}");
    return;
}
var sayIndex = Array.IndexOf(args, "--say");
string? typed = sayIndex >= 0 && sayIndex + 1 < args.Length ? args[sayIndex + 1] : null;

// One push-to-talk host per user: a second copy would install a second Ctrl+Win hook. Starting MoonLeap again (the Start menu
// shortcut, a sign-in launch) opens the settings window instead. Typed commands (--say) and the other flags skip this.
Mutex? singleInstance = null;
if (typed is null)
{
    singleInstance = new Mutex(true, @"Local\MoonLeap.TrayHost.SingleInstance", out var firstInstance);
    if (!firstInstance)
    {
        singleInstance.Dispose();
        SettingsApp.Open();
        return;
    }
}
using var singleInstanceLease = singleInstance; // held until the host exits

// Settings live in %APPDATA%\MoonLeap\settings.json (edited by MoonLeap.Settings.exe) and are re-read whenever the file changes.
using var settingsStore = SettingsStore.OpenAndWatch();
MoonLeapSettings Cfg() => settingsStore.Current;
var notch = new NotchDirector(); // the real notch is attached in push-to-talk mode below
bool paused = false;

// Voice confirmation: a command that needs a yes/no registers a pending answer; the next utterance (or a Y/N key) resolves it.
var pendingLock = new object();
TaskCompletionSource<bool>? pendingAnswer = null;
bool pendingSticky = false;           // a question that survives noise: empty or unrelated speech is ignored, not treated as "no"
bool pendingCorrectable = false;      // "no, Julian Glass" names the right contact instead of just declining
string? pendingCorrection = null;
bool questionSuperseded = false;      // the last question ended because the user said a new command, which is not the same as "no"
TaskCompletionSource<string>? pendingDictation = null; // the next utterance is message text, not a command
LowLevelHotkeyHook? answerHook = null; // set once the keyboard hook exists; lets Y / N answer from any app
PushToTalkRecorder? recorder = null;   // set once the microphone exists
// Commands run one at a time, in the order they were spoken, so a question and the next utterance cannot collide.
var commands = Channel.CreateUnbounded<string>(new UnboundedChannelOptions { SingleReader = true });
int commandsInFlight = 0;              // running plus waiting
int voiceInFlight = 0;                 // presses being recorded, plus recordings not yet turned into text and routed
bool OthersWaiting() => Volatile.Read(ref commandsInFlight) > 1;
// Nothing being recorded, read or run: whatever the notch shows now is final, so it must not be a spinner.
void SettleIfIdle() { if (Volatile.Read(ref commandsInFlight) == 0 && Volatile.Read(ref voiceInFlight) == 0) notch.Settle(); }
var usage = UsageStore.Load();
// Contacts get the same two kinds of memory as apps: who is messaged most (a hint when two names sound alike) and how the user's own pronunciation of a
// name has been heard before ("3N Class" meant Priyan Class), so a phone book full of "... Class" stops being asked about every time.
var roamingDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MoonLeap");
var contactUsage = UsageStore.Load(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MoonLeap", "contact-usage.json"));
var contactAliases = LearnedAliases.Load(Path.Combine(roamingDir, "learned-contact-aliases.json"), Path.Combine(roamingDir, "learned-contact-pending.json"));
IReadOnlyList<AppEntry> LoadContacts() => contactAliases.Apply(ContactStore.Load());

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
// Older versions attributed processes to apps by timing alone, so a window the user opened during a launch could end up
// recorded against the wrong app. Drop what other apps own once; the right processes are learned again on the next launch.
if (processMap.IsLegacy)
{
    var wrong = processMap.Migrate((app, process) => AppTracker.OwnedByOthers(new AppEntry(app, app), catalog.Apps).Contains(process));
    foreach (var (app, process) in wrong) Console.WriteLine($"  (process map: {process} is not part of {app}; removed)");
}
IReadOnlyList<AppEntry> Running() => RunningApps.Snapshot(processMap, catalog.Apps);
IReadOnlyList<AppEntry> RunningAll() => RunningApps.Snapshot(processMap, catalog.Apps, includeBackground: true);

// Words typed into the open WhatsApp chat (not sent). Saying "send" within two minutes, with WhatsApp still in front, presses Enter.
DateTime chatDraftAt = DateTime.MinValue;
bool ChatDraftPending() => DateTime.UtcNow - chatDraftAt < TimeSpan.FromMinutes(2) && WhatsAppBridge.IsFocused;

// After a bare "search WhatsApp" the next short utterance is a name for the search box. The recogniser has never heard these names
// (they are not boosted, on purpose), so the words are matched against the saved contacts by sound and the contact's own spelling is typed.
DateTime nameSearchAt = DateTime.MinValue;
bool NameSearchPending() => DateTime.UtcNow - nameSearchAt < TimeSpan.FromSeconds(30) && WhatsAppBridge.IsFocused;

async Task<bool> TryTypeSearchNameAsync(string transcript)
{
    var spoken = transcript.Trim().TrimEnd('.', ',', '!', '?', ' ');
    int words = spoken.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
    if (words is < 1 or > 5 || CommandParser.Parse(transcript) is not null) return false;
    if (IntentParser.Parse(transcript) is not (null or WhatsAppLooseIntent)) return false;

    var contacts = LoadContacts();
    var resolved = contacts.Count == 0 ? null : ContactResolver.Resolve(spoken, contacts, contactUsage.Prior);
    var text = resolved is { Kind: not ContactResolution.NotFound, Contact: { } best } ? ContactResolver.SearchText(best.DisplayName) : spoken;
    if (text.Length == 0) text = spoken;
    Console.WriteLine(text == spoken ? $"  -> type in WhatsApp search: \"{text}\"" : $"  -> type in WhatsApp search: \"{text}\" (heard \"{spoken}\")");
    if (dry) return true;
    await Task.Run(() => KeyboardInjector.TypeText(text));
    nameSearchAt = DateTime.MinValue;
    notch.Show(NotchKind.Success, "Searched WhatsApp", text);
    return true;
}

/// <summary>Plain speech while a WhatsApp chat is in front: type it into the message box. Returns false when this does not apply.</summary>
async Task<bool> TryTypeInChatAsync(string transcript)
{
    var commands = Cfg().Commands;
    if (!commands.TypeInWhatsAppChat || !commands.WhatsApp || !WhatsAppBridge.IsFocused) return false;
    var text = transcript.Trim();
    if (text.Length == 0) return false;
    Console.WriteLine($"  -> type in the open WhatsApp chat (not sent): \"{text}\"");
    if (dry) return true;
    // A second sentence continues the same draft; after a pause it starts fresh.
    var lead = ChatDraftPending() ? " " : "";
    await Task.Run(() => KeyboardInjector.TypeText(lead + text));
    chatDraftAt = DateTime.UtcNow;
    notch.Show(NotchKind.Success, "Typed in chat", NotchPolicy.TailForDisplay(text, 30) + " · say “send”");
    return true;
}

async Task HandleAsync(string transcript)
{
    if (ChatDictation.IsSendCommand(transcript) && Cfg().Commands.TypeInWhatsAppChat && ChatDraftPending())
    {
        Console.WriteLine("  -> send the typed message");
        if (!dry)
        {
            await Task.Run(KeyboardInjector.Enter);
            notch.Show(NotchKind.Success, "Sent");
        }
        chatDraftAt = DateTime.MinValue;
        return;
    }

    if (NameSearchPending() && await TryTypeSearchNameAsync(transcript)) return;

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
            else if (find.Query.Length == 0) { nameSearchAt = DateTime.UtcNow; notch.Show(NotchKind.Success, "WhatsApp search", "Say the name"); }
            else notch.Show(NotchKind.Success, "Searched WhatsApp", find.Query);
            break;

        case WhatsAppCallIntent call:
            if (!Cfg().Commands.WhatsApp) { Blocked("WhatsApp"); break; }
            await CallWhatsAppAsync(call.Contact, call.Video);
            break;

        case WhatsAppComposeIntent compose:
            if (!Cfg().Commands.WhatsApp) { Blocked("WhatsApp"); break; }
            // "Send a message to Julian Class hi from MoonLeap" has no "saying", so the parser takes everything as the name. If those words
            // are not themselves a contact, the leading ones that are one are the name and the rest is the message.
            if (ContactResolver.SplitNameAndMessage(compose.Contact, LoadContacts()) is { } composed)
                await WhatsAppAsync(composed.Name, composed.Body, openOnly: false);
            else
                await ComposeWhatsAppAsync(compose.Contact, mustBeContact: false);
            break;

        case WhatsAppLooseIntent loose:
            if (!Cfg().Commands.WhatsApp) { Blocked("WhatsApp"); break; }
            if (ContactResolver.SplitLeading(loose.Words, LoadContacts()) is { } split)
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

        case DesktopIntent desktop:
            await HandleDesktopAsync(desktop);
            break;

        case FilesIntent files:
            await HandleFilesAsync(files);
            break;

        case ShowDesktopIntent:
            if (!Allowed(CommandVerb.Minimize)) { Blocked("Window control"); break; }
            Console.WriteLine("  -> show desktop (toggle)");
            if (dry) break;
            await Task.Run(KeyboardInjector.WinD);
            notch.Show(NotchKind.Success, "Desktop", "Say it again to bring the windows back");
            break;

        case AppIntent:
            await HandleAppAsync(transcript);
            break;

        default:
            if (await TryTypeInChatAsync(transcript)) break;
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
    CommandVerb.Maximize or CommandVerb.Minimize or CommandVerb.FullScreen or CommandVerb.Restore or CommandVerb.Move or CommandVerb.Shrink => Cfg().Commands.WindowControl,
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
    var contacts = LoadContacts();
    var resolved = contacts.Count == 0 ? null : ContactResolver.Resolve(contactName, contacts, contactUsage.Prior);
    if (resolved is null || resolved.Kind == ContactResolution.NotFound)
    {
        // Not a saved contact: it may be a group or someone never imported, so let WhatsApp's own search find it.
        await WhatsAppByNameAsync(contactName, text);
        return;
    }

    var contact = await ConfirmContactAsync(resolved, contacts, contactName);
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
                    else if (await AskAsync($"{app.DisplayName} still has {alive} background process(es). Force end them?"))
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
                if (await AskAsync($"force close {app.DisplayName}? Unsaved work will be lost."))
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

string DescribeDesktop(DesktopTarget t) => t.Where switch
{
    DesktopWhere.New => "a new desktop",
    DesktopWhere.Next => "the next desktop",
    DesktopWhere.Previous => "the previous desktop",
    DesktopWhere.Current => "this desktop",
    _ => $"desktop {t.Number}",
};

/// <summary>New desktop, go to a desktop, and move or open an app on one. Opening an app that is already running moves its window instead of starting a second copy.</summary>
async Task HandleDesktopAsync(DesktopIntent intent)
{
    if (!Cfg().Commands.VirtualDesktops) { Blocked("Virtual desktops"); return; }
    var where = DescribeDesktop(intent.Target);
    Console.WriteLine($"  -> {intent.Action} {intent.App ?? (intent.Action == DesktopAction.Go ? "" : "this window")} {where}".Replace("  ", " "));
    if (VirtualDesktops.UnsupportedReason is { } unsupported)
    {
        Console.WriteLine($"  {unsupported}. Virtual desktop commands need Windows 11 22H2 or later.");
        notch.Show(NotchKind.Warning, "Desktops not supported", "Needs Windows 11 22H2 or later");
        return;
    }
    if (dry) return;

    if (intent.Action == DesktopAction.Close)
    {
        notch.Show(NotchKind.Working, "Closing desktop", where);
        ReportDesktop(await Task.Run(() => VirtualDesktops.Close(intent.Target)), intent.Target, null, closing: true);
        return;
    }

    if (intent.Action == DesktopAction.Go)
    {
        notch.Show(NotchKind.Working, intent.Target.Where == DesktopWhere.New ? "Creating desktop" : "Switching", where);
        ReportDesktop(await Task.Run(() => VirtualDesktops.Go(intent.Target)), intent.Target, null);
        return;
    }

    string name;
    List<nint> windows;
    if (intent.App is null)
    {
        if (AppWindows.Foreground() is not { } front) { notch.Show(NotchKind.Warning, "No window", "Nothing in front to move"); return; }
        name = "This window";
        windows = [front];
    }
    else if (intent.Action == DesktopAction.Move)
    {
        if (!Allowed(CommandVerb.Move)) { Blocked("Window control"); return; }
        if (await ResolveAppsAsync(new ParsedCommand(CommandVerb.Move, intent.App, false)) is not { } apps) return;
        name = apps[0].DisplayName;
        windows = apps.SelectMany(a => AppWindows.HandlesOf(a.Id)).ToList();
        if (windows.Count == 0) { notch.Show(NotchKind.Warning, "No window", $"{name} has no window to move"); return; }
    }
    else
    {
        if (!Allowed(CommandVerb.Open)) { Blocked("Opening apps"); return; }
        if (await ResolveAppsAsync(new ParsedCommand(CommandVerb.Open, intent.App, false)) is not { } apps) return;
        var app = apps[0];
        name = app.DisplayName;
        if (Cfg().Privacy.RememberUsage) usage.Record(app.DisplayName);
        windows = RunningOf(app) is { } existing ? AppWindows.HandlesOf(existing.Id) : [];
        if (windows.Count == 0)
        {
            notch.Show(NotchKind.Working, "Opening", name);
            var tracker = AppTracker.Begin(app, catalog.Apps);
            tracker.Launched(AppLauncher.Launch(app));
            // Nothing launches straight onto a desktop: wait for the window, then move it.
            for (int i = 0; i < 40 && windows.Count == 0 && !OthersWaiting(); i++)
            {
                await Task.Delay(400);
                if (RunningOf(app) is { } started) windows = AppWindows.HandlesOf(started.Id);
            }
            _ = tracker.CompleteAsync(processMap, TimeSpan.FromSeconds(20));
            if (windows.Count == 0) { notch.Show(NotchKind.Warning, "Launched", $"{name} · no window yet, not moved"); return; }
            await Task.Delay(300); // let the window finish appearing before the shell moves it
        }
    }

    notch.Show(NotchKind.Working, "Moving", $"{name} to {where}");
    ReportDesktop(await Task.Run(() => VirtualDesktops.Move(windows, intent.Target)), intent.Target, name);
}

string DescribePlace(FilePlace p)
{
    var place = p.Kind switch { PlaceKind.Here => "this folder", PlaceKind.Selection => "the selected item", PlaceKind.RecycleBin => "the Recycle Bin", PlaceKind.ThisPc => "This PC", PlaceKind.QuickAccess => "Quick access", PlaceKind.Profile => "your user folder", _ => p.Kind.ToString() };
    return p.Child is null ? place : $"“{p.Child}” in {place}";
}

/// <summary>Folders and files through the shell: open a place, a terminal or app in it, create a folder or file, copy a path. Nothing is deleted, renamed or moved.</summary>
async Task HandleFilesAsync(FilesIntent f)
{
    if (!Cfg().Commands.Files) { Blocked("File commands"); return; }
    var place = DescribePlace(f.Place);
    var toolName = f.Tool switch { FileTool.Terminal => "Terminal", FileTool.PowerShell => "PowerShell", FileTool.CommandPrompt => "Command Prompt", _ => f.App ?? "app" };
    Console.WriteLine(f.Action switch
    {
        FileAction.Open => $"  -> Open {place}",
        FileAction.OpenIn => $"  -> Open {place} in {toolName}",
        FileAction.Create => $"  -> Create {(f.Folder ? "folder" : "file")} {(f.Name is null ? "(default name)" : $"\"{f.Name}\"")} in {place}",
        _ => $"  -> Copy the path of {place}",
    });
    if (dry) return;

    FileResult result;
    switch (f.Action)
    {
        case FileAction.Open:
            notch.Show(NotchKind.Working, "Opening", place);
            result = await Task.Run(() => FileCommands.Open(f.Place));
            break;
        case FileAction.OpenIn when f.Tool != FileTool.App:
            notch.Show(NotchKind.Working, toolName, place);
            result = await Task.Run(() => FileCommands.OpenInTool(f.Place, f.Tool));
            break;
        case FileAction.OpenIn:
            if (!Allowed(CommandVerb.Open)) { Blocked("Opening apps"); return; }
            if (await ResolveAppsAsync(new ParsedCommand(CommandVerb.Open, f.App!, false)) is not { } apps) return;
            var app = apps[0];
            if (Cfg().Privacy.RememberUsage) usage.Record(app.DisplayName);
            notch.Show(NotchKind.Working, app.DisplayName, place);
            result = await Task.Run(() => FileCommands.OpenInApp(f.Place, app));
            break;
        case FileAction.Create:
            notch.Show(NotchKind.Working, f.Folder ? "Creating folder" : "Creating file", f.Name ?? place);
            result = await Task.Run(() => FileCommands.Create(f.Place, f.Name, f.Folder));
            break;
        default:
            notch.Show(NotchKind.Working, "Copying path", place);
            result = await Task.Run(() => FileCommands.CopyPath(f.Place));
            break;
    }
    Console.WriteLine($"  {result.Title}{(result.Detail.Length > 0 ? $": {result.Detail}" : "")}{(result.Path is { } p && result.Detail != p ? $" ({p})" : "")}");
    notch.Show(result.Kind, result.Title, NotchPolicy.TailForDisplay(result.Detail, 44));
}

void ReportDesktop(DesktopResult r, DesktopTarget target, string? app, bool closing = false)
{
    switch (r.Status)
    {
        case DesktopStatus.Done when closing:
            Console.WriteLine($"  closed desktop {r.Index}; its windows moved to a neighbouring desktop; {r.Count} left");
            notch.Show(NotchKind.Success, "Desktop closed", $"Desktop {r.Index} · {r.Count} left");
            break;
        case DesktopStatus.LastDesktop:
            Console.WriteLine("  this is the only desktop, so there is nothing to close.");
            notch.Show(NotchKind.Warning, "Only one desktop", "The last desktop can't be closed");
            break;
        case DesktopStatus.Done:
            Console.WriteLine(app is null ? $"  now on desktop {r.Index} of {r.Count}" : $"  moved {app} ({r.Moved} window(s)) to desktop {r.Index}; now on desktop {r.Index} of {r.Count}");
            notch.Show(NotchKind.Success, app is null ? (target.Where == DesktopWhere.New ? "New desktop" : "Desktop " + r.Index) : "Moved", app is null ? $"Desktop {r.Index} of {r.Count}" : $"{app} · desktop {r.Index}");
            break;
        case DesktopStatus.AlreadyThere:
            notch.Show(NotchKind.Success, "Already here", $"Desktop {r.Index} of {r.Count}");
            break;
        case DesktopStatus.NoSuchDesktop:
            Console.WriteLine($"  there is no desktop {r.Index}; you have {r.Count}.");
            notch.Show(NotchKind.Warning, $"No desktop {r.Index}", r.Count == 1 ? "You have one desktop" : $"You have {r.Count}");
            break;
        case DesktopStatus.AtEnd:
            notch.Show(NotchKind.Warning, target.Where == DesktopWhere.Next ? "Last desktop" : "First desktop", $"Desktop {r.Index} of {r.Count}");
            break;
        case DesktopStatus.Unsupported:
            Console.WriteLine($"  virtual desktops are not available: {r.Detail}");
            notch.Show(NotchKind.Warning, "Desktops not supported", "Needs Windows 11 22H2 or later");
            break;
        default:
            Console.WriteLine($"  virtual desktop command failed: {r.Detail}");
            notch.Show(NotchKind.Warning, "Desktop command failed", NotchPolicy.TailForDisplay(r.Detail ?? "", 44));
            break;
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
    // Decided by mode, not by console state: the installed host is a Windows program with no console, so its input counts as
    // "redirected", yet push-to-talk questions are answered by voice or the Y / N hook below.
    if (typed is not null)
    {
        if (Console.IsInputRedirected) { Console.WriteLine($"  ? {question} (no console, assuming no)"); return false; }
        Console.Write($"  ? {question} [y/n] ");
        var k = Console.ReadKey(intercept: true).Key;
        Console.WriteLine(k == ConsoleKey.Y ? "y" : "n");
        return k == ConsoleKey.Y;
    }

    var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    lock (pendingLock) { pendingAnswer?.TrySetResult(false); pendingAnswer = answer; pendingSticky = sticky; pendingCorrectable = correctable; pendingCorrection = null; questionSuperseded = false; }
    Console.WriteLine($"  ? {question}  Say yes or no (or press Y / N)");
    bool byVoice = Cfg().Commands.VoiceAnswers;
    notch.Ask(char.ToUpperInvariant(question[0]) + question[1..], byVoice ? "Say yes or no, or press Y / N" : "Press Y or N");
    if (byVoice) recorder?.HoldWarm(true); // microphone ready, so even a very quick "yes" is caught whole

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

    bool answered = await RepliedInTimeAsync(answer.Task, sticky ? Math.Max(45, Cfg().Commands.AnswerTimeoutSeconds) : Cfg().Commands.AnswerTimeoutSeconds);
    bool yes = answered && answer.Task.Result;
    answer.TrySetResult(false); // timed out or answered: stop the key reader
    answerHook?.CaptureAnswers(null);
    lock (pendingLock) { if (pendingAnswer == answer) { pendingAnswer = null; pendingSticky = false; pendingCorrectable = false; } }
    notch.EndQuestion();
    if (byVoice) recorder?.HoldWarm(false);
    if (!answered)
    {
        Console.WriteLine("  (no answer, cancelled)");
        notch.Show(NotchKind.Warning, "No answer", "Cancelled");
    }
    else if (!yes) notch.Show(NotchKind.Idle);
    return yes;
}

/// <summary>
/// Waits for a spoken or typed reply. The clock does not run out while the user is holding the hotkey or their words are still
/// being read: an answer that started in time counts, however long it takes to say.
/// </summary>
async Task<bool> RepliedInTimeAsync(Task reply, int seconds)
{
    var started = Stopwatch.GetTimestamp();
    var limit = TimeSpan.FromSeconds(seconds);
    while (true)
    {
        var left = limit - Stopwatch.GetElapsedTime(started);
        if (left <= TimeSpan.Zero)
        {
            if (Volatile.Read(ref voiceInFlight) == 0 || left < TimeSpan.FromMinutes(-3)) return reply.IsCompleted;
            left = TimeSpan.FromMilliseconds(200);
        }
        if (await Task.WhenAny(reply, Task.Delay(left)) == reply) return true;
    }
}

/// <summary>If message text is being waited for, this utterance is it (empty included: the listener asks once more).</summary>
bool HandledAsDictation(string text)
{
    TaskCompletionSource<string>? waiting;
    lock (pendingLock) waiting = pendingDictation;
    return waiting is not null && waiting.TrySetResult(text);
}

/// <summary>Asks what to say and takes the next utterance verbatim. Null if the user cancels, says nothing twice, or does not answer in time.</summary>
async Task<string?> ListenForMessageAsync(string who)
{
    recorder?.HoldWarm(true);
    try
    {
        for (int attempt = 0; attempt < 2; attempt++)
        {
            var said = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (pendingLock) pendingDictation = said;
            Console.WriteLine($"  ? What should the message to {who} say?  Hold the hotkey and speak (say \"cancel\" to stop)");
            notch.Ask($"Message to {who}", attempt == 0 ? "Hold Ctrl+Win and say your message" : "Didn't catch that · hold Ctrl+Win and speak");
            bool replied = await RepliedInTimeAsync(said.Task, Math.Max(30, Cfg().Commands.AnswerTimeoutSeconds));
            lock (pendingLock) { if (pendingDictation == said) pendingDictation = null; }
            notch.EndQuestion();
            if (!replied)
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
        Console.WriteLine("  (nothing heard twice, message cancelled)");
        notch.Show(NotchKind.Warning, "Didn't catch that", "Message cancelled");
        return null;
    }
    finally { recorder?.HoldWarm(false); }
}

/// <summary>Found: the contact. Ambiguous: ask, and accept "no, Julian Glass" as a correction. Null when declined, unknown or unanswered.</summary>
async Task<AppEntry?> ConfirmContactAsync(ContactResult resolved, IReadOnlyList<AppEntry> contacts, string spoken)
{
    void Remember(AppEntry contact, bool wasAsked)
    {
        if (Cfg().Privacy.RememberUsage) contactUsage.Record(contact.DisplayName);
        // A yes to "use contact X?" says what this way of pronouncing the name meant. Stored only after the same yes twice.
        if (!wasAsked || !Cfg().Commands.LearnNicknames || !AliasPolicy.IsLearnable(spoken)) return;
        if (TextNormalizer.Squash(spoken) == TextNormalizer.Squash(contact.DisplayName)) return;
        Console.WriteLine(contactAliases.Learn(spoken, contact.DisplayName)
            ? $"  (learned: \"{spoken}\" means {contact.DisplayName})"
            : $"  (noted: if \"{spoken}\" means {contact.DisplayName} again, I will remember it)");
    }

    var asked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    bool questioned = false; // once the user has been asked, whoever they end up accepting is what their way of saying the name meant
    for (int attempt = 0; attempt < 3; attempt++)
    {
        if (resolved.Kind == ContactResolution.Found) { Remember(resolved.Contact!, wasAsked: questioned); return resolved.Contact; }
        if (resolved.Kind != ContactResolution.Ambiguous) return null;
        questioned = true;
        if (await AskAsync($"use contact \"{resolved.Contact!.DisplayName}\"?", sticky: true, correctable: true)) { Remember(resolved.Contact, wasAsked: true); return resolved.Contact; }
        asked.Add(resolved.Contact.DisplayName);
        string? correction; lock (pendingLock) { correction = pendingCorrection; pendingCorrection = null; }
        if (correction is null)
        {
            // A plain "no": offer the next closest contact, if one is close enough, instead of giving up.
            if (QuestionSuperseded() || resolved.Candidates.FirstOrDefault(c => !asked.Contains(c.DisplayName)) is not { } next) return null;
            resolved = new ContactResult(ContactResolution.Ambiguous, next, resolved.Candidates);
            continue;
        }
        Console.WriteLine($"  -> Looking for \"{correction}\" instead");
        resolved = ContactResolver.Resolve(correction, contacts, contactUsage.Prior);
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
    var contacts = LoadContacts();
    var resolved = contacts.Count == 0 ? null : ContactResolver.Resolve(spokenName, contacts, contactUsage.Prior);
    AppEntry? contact = null; // null: not in contacts.json, so WhatsApp's own search finds the chat and the call button is pressed there
    if (resolved is not null && resolved.Kind != ContactResolution.NotFound)
    {
        contact = await ConfirmContactAsync(resolved, contacts, spokenName);
        if (contact is null) return;
    }
    var who = contact?.DisplayName ?? spokenName;

    var waApp = AppMatcher.Rank("whatsapp", catalog.Apps).FirstOrDefault(m => m.Score >= CommandInterpreter.ExecuteThreshold)?.App;
    if (waApp is null)
    {
        Console.WriteLine("  WhatsApp is not installed.");
        notch.Show(NotchKind.Error, "WhatsApp not found", "It does not seem to be installed");
        return;
    }

    Console.WriteLine($"  -> WhatsApp {kind} to {who}{(contact is null ? " (by search)" : "")}");
    notch.Show(NotchKind.Working, "WhatsApp", $"Opening {who}");
    if (dry) return;

    // Open the chat and wait for the header to name it, so the call button pressed later belongs to this person.
    var before = WhatsAppBridge.OpenChatName();
    if (contact is not null) WhatsAppBridge.OpenChat(contact.Id);
    else if (!await WhatsAppBridge.OpenByNameAsync(waApp, spokenName))
    {
        Console.WriteLine("  WhatsApp did not come to the front, so nothing was started.");
        notch.Show(NotchKind.Warning, "Call not started", "WhatsApp did not come to the front");
        return;
    }
    var chat = await WhatsAppBridge.WaitForChatAsync(before, shown =>
        shown.Contains(who, StringComparison.OrdinalIgnoreCase) || who.Contains(shown, StringComparison.OrdinalIgnoreCase)
        || (contact is not null && shown.Replace(" ", "").Replace("-", "").Contains(contact.Id.TrimStart('+'), StringComparison.Ordinal)));

    // The link is the fallback only, and needs a number.
    bool CanUseLink() => contact is not null && WhatsAppBridge.CallsGoToWhatsApp(video);

    if (chat is null && !CanUseLink())
    {
        Console.WriteLine("  Could not tell which chat is open, so nothing was started.");
        notch.Show(NotchKind.Error, "Can't start the call", "Could not confirm the chat");
        return;
    }

    if (!await AskAsync($"{kind} {chat ?? who} on WhatsApp?", sticky: true))
    {
        Console.WriteLine("  Call cancelled.");
        notch.Show(NotchKind.Idle);
        return;
    }

    var result = chat is null ? WhatsAppBridge.CallResult.NoButton : await WhatsAppBridge.PlaceCallAsync(waApp, chat, video);
    if (result == WhatsAppBridge.CallResult.WrongChat)
    {
        Console.WriteLine("  The open chat changed, so nothing was started.");
        notch.Show(NotchKind.Warning, "Call not started", "The open chat changed");
        return;
    }
    if (result == WhatsAppBridge.CallResult.NoButton)
    {
        if (!CanUseLink())
        {
            notch.Show(NotchKind.Error, "Can't start the call", "No call button found in WhatsApp");
            return;
        }
        Console.WriteLine("  No call button found; using the Windows call link.");
        if (!WhatsAppBridge.StartCall(contact!.Id, video)) { notch.Show(NotchKind.Error, "Can't start the call", "Windows does not send calls to WhatsApp"); return; }
        await WhatsAppBridge.DismissCallDialogAsync(); // the link raises WhatsApp's own Call / Cancel prompt
    }
    Console.WriteLine($"  Calling {who}.");
    notch.Show(NotchKind.Success, video ? "Video calling" : "Calling", who);
}

/// <summary>"Send a message to X": open the chat, listen for the words, put them in the box, ask, then send.</summary>
async Task ComposeWhatsAppAsync(string spokenName, bool mustBeContact)
{
    var contacts = LoadContacts();
    var resolved = contacts.Count == 0 ? null : ContactResolver.Resolve(spokenName, contacts, contactUsage.Prior);
    AppEntry? contact = null;
    if (resolved is not null && resolved.Kind != ContactResolution.NotFound)
    {
        contact = await ConfirmContactAsync(resolved, contacts, spokenName);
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

/// <summary>True when the last question was dropped because the user said a different command. Asking the next candidate then would be wrong: they have moved on.</summary>
bool QuestionSuperseded() { lock (pendingLock) return questionSuperseded; }

/// <summary>If a question is waiting and the utterance is a yes/no, answer it. A different command cancels the question.</summary>
bool HandledAsAnswer(string text)
{
    TaskCompletionSource<bool>? waiting; bool sticky, correctable;
    lock (pendingLock) { waiting = pendingAnswer; sticky = pendingSticky; correctable = pendingCorrectable; }
    if (waiting is null) return false;
    bool byVoice = Cfg().Commands.VoiceAnswers;

    // Silence or a cough is not an answer and not a new command: keep the question open, and put it back on screen.
    if (string.IsNullOrWhiteSpace(text))
    {
        Console.WriteLine("  (nothing heard, still waiting for your answer)");
        notch.Remind(byVoice ? "Didn't catch that · say yes or no, or press Y / N" : "Press Y or N");
        return true;
    }
    if (!byVoice) { Supersede(waiting); return false; } // keyboard-only: speech is a new command

    switch (ConfirmationParser.Parse(text))
    {
        case Answer.Yes: waiting.TrySetResult(true); return true;
        case Answer.No: waiting.TrySetResult(false); return true;
    }
    // "no, Ragul Class", or just "Ragul Class" / "send a message to Ragul Class" said again after a misheard name.
    if (correctable && (ConfirmationParser.Correction(text) ?? ContactResolver.NameFromReply(text, LoadContacts())) is { } name)
    {
        lock (pendingLock) pendingCorrection = name;
        waiting.TrySetResult(false);
        return true;
    }
    if (sticky)
    {
        // Something else was said (a misheard word, a side remark). Do not forget the question.
        Console.WriteLine($"  (still waiting: say yes or no, or press Y / N)");
        notch.Remind($"Heard “{NotchPolicy.TailForDisplay(text, 18)}” · say yes or no");
        return true;
    }
    Supersede(waiting); // something else was said: drop the question, run the new command
    return false;
}

void Supersede(TaskCompletionSource<bool> question)
{
    lock (pendingLock) questionSuperseded = true;
    question.TrySetResult(false);
}

/// <summary>Queues a command behind the ones already running or waiting.</summary>
void EnqueueCommand(string text)
{
    Interlocked.Increment(ref commandsInFlight);
    commands.Writer.TryWrite(text);
}

async Task RunCommandsAsync(CancellationToken ct)
{
    await foreach (var text in commands.Reader.ReadAllAsync(ct))
    {
        try { await HandleAsync(text); }
        catch (Exception ex)
        {
            Console.WriteLine($"  error: {ex.Message}");
            notch.Show(NotchKind.Error, "Something went wrong", NotchPolicy.TailForDisplay(ex.Message, 44));
        }
        finally
        {
            Interlocked.Decrement(ref commandsInFlight);
            SettleIfIdle();
        }
    }
}

if (typed is not null)
{
    Console.WriteLine($"> \"{typed}\"");
    await HandleAsync(typed);
    return;
}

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
bool settingsOpenedForModel = false;
bool useHotwords = Environment.GetEnvironmentVariable("MOONLEAP_HOTWORDS") == "1" || Cfg().Speech.NameHotwords;
using var localRecognizer = new ParakeetRecognizer(() => FindModelDir(ResolveModelName() ?? "none"), idleUnload: TimeSpan.FromMinutes(Cfg().Speech.UnloadAfterMinutes),
    hotwordPhrases: useHotwords ? HotwordPhrases : null);
// The cloud engine (Settings > Speech > Cloud): Groq's hosted Whisper with the user's own key. Names are sent as a soft hint only when "Favour names I use" is on.
bool UsingCloud() => Cfg().Speech.Engine == SpeechEngine.Cloud;
var cloudRecognizer = new GroqRecognizer(CloudKeyStore.Load, () => Cfg().Speech.CloudModel,
    names: () => Cfg().Speech.NameHotwords ? HotwordPhrases() : []);
ISpeechRecognizer recognizer = new EngineRecognizer(localRecognizer, cloudRecognizer, UsingCloud, () => ResolveModelName() is not null,
    onFallback: reason =>
    {
        Console.WriteLine($"  cloud speech unavailable ({reason}); using the local model");
        notch.Show(NotchKind.Warning, "Cloud speech unavailable", reason);
    });
Console.WriteLine(UsingCloud()
    ? $"Speech: cloud ({Cfg().Speech.CloudModel}), {(CloudKeyStore.Exists ? "key saved" : "no key yet (Settings > Speech)")}"
    : $"Speech model: {ResolveModelName() ?? "none installed (Settings > Speech)"}{(useHotwords ? " with name hotwords" : "")}");

// Between commands the loaded model is handed back to Windows (see WorkingSet), a few seconds after the last transcription.
// The next command pays about 35 ms to touch it again.
using var trimTimer = new Timer(_ => WorkingSet.Trim(), null, Timeout.Infinite, Timeout.Infinite);
void TrimSoon() => trimTimer.Change(TimeSpan.FromSeconds(3), Timeout.InfiniteTimeSpan);
void HoldTrim() => trimTimer.Change(Timeout.Infinite, Timeout.Infinite);

using var mic = new WaveInCapture();
using var talk = new PushToTalkRecorder(mic, () => Cfg().General.ReleaseTailMs);
recorder = talk;
using var hook = new LowLevelHotkeyHook();
hook.Start();
answerHook = hook;
// No warm start: the model loads when the hotkey first goes down (about a second, overlapping with speech), so MoonLeap
// costs no speech memory until it is used.
Console.WriteLine("MoonLeap: hold Ctrl+Win and speak; release to finish. Ctrl+C to quit.");

var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };

// The notch (top-centre status pill) and the tray icon. If they cannot start, MoonLeap still works from the console.
NotchWindow? window = null;
try
{
    window = new NotchWindow(Cfg);
    window.SettingsRequested += () =>
    {
        if (SettingsApp.Open() is { } error) { Console.WriteLine("  " + error); notch.Show(NotchKind.Error, "Settings unavailable", "Build MoonLeap.Settings first"); }
    };
    window.PauseToggled += isPaused =>
    {
        // Pause is the "Enabled" setting, so the tray and the settings page always agree.
        var updated = MoonLeapSettings.Parse(Cfg().ToJson());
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
    notch.Inner = window;
    notch.Show(NotchKind.Success, "MoonLeap is ready", "Hold Ctrl+Win to talk");
}
catch (Exception ex)
{
    Console.WriteLine($"Notch unavailable ({ex.Message}); continuing without it.");
    window?.Dispose();
    window = null;
}
using var windowLifetime = window; // disposed when the loop ends
bool capturing = false;

// MOONLEAP_DEBUG_WAV=1 keeps the last utterance in %TEMP%\moonleap-last.wav; =corpus keeps every one (raw audio plus what MoonLeap heard)
// in %LOCALAPPDATA%\MoonLeap\corpus, for comparing recognition settings offline with tools/MoonLeap.Eval --variants.
// The same modes are in Settings → Privacy & data; they are read for every utterance so turning them off applies at once.
string? DebugAudioChoice() => Environment.GetEnvironmentVariable("MOONLEAP_DEBUG_WAV")
    ?? Cfg().Privacy.DebugAudio switch { DebugAudioMode.Last => "1", DebugAudioMode.All => "corpus", _ => null };
// Software gain did not help in testing (the model normalises features itself and gain also lifts noise), so it is opt-in.
bool Boost() => Environment.GetEnvironmentVariable("MOONLEAP_BOOST") == "1" || Cfg().Speech.BoostQuietAudio;
talk.Level += notch.SetLevel;

// Live preview: while the keys are held, re-read the latest speech every ~0.7 s and show it on one line.
CancellationTokenSource? previewCts = null;
int previewLineOpen = 0; // 1 while the console line holds an unfinished preview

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
    notch.Show(NotchKind.Warning, "Didn't catch that", micSilent ? "No sound from the microphone" : "Hold Ctrl+Win and speak");
}

/// <summary>One finished recording: turn it into text, then give it to whoever is waiting for it (dictation, a question) or queue it as a command.</summary>
async Task HearAsync(Utterance heard)
{
    if (heard.Spoken < 4000)
    {
        Console.WriteLine("  (too short, ignored)");
        if (!notch.Remind("Too short · hold Ctrl+Win while you speak")) notch.Show(NotchKind.Idle);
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
    if (!blank) notch.Show(NotchKind.Thinking, "Understanding", NotchPolicy.TailForDisplay(text, 40));
    if (HandledAsDictation(text) || HandledAsAnswer(text)) return;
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
    EnqueueCommand(text);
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

// Three independent stages, so none of them can make another miss something:
//   this loop     only starts and stops recordings, and never waits;
//   HearAllAsync  turns each recording into text, in order, and routes it;
//   RunCommands   runs the commands, in order (and may wait a long time on a question).
_ = HearAllAsync(cts.Token);
_ = RunCommandsAsync(cts.Token);

try
{
    await foreach (var signal in hook.Signals.ReadAllAsync(cts.Token))
    {
        try
        {
            switch (signal)
            {
                case ChordSignal.Started:
                    if (paused || !Cfg().General.Enabled) break; // paused from the tray or switched off in Settings
                    if (UsingCloud() ? !CloudKeyStore.Exists && ResolveModelName() is null : ResolveModelName() is null)
                    {
                        // First run: there is nothing to listen with yet. Say so and open the page that sets one up.
                        if (UsingCloud()) notch.Show(NotchKind.Error, "No Groq key", "Add one in Settings > Speech");
                        else notch.Show(NotchKind.Error, "No speech model", "Install one in Settings > Speech");
                        if (!settingsOpenedForModel) { settingsOpenedForModel = true; SettingsApp.Open("Speech"); }
                        break;
                    }
                    HoldTrim();
                    _ = recognizer.Prepare().ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted); // reported when transcribing
                    try { talk.Begin(); }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"  microphone unavailable: {ex.Message}");
                        notch.Show(NotchKind.Error, "Microphone unavailable", "Check that one is connected and allowed");
                        if (Volatile.Read(ref voiceInFlight) == 0) TrimSoon();
                        break;
                    }
                    capturing = true;
                    Interlocked.Increment(ref voiceInFlight);
                    EndPreviewLine();
                    Console.WriteLine("LISTENING");
                    notch.StartListening();
                    if (Cfg().Speech.LivePreview)
                    {
                        previewCts = new CancellationTokenSource();
                        _ = PreviewLoopAsync(previewCts.Token);
                    }
                    break;

                case ChordSignal.Released:
                    if (!capturing) break;
                    capturing = false;
                    StopPreview();
                    notch.StopListening("Understanding");
                    talk.End(); // keeps recording until the last word is out; HearAllAsync takes it from there
                    break;

                case ChordSignal.Aborted:
                    if (!capturing) break;
                    capturing = false;
                    StopPreview();
                    talk.Abort();
                    if (Interlocked.Decrement(ref voiceInFlight) == 0) TrimSoon();
                    Console.WriteLine("ABORTED (another key pressed)");
                    notch.CancelListening();
                    break;
            }
        }
        catch (Exception ex)
        {
            // One bad press must not end the loop: MoonLeap would look alive in the tray and never listen again.
            capturing = false;
            if (talk.Abort()) Interlocked.Decrement(ref voiceInFlight); // a recording left open would never be delivered
            Console.WriteLine($"  error: {ex.Message}");
            notch.CancelListening();
            notch.Show(NotchKind.Error, "Something went wrong", NotchPolicy.TailForDisplay(ex.Message, 44));
        }
    }
}
catch (OperationCanceledException) { }
