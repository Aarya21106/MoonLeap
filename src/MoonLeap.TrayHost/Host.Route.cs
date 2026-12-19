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

namespace MoonLeap.TrayHost;

// Routing: every transcript goes through HandleAsync, which picks the handler for its intent. Commands run one at a time.
internal sealed partial class MoonLeapHost
{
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

        // The user's own rules (Host.Rules.cs): making, listing, deleting, and their phrases. Before the screen and the list splitter,
        // which would read "what rules do I have" as a screen question and split "open chatgpt, claude and gemini".
        if (await TryRulesAsync(transcript)) return;

        // "what's on my calendar today", "any important mails" (Host.Briefing.cs): read-only, strict match.
        if (await TryBriefingAsync(transcript)) return;

        // "what's on my screen", "which button saves", "how do I turn on bluetooth" (Host.Screen.cs): before the parser, which would
        // read "read this" as "open this".
        if (await TryScreenAsync(transcript)) return;

        // "Open Notepad then force close Notepad": each piece runs in turn, as if said one after the other.
        if (CommandSequence.Split(transcript) is { Count: > 1 } steps)
        {
            Console.WriteLine($"  -> {steps.Count} commands, one after another");
            foreach (var step in steps)
            {
                Console.WriteLine($"> \"{step}\"");
                await HandleAsync(step);
            }
            return;
        }

        var intent = IntentParser.Parse(transcript);
        // "new tab", "scroll down", "again": keys for the window in front (Host.Instant.cs). False means use what the words mean without them.
        if (intent is InstantIntent or RepeatIntent)
        {
            if (await TryInstantAsync(intent)) return;
            intent = intent is InstantIntent { Fallback: var fallback } ? fallback : IntentParser.ParseWithoutInstant(transcript);
        }

        switch (intent)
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
                var whatsApp = await WhatsAppTargetAsync();
                if (whatsApp is null)
                {
                    Console.WriteLine("  WhatsApp is not installed.");
                    ShowWhatsAppMissing();
                }
                else if (!dry && !await WaSearchAsync(whatsApp, find.Query))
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

            case MediaIntent media:
                Media(media.Action);
                break;

            case PlayMusicIntent play:
                await PlayMusicAsync(play, transcript);
                break;

            case DictateIntent when MoonLeap.Core.Safety.SafetyGate.IsUntrusted(origin):
                Console.WriteLine("  Refused: a brain's rewrite may not type text; say \"type …\" yourself.");
                break;

            case DictateIntent dictate:
                if (!Cfg().Dictation.Enabled)
                {
                    Console.WriteLine("  dictation is switched off (Settings > Dictation)");
                    notch.Show(NotchKind.Warning, "Dictation is off", "Turn it on in Settings > Dictation");
                    break;
                }
                // After "Hey Moon" (an open microphone) typing into a terminal is asked first: the words would be a command line.
                if (origin == MoonLeap.Core.Safety.ActionOrigin.Wake
                    && MoonLeap.Core.Safety.SafetyGate.IsConsoleTarget(new(MoonLeap.Core.Safety.ActionKind.TypeText,
                        MoonLeap.Platform.Windows.Input.KeyboardInjector.ForegroundProcessName() ?? "window", dictate.Text, origin))
                    && !await AskAsync("Type that into the terminal?", keyOnly: true))
                    break;
                // MoonLeap never takes the focus, so the window in front is the one the user was in when they spoke.
                await DictateAsync(dictate.Text, MoonLeap.Platform.Windows.Input.DictationTyper.Foreground(), MoonLeap.Platform.Windows.Input.KeyboardInjector.ForegroundProcessName());
                break;

            case MoonLeapSettingsIntent:
            Console.WriteLine("  -> open MoonLeap settings");
            if (dry) break;
            if (SettingsApp.Open() is { } error) { Console.WriteLine("  " + error); notch.Show(NotchKind.Error, "Settings unavailable", "Build MoonLeap.Settings first"); }
            else notch.Show(NotchKind.Success, "MoonLeap settings", "Opened");
            break;

        case ShowDesktopIntent:
                if (!Allowed(CommandVerb.Minimize)) { Blocked("Window control"); break; }
                Console.WriteLine("  -> show desktop (toggle)");
                if (dry) break;
                await Task.Run(KeyboardInjector.WinD);
                notch.Show(NotchKind.Success, "Desktop", "Say it again to bring the windows back");
                break;

            // "open youtube" with no YouTube app: the website instead of "not found".
            case AppIntent app when EverydayIntents.SiteFor(app.Command) is { } site
                && CommandInterpreter.Interpret(app.Command, catalog.Apps, RunningAll, PriorOrNull()).Kind != InterpretationKind.Execute:
                OpenSite(site.Name, site.Url);
                break;

            case AppIntent:
                await HandleAppAsync(transcript);
                break;

            // Natural speech (Nlu/SelfCorrection.cs, Nlu/EverydayIntents.cs).
            case CancelIntent:
                Console.WriteLine("  -> cancelled: the words took themselves back");
                notch.Show(NotchKind.Success, "Cancelled");
                break;

            case OpenSiteIntent openSite:
                OpenSite(openSite.Name, openSite.Url);
                break;

            case SiteSearchIntent siteSearch:
                Console.WriteLine($"  -> search {siteSearch.Site} for \"{siteSearch.Query}\"");
                OpenSite($"{siteSearch.Site}: {siteSearch.Query}", siteSearch.Url);
                break;

