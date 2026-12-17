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

// WhatsApp: open chats, type and send messages (only after a yes), calls, and the in-chat typing and search follow-ups.
internal sealed partial class MoonLeapHost
{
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
        if (!commands.TypeInWhatsAppChat || !commands.WhatsApp || !WhatsAppInFront()) return false;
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

    /// <summary>Opens a chat found by name in WhatsApp's own search (groups, or people with no saved number); a message is only typed, never sent.</summary>
    async Task WhatsAppByNameAsync(string name, string? text)
    {
        Console.WriteLine(text is null ? $"  -> Open WhatsApp chat \"{name}\" (by search)" : $"  -> WhatsApp \"{name}\" (by search): \"{text}\"");
        notch.Show(NotchKind.Working, "WhatsApp", $"Opening {name}");
        var waApp = await WhatsAppTargetAsync();
        if (waApp is null)
        {
            Console.WriteLine("  WhatsApp is not installed.");
            ShowWhatsAppMissing();
        }
        else if (!dry && !await WaOpenByNameAsync(waApp, name, text))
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
        // WhatsApp Web names the open chat in its message box: ask about the chat that is really open, not the name that was said.
        if (IsWeb(whatsApp) && WhatsAppWeb.OpenChatName() is { } open)
        {
            if (!string.Equals(open, who, StringComparison.OrdinalIgnoreCase)) Console.WriteLine($"  The chat that opened is \"{open}\" (you said \"{who}\").");
            who = open;
        }
        Console.WriteLine($"  Message is typed in WhatsApp: \"{text}\"");
        if (!await PassGateAsync(new(ActionKind.SendMessage, who), $"send this message to {who}?", sticky: true))
        {
            Console.WriteLine("  Not sent. The message is still in the box.");
            notch.Show(NotchKind.Idle);
            return;
        }
        if (await WaSendDraftAsync(whatsApp))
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

        var whatsApp = await WhatsAppTargetAsync(); // decides app or WhatsApp Web before anything opens
        await WaOpenChatAsync(contact.Id, openOnly ? null : text);
        if (openOnly) { notch.Show(NotchKind.Success, "Chat opened", contact.DisplayName); return; }

        if (whatsApp is null) { notch.Show(NotchKind.Success, "Message ready", $"to {contact.DisplayName} · press Enter to send"); return; }
        await Task.Delay(1500); // let WhatsApp open the chat and show the draft
        await ConfirmAndSendAsync(whatsApp, contact.DisplayName, text!);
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
        if (Cfg().Commands.WhatsAppMode == WhatsAppMode.Web || InstalledWhatsApp() is null)
        {
            Console.WriteLine("  WhatsApp Web can't place calls; that needs the WhatsApp app.");
            notch.Show(NotchKind.Warning, "Calls need the WhatsApp app", "WhatsApp Web can't place calls");
            return;
        }
        var contacts = LoadContacts();
        var resolved = contacts.Count == 0 ? null : ContactResolver.Resolve(spokenName, contacts, contactUsage.Prior);
        AppEntry? contact = null; // null: not in contacts.json, so WhatsApp's own search finds the chat and the call button is pressed there
        if (resolved is not null && resolved.Kind != ContactResolution.NotFound)
        {
            contact = await ConfirmContactAsync(resolved, contacts, spokenName);
            if (contact is null) return;
        }
        var who = contact?.DisplayName ?? spokenName;

        webChosen = false; // calls always use the app
        var waApp = InstalledWhatsApp();
        if (waApp is null)
        {
            Console.WriteLine("  WhatsApp is not installed.");
            ShowWhatsAppMissing();
            return;
        }

        Console.WriteLine($"  -> WhatsApp {kind} to {who}{(contact is null ? " (by search)" : "")}");
        notch.Show(NotchKind.Working, "WhatsApp", $"Opening {who}");
        if (dry) return;

        // Open the chat and wait for the header to name it, so the call button pressed later belongs to this person.
        var before = WhatsAppBridge.OpenChatName();
        if (contact is not null) WhatsAppBridge.OpenChat(contact.Id);
        else if (!await WaOpenByNameAsync(waApp, spokenName))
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

        if (!await PassGateAsync(new(ActionKind.PlaceCall, chat ?? who), $"{kind} {chat ?? who} on WhatsApp?", sticky: true))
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
        var waApp = await WhatsAppTargetAsync();
        if (waApp is null) { ShowWhatsAppMissing(); return; }

        Console.WriteLine($"  -> Message {who} (open the chat, then listen)");
        notch.Show(NotchKind.Working, "WhatsApp", $"Opening {who}");
        if (dry) return;
        if (contact is not null) await WaOpenChatAsync(contact.Id);
        else if (!await WaOpenByNameAsync(waApp, searchName))
        {
            Console.WriteLine("  WhatsApp did not come to the front, so nothing was typed.");
            notch.Show(NotchKind.Warning, "Nothing typed", "WhatsApp did not come to the front");
            return;
        }

        var body = await ListenForMessageAsync(who);
        if (body is null) return;

        Console.WriteLine($"  -> WhatsApp {who}: \"{body}\"");
        notch.Show(NotchKind.Working, "WhatsApp", $"Message to {who}");
        if (contact is not null) { await WaOpenChatAsync(contact.Id, body); await Task.Delay(1500); }
        else if (!await WaTypeDraftAsync(waApp, body))
        {
            Console.WriteLine("  WhatsApp did not come to the front, so nothing was typed.");
            notch.Show(NotchKind.Warning, "Nothing typed", "WhatsApp did not come to the front");
            return;
        }
        await ConfirmAndSendAsync(waApp, who, body);
    }

