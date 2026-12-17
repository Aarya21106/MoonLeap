using System.Diagnostics;
using global::Windows.Win32;
using global::Windows.Win32.Foundation;
using MoonLeap.Platform.Windows.Automation;
using MoonLeap.Platform.Windows.Input;

namespace MoonLeap.Platform.Windows.Apps;

/// <summary>
/// WhatsApp Web in Chrome, for people signed in there instead of the desktop app. Same rules as <see cref="WhatsAppBridge"/>:
/// keys go only to a Chrome window that shows WhatsApp, and a message is sent (Enter) only after the user said yes.
/// An open WhatsApp tab is reused: WhatsApp Web open in two tabs makes one of them ask "Use here?".
/// A WhatsApp tab hidden behind other tabs is found with Chrome's own tab search (Ctrl+Shift+A), so a second WhatsApp tab is
/// opened only when none exists (a second one would only say "WhatsApp is open in another window").
/// Keys are typed only after UI Automation confirms which box has the focus: the chat search box ("Search or start a new chat") or
/// the open chat's message box ("Type a message to Dad"), whose name also tells which chat is open. English WhatsApp names only.
/// </summary>
public static class WhatsAppWeb
{
    private const string Home = "https://web.whatsapp.com/";
    private const string SearchBox = "Search or start a new chat";
    private const string MessageBoxPrefix = "Type a message to ";
    private static DateTime openedAt = DateTime.MinValue;

    /// <summary>The window in front is Chrome showing WhatsApp Web.</summary>
    public static bool IsFocused
    {
        get
        {
            var front = PInvoke.GetForegroundWindow();
            return !front.IsNull && ChromeWindows().Any(w => w.Window == front && IsWhatsAppTitle(w.Title));
        }
    }

    /// <summary>
    /// Brings forward a WhatsApp Web tab that is already open in Chrome, in any window, even behind other tabs. Never opens one.
    /// Tabs are read from Chrome's tab strip through UI Automation and selected directly (no keystrokes). A tab that says
    /// "WhatsApp is open in another window" gets its "Use here" button pressed. False when no WhatsApp tab is open.
    /// </summary>
    public static async Task<bool> FocusOpenTabAsync()
    {
        if (IsFocused)
        {
            if (UseHereIfAsked(PInvoke.GetForegroundWindow())) await Task.Delay(2500);
            return true;
        }
        // A tab showing unread counts, "(3) WhatsApp", is the live one; a plain "WhatsApp" may be a leftover second tab.
        var tabs = WhatsAppTabs().OrderByDescending(t => t.Name.StartsWith('(')).ToList();
        foreach (var (window, index, name) in tabs)
        {
            if (!RawUia.SelectTab(window, index, name)) continue;
            WindowFocuser.FocusWindow(window);
            for (int i = 0; i < 15 && !IsFocused; i++) await Task.Delay(100);
            if (!IsFocused) continue;
            await Task.Delay(200);
            if (UseHereIfAsked(window)) await Task.Delay(2500);
            return true;
        }
        return false;
    }

    /// <summary>True when Chrome has a WhatsApp Web tab open, in any window. Reads only; nothing is focused.</summary>
    public static bool HasOpenTab()
    {
        return IsShownInAnyWindow() || WhatsAppTabs().Count > 0;
    }

    /// <summary>The names of the WhatsApp Web tabs Chrome has open (for the --whatsapp-tabs check). Reads only.</summary>
    public static IReadOnlyList<string> OpenTabNames()
    {
        return WhatsAppTabs().Select(t => t.Name).ToList();
    }

    private static bool IsShownInAnyWindow() => ChromeWindows().Any(w => IsWhatsAppTitle(w.Title));