            case TimeIntent time:
                var now = DateTime.Now;
                var said = time.Date ? now.ToString("dddd, d MMMM yyyy") : now.ToString("h:mm tt");
                Console.WriteLine($"  -> {(time.Date ? "date" : "time")}: {said}");
                notch.Show(NotchKind.Success, time.Date ? "Today" : "The time", said);
                break;

            case VolumeSetIntent volume:
                Console.WriteLine($"  -> volume to {volume.Percent}%");
                if (dry) break;
                // Each volume key is 2%: all the way down, then up to the level asked for.
                await Task.Run(() =>
                {
                    for (int i = 0; i < 50; i++) KeyboardInjector.Media(MediaKey.VolumeDown);
                    for (int i = 0; i < (volume.Percent + 1) / 2; i++) KeyboardInjector.Media(MediaKey.VolumeUp);
                });
                notch.Show(NotchKind.Success, "Volume", $"{volume.Percent}%");
                break;

            case PowerIntent power:
                await PowerAsync(power);
                break;

            default:
                if (await TryTypeInChatAsync(transcript)) break;
                if (await TryBrainRewriteAsync(transcript)) break;
                var shown = transcript.Trim();
                Console.WriteLine($"  -> NotUnderstood: that was not a command I know{(shown.Length <= 60 ? $" (\"{shown}\")" : "")}.");
                notch.Show(NotchKind.Warning, shown.Length == 0 ? "Didn't catch that" : "Not a command I know", NotchPolicy.TailForDisplay(shown, 40));
                break;
        }
    }

    /// <summary>A website in Chrome, or the default browser without Chrome. Only https addresses.</summary>
    void OpenSite(string name, string url)
    {
        if (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) url = "https://" + url[7..];
        Console.WriteLine($"  -> open {url}");
        if (dry) return;
        try { ChromeSearch.OpenUrl(url); notch.Show(NotchKind.Success, "Opened", NotchPolicy.TailForDisplay(name, 40)); }
        catch (Exception ex) { Console.WriteLine($"  could not open {url}: {ex.Message}"); notch.Show(NotchKind.Error, "Couldn't open that", NotchPolicy.TailForDisplay(name, 40)); }
    }

    /// <summary>Lock, sleep, shut down, restart or sign out. All but lock ask first, and a brain's rewrite can never ask for them.</summary>
    async Task PowerAsync(PowerIntent power)
    {
        if (origin != MoonLeap.Core.Safety.ActionOrigin.Reflex) { Console.WriteLine("  Refused: only your own words can lock or power off the PC."); return; }
        var (what, file, args) = power.Action switch
        {
            PowerAction.Lock => ("Lock the PC", "rundll32.exe", "user32.dll,LockWorkStation"),
            PowerAction.Sleep => ("Put the PC to sleep", "rundll32.exe", "powrprof.dll,SetSuspendState 0,1,0"),
            PowerAction.ShutDown => ("Shut down the PC", "shutdown.exe", "/s /t 0"),
            PowerAction.Restart => ("Restart the PC", "shutdown.exe", "/r /t 0"),
            _ => ("Sign out of Windows", "shutdown.exe", "/l"),
        };
        Console.WriteLine($"  -> {what}");
        if (power.NeedsConfirmation && !await AskAsync($"{what}? Unsaved work may be lost."))
        {
            Console.WriteLine("  Not done: you said no.");
            notch.Show(NotchKind.Warning, "Not done", what);
            return;
        }
        if (dry) return;
        notch.Show(NotchKind.Success, what);
        try { Process.Start(new ProcessStartInfo(file, args) { UseShellExecute = false, CreateNoWindow = true })?.Dispose(); }
        catch (Exception ex) { Console.WriteLine($"  could not: {ex.Message}"); notch.Show(NotchKind.Error, "Couldn't do that", what); }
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

    /// <summary>Queues a command behind the ones already running or waiting.</summary>
    void EnqueueCommand(string text, bool wake = false)
    {
        Interlocked.Increment(ref commandsInFlight);
        lock (commandWake) { commandWake.Enqueue(wake); commands.Writer.TryWrite(text); }
    }

    /// <summary>Whether each queued command came after "Hey Moon" (in the same order as <c>commands</c>); such commands run as <see cref="MoonLeap.Core.Safety.ActionOrigin.Wake"/>.</summary>
    readonly Queue<bool> commandWake = new();

    async Task RunCommandsAsync(CancellationToken ct)
    {
        await foreach (var text in commands.Reader.ReadAllAsync(ct))
        {
            bool wake;
            lock (commandWake) wake = commandWake.Count > 0 && commandWake.Dequeue();
            origin = wake ? MoonLeap.Core.Safety.ActionOrigin.Wake : MoonLeap.Core.Safety.ActionOrigin.Reflex;
            try { await HandleAsync(text); }
            catch (Exception ex)
            {
                Console.WriteLine($"  error: {ex.Message}");
                notch.Show(NotchKind.Error, "Something went wrong", NotchPolicy.TailForDisplay(ex.Message, 44));
            }
            finally
            {
                origin = MoonLeap.Core.Safety.ActionOrigin.Reflex;
                Interlocked.Decrement(ref commandsInFlight);
                SettleIfIdle();
            }
        }
    }
}
