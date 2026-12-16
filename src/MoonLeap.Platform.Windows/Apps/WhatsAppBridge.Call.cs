using MoonLeap.Core.Apps;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Accessibility;

namespace MoonLeap.Platform.Windows.Apps;

/// <summary>
/// Calls the way a person does: with the chat open, press the Voice call / Video call button in its header (accessibility Invoke,
/// not a coordinate click). The ms-voip-call link alone only raises WhatsApp's "Start voice call?" dialog, so it is a fallback.
/// Button names are the English ones; another WhatsApp language will not match and falls back to the link.
/// </summary>
public static partial class WhatsAppBridge
{
    private const string VoiceButton = "Voice call";
    private const string VideoButton = "Video call";
    private static readonly Lazy<IUIAutomation> LazyUi = new(() => (IUIAutomation)new CUIAutomation());
    private static IUIAutomation Ui => LazyUi.Value;

    public enum CallResult { Placed, NoButton, WrongChat }

    /// <summary>The name of the chat in front, read from the header text beside the call buttons; null if WhatsApp or its header is not readable.</summary>
    public static string? OpenChatName()
    {
        try { return ReadHeader(ForegroundRoot(), out _); }
        catch (Exception) { return null; }
    }

    /// <summary>Waits until the header names a different chat than <paramref name="before"/> (or, when it is the same, one matching <paramref name="expected"/>). Returns that name, or null on timeout.</summary>
    public static async Task<string?> WaitForChatAsync(string? before, Func<string, bool> matchesExpected, int timeoutMs = 7000)
    {
        for (int waited = 0; waited < timeoutMs; waited += 250)
        {
            var now = OpenChatName();
            if (now is not null && (!string.Equals(now, before, StringComparison.Ordinal) || matchesExpected(now))) return now;
            await Task.Delay(250);
        }
        return null;
    }

    /// <summary>
    /// Presses the header call button of the chat named <paramref name="chat"/>, then Call on WhatsApp's confirmation dialog if one appears.
    /// Rings the person: only after the user said yes. Refuses if the chat on screen is no longer <paramref name="chat"/>.
    /// </summary>
    public static async Task<CallResult> PlaceCallAsync(AppEntry whatsApp, string chat, bool video)
    {
        if (!IsWhatsAppFocused())
        {
            AppLauncher.Launch(whatsApp);
            for (int i = 0; i < 30 && !IsWhatsAppFocused(); i++) await Task.Delay(100);
        }
        var root = ForegroundRoot();
        if (root is null) return CallResult.NoButton;
        if (!string.Equals(ReadHeader(root, out _), chat, StringComparison.Ordinal)) return CallResult.WrongChat;
        var button = FindButton(root, video ? VideoButton : VoiceButton);
        if (button is null || !Invoke(button)) return CallResult.NoButton;
        await DismissCallDialogAsync();
        return CallResult.Placed;
    }

    /// <summary>If WhatsApp shows its "Start call?" prompt (a Call button next to Cancel), presses Call. Does nothing when no prompt appears.</summary>
    public static async Task DismissCallDialogAsync()
    {
        for (int i = 0; i < 12; i++)
        {
            await Task.Delay(250);
            var root = ForegroundRoot();
            if (root is null) continue;
            var buttons = Descendants(root).Where(e => IsButton(e)).ToList();
            var cancel = buttons.Any(b => NameOf(b) == "Cancel");
            var call = buttons.FirstOrDefault(b => NameOf(b) == "Call");
            if (cancel && call is not null) { Invoke(call); return; }
        }
    }

    private static IUIAutomationElement? ForegroundRoot()
    {
        if (!IsWhatsAppFocused()) return null;
        var hwnd = PInvoke.GetForegroundWindow();
        return hwnd.IsNull ? null : Ui.ElementFromHandle(hwnd);
    }

    private static IUIAutomationElement? FindButton(IUIAutomationElement root, string name) =>
        Descendants(root).FirstOrDefault(e => IsButton(e) && NameOf(e) == name);

    /// <summary>The header title: the text element left of the call buttons, on the same row.</summary>
    private static string? ReadHeader(IUIAutomationElement? root, out IUIAutomationElement? anchor)
    {
        anchor = null;
        if (root is null) return null;
        var all = Descendants(root).ToList();
        anchor = all.FirstOrDefault(e => IsButton(e) && NameOf(e) == VoiceButton) ?? all.FirstOrDefault(e => IsButton(e) && NameOf(e) == VideoButton);
        if (anchor is null) return null;
        var row = anchor.CurrentBoundingRectangle;
        return all
            .Where(e => e.CurrentControlType == UIA_CONTROLTYPE_ID.UIA_TextControlTypeId && NameOf(e).Length > 0)
            .Select(e => (e, r: e.CurrentBoundingRectangle))
            .Where(t => t.r.right <= row.left + 2 && t.r.top < row.bottom && t.r.bottom > row.top)
            .OrderBy(t => t.r.left).ThenBy(t => t.r.top)
            .Select(t => NameOf(t.e))
            .FirstOrDefault();
    }

    private static IEnumerable<IUIAutomationElement> Descendants(IUIAutomationElement root)
    {
        var found = root.FindAll(TreeScope.TreeScope_Descendants, Ui.ControlViewCondition);
        for (int i = 0; i < found.Length; i++) yield return found.GetElement(i);
    }

    private static bool IsButton(IUIAutomationElement e) => e.CurrentControlType == UIA_CONTROLTYPE_ID.UIA_ButtonControlTypeId;
    private static string NameOf(IUIAutomationElement e) { var b = e.CurrentName; try { return b.ToString().Trim(); } finally { PInvoke.SysFreeString(b); } }

    private static bool Invoke(IUIAutomationElement e)
    {
        try
        {
            if (e.GetCurrentPattern(UIA_PATTERN_ID.UIA_InvokePatternId) is not IUIAutomationInvokePattern invoke) return false;
            invoke.Invoke();
            return true;
        }
        catch (Exception) { return false; }
    }
}