    /// <summary>Brings WhatsApp Web forward: the tab already open if there is one, else ONE new tab. False if Chrome is missing or it never came forward.</summary>
    public static async Task<bool> BringForwardAsync()
    {
        if (await FocusOpenTabAsync()) return true;

        // Opened moments ago and still loading: wait for that tab instead of opening another one.
        if (DateTime.UtcNow - openedAt > TimeSpan.FromSeconds(30) || !HasOpenTab())
        {
            if (!OpenInChrome(Home)) return false;
            openedAt = DateTime.UtcNow;
        }
        // A cold start loads the page, then the chat list; wait for the title, then a little more for the chats.
        for (int i = 0; i < 150 && !IsFocused; i++)
        {
            await Task.Delay(100);
            if (i % 10 == 9 && await FocusOpenTabAsync()) break; // Chrome may open it without coming to the front
        }
        if (!IsFocused) return false;
        await Task.Delay(3000);
        return IsFocused;
    }

    /// <summary>Opens the chat with a phone number in the WhatsApp tab, with the text placed in the box but NOT sent.</summary>
    public static async Task<bool> OpenChatAsync(string phoneDigits, string? prefilledText = null)
    {
        var url = $"{Home}send?phone={phoneDigits}";
        if (!string.IsNullOrEmpty(prefilledText)) url += "&text=" + Uri.EscapeDataString(prefilledText);
        if (!await BringForwardAsync()) return false;
        // Navigate the WhatsApp tab itself (Ctrl+L, the address, Enter) instead of opening a second WhatsApp tab.
        KeyboardInjector.CtrlPlus('l');
        await Task.Delay(200);
        if (!IsFocused || RawUia.FocusedName() != "Address and search bar") return false; // only ever type the link into the address bar
        KeyboardInjector.TypeText(url);
        KeyboardInjector.Enter();
        // The page reloads and opens the chat: wait for the title to come back, then for the chat.
        await Task.Delay(1500);
        for (int i = 0; i < 150 && !IsFocused; i++) await Task.Delay(100);
        await Task.Delay(2500);
        return IsFocused;
    }

    /// <summary>Puts the words in WhatsApp Web's chat search box. Nothing is typed unless that box really has the focus.</summary>
    public static async Task<bool> SearchAsync(string query)
    {
        if (!await BringForwardAsync()) return false;
        var window = PInvoke.GetForegroundWindow();
        // The search box is named after its placeholder, so it loses its name while it holds text: then it is the unnamed edit box.
        if (!RawUia.FocusEdit(window, SearchBox) && !RawUia.FocusEdit(window, n => n.Length == 0)) return false;
        await Task.Delay(200);
        if (!IsFocused || !SearchBoxHasFocus()) return false;
        KeyboardInjector.CtrlPlus('a'); // replace an earlier search instead of adding to it
        KeyboardInjector.TypeText(query);
        return true;
    }

    /// <summary>Search for the name, open the top result, and type the draft (if any) into its message box. Nothing is sent.</summary>
    public static async Task<bool> OpenByNameAsync(string name, string? draft = null)
    {
        if (!await SearchAsync(name)) return false;
        await Task.Delay(1200); // let the results appear
        if (!IsFocused || !SearchBoxHasFocus()) return false;
        KeyboardInjector.Enter(); // opens the top result; it does not send anything
        for (int i = 0; i < 20 && OpenChatName() is null; i++) await Task.Delay(100);
        if (OpenChatName() is null) return false;
        return string.IsNullOrEmpty(draft) || await TypeDraftAsync(draft);
    }

    /// <summary>The focus is in the chat search box: an edit box named after the placeholder, or unnamed because it holds text. Never the message box.</summary>
    private static bool SearchBoxHasFocus()
    {
        var (name, isEdit) = RawUia.Focused();
        return isEdit && (name == SearchBox || name.Length == 0);
    }

    /// <summary>The chat whose message box has the focus ("Dad" from "Type a message to Dad"), or null when no message box has it.</summary>
    public static string? OpenChatName()
    {
        if (!IsFocused) return null;
        var focused = RawUia.FocusedName();
        return focused.StartsWith(MessageBoxPrefix, StringComparison.Ordinal) ? focused[MessageBoxPrefix.Length..].Trim() : null;
    }