    // WhatsApp Web (Settings > Commands > Use WhatsApp in). The flows above ask WhatsAppTargetAsync() for "the WhatsApp to use":
    // in web mode that is the stand-in entry below, and each Wa* helper sends the step to the app or to WhatsApp Web in Chrome.
    static readonly AppEntry WhatsAppWebEntry = new("WhatsApp Web", "https://web.whatsapp.com/", []);

    bool UseWhatsAppWeb() => Cfg().Commands.WhatsAppMode switch
    {
        WhatsAppMode.Web => true,
        WhatsAppMode.App => false,
        _ => webChosen || InstalledWhatsApp() is null,
    };

    // Automatic: set by WhatsAppTargetAsync at the start of each WhatsApp command (true when WhatsApp Web was found open in Chrome).
    bool webChosen;

    AppEntry? InstalledWhatsApp() =>
        AppMatcher.Rank("whatsapp", catalog.Apps).FirstOrDefault(m => m.Score >= CommandInterpreter.ExecuteThreshold)?.App;

    /// <summary>The WhatsApp to drive: the installed app, or WhatsApp Web when that is chosen (or no app is installed). Null: neither is usable.</summary>
    /// <remarks>
    /// Automatic mode decides here, once per command: a WhatsApp Web tab already open in Chrome (even behind other tabs) is
    /// brought forward and used; otherwise the desktop app; WhatsApp Web only when no app is installed. A dry run moves nothing.
    /// </remarks>
    async Task<AppEntry?> WhatsAppTargetAsync()
    {
        if (Cfg().Commands.WhatsAppMode == WhatsAppMode.Auto)
            webChosen = InstalledWhatsApp() is null || (!dry && await WhatsAppWeb.FocusOpenTabAsync());
        if (!UseWhatsAppWeb()) return InstalledWhatsApp();
        Console.WriteLine("  (using WhatsApp Web in Chrome)");
        return ChromeSearch.FindChrome() is null ? null : WhatsAppWebEntry;
    }

    void ShowWhatsAppMissing()
    {
        if (UseWhatsAppWeb()) notch.Show(NotchKind.Error, "Chrome not found", "WhatsApp Web needs Google Chrome");
        else notch.Show(NotchKind.Error, "WhatsApp not found", "It does not seem to be installed");
    }

    bool WhatsAppInFront() => Cfg().Commands.WhatsAppMode switch
    {
        WhatsAppMode.Web => WhatsAppWeb.IsFocused,
        WhatsAppMode.App => WhatsAppBridge.IsFocused,
        _ => WhatsAppWeb.IsFocused || WhatsAppBridge.IsFocused,
    };

    static bool IsWeb(AppEntry whatsApp) => ReferenceEquals(whatsApp, WhatsAppWebEntry);

    static Task<bool> WaSearchAsync(AppEntry whatsApp, string query) =>
        IsWeb(whatsApp) ? WhatsAppWeb.SearchAsync(query) : WhatsAppBridge.SearchAsync(whatsApp, query);

    static Task<bool> WaOpenByNameAsync(AppEntry whatsApp, string name, string? draft = null) =>
        IsWeb(whatsApp) ? WhatsAppWeb.OpenByNameAsync(name, draft) : WhatsAppBridge.OpenByNameAsync(whatsApp, name, draft);

    static Task<bool> WaTypeDraftAsync(AppEntry whatsApp, string text) =>
        IsWeb(whatsApp) ? WhatsAppWeb.TypeDraftAsync(text) : WhatsAppBridge.TypeDraftAsync(whatsApp, text);

    static Task<bool> WaSendDraftAsync(AppEntry whatsApp) =>
        IsWeb(whatsApp) ? WhatsAppWeb.SendDraftAsync() : WhatsAppBridge.SendDraftAsync(whatsApp);

    /// <summary>Opens the chat for a saved number (the text goes in the box, not sent), in the app or in WhatsApp Web.</summary>
    async Task WaOpenChatAsync(string phoneDigits, string? text = null)
    {
        if (!UseWhatsAppWeb()) { WhatsAppBridge.OpenChat(phoneDigits, text); return; }
        if (!await WhatsAppWeb.OpenChatAsync(phoneDigits, text))
        {
            Console.WriteLine("  WhatsApp Web did not come to the front in Chrome.");
            notch.Show(NotchKind.Warning, "WhatsApp Web didn't open", "Is Chrome signed in to WhatsApp Web?");
        }
    }
}