    /// <summary>Types into the open chat's message box. Not sent. False if no chat is open.</summary>
    public static async Task<bool> TypeDraftAsync(string text)
    {
        if (!await FocusMessageBoxAsync()) return false;
        KeyboardInjector.TypeText(text);
        return true;
    }

    /// <summary>Presses Enter in the open chat's message box to send the draft. Only after the user said yes.</summary>
    public static async Task<bool> SendDraftAsync()
    {
        if (!await FocusMessageBoxAsync()) return false;
        KeyboardInjector.Enter();
        return true;
    }

    /// <summary>Brings WhatsApp Web forward and makes sure the open chat's message box has the focus.</summary>
    private static async Task<bool> FocusMessageBoxAsync()
    {
        if (!await BringForwardAsync()) return false;
        if (OpenChatName() is not null) return true;
        var window = PInvoke.GetForegroundWindow();
        var box = RawUia.EditNames(window).FirstOrDefault(n => n.StartsWith(MessageBoxPrefix, StringComparison.Ordinal));
        if (box is null || !RawUia.FocusEdit(window, box)) return false;
        await Task.Delay(150);
        return OpenChatName() is not null;
    }

    /// <summary>Every WhatsApp Web tab in Chrome's tab strips: its window, its position in <see cref="RawUia.TabNames"/>, and its name.</summary>
    private static List<(HWND Window, int Index, string Name)> WhatsAppTabs()
    {
        var found = new List<(HWND, int, string)>();
        foreach (var (window, title) in ChromeWindows())
        {
            if (!title.EndsWith("Google Chrome", StringComparison.OrdinalIgnoreCase)) continue;
            var names = RawUia.TabNames(window);
            for (int i = 0; i < names.Count; i++)
                if (IsWhatsAppTitle(names[i])) found.Add((window, i, names[i]));
        }
        return found;
    }

    /// <summary>On the "WhatsApp is open in another window" page, presses "Use here" so this tab takes over. True if it was pressed.</summary>
    private static bool UseHereIfAsked(HWND window) => RawUia.InvokeButton(window, "Use here") || RawUia.InvokeButton(window, "Use Here");

    private static bool OpenInChrome(string url)
    {
        var chrome = ChromeSearch.FindChrome();
        if (chrome is null) return false;
        var psi = new ProcessStartInfo(chrome) { UseShellExecute = false };
        psi.ArgumentList.Add(url);
        Process.Start(psi)?.Dispose();
        return true;
    }

    // Chrome titles its window after the active tab: "WhatsApp - Google Chrome", or "(3) WhatsApp - Google Chrome" with unread chats.
    // Only the page itself counts, not "whatsapp web - Google Search" or another site that mentions it.
    private static bool IsWhatsAppTitle(string title) =>
        System.Text.RegularExpressions.Regex.IsMatch(title, @"^(?:\(\d+\)\s*)?WhatsApp(?:\s+[-–]|$)");

    private static unsafe List<(HWND Window, string Title)> ChromeWindows()
    {
        var chromePids = new HashSet<uint>();
        foreach (var p in Process.GetProcessesByName("chrome")) { chromePids.Add((uint)p.Id); p.Dispose(); }
        var found = new List<(HWND, string)>();
        if (chromePids.Count == 0) return found;
        PInvoke.EnumWindows((hwnd, _) =>
        {
            uint pid = 0;
            PInvoke.GetWindowThreadProcessId(hwnd, &pid);
            if (!chromePids.Contains(pid) || !PInvoke.IsWindowVisible(hwnd)) return true;
            int length = PInvoke.GetWindowTextLength(hwnd);
            if (length == 0) return true;
            Span<char> buffer = stackalloc char[length + 1];
            int read = PInvoke.GetWindowText(hwnd, buffer);
            if (read > 0) found.Add((hwnd, new string(buffer[..read])));
            return true;
        }, 0);
        return found;
    }
}
