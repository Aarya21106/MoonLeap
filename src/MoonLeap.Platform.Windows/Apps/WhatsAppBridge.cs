using System.Runtime.InteropServices;
using System.Diagnostics;
using MoonLeap.Core.Apps;
using MoonLeap.Platform.Windows.Input;

namespace MoonLeap.Platform.Windows.Apps;

/// <summary>Uses WhatsApp's own whatsapp:// link, so no unofficial protocol is involved. A message is only sent (Enter) after the user confirms it.</summary>
public static partial class WhatsAppBridge
{
    /// <summary>Opens the chat; with text, the message is placed in the input box but NOT sent.</summary>
    public static void OpenChat(string phoneDigits, string? prefilledText = null)
    {
        var url = $"whatsapp://send?phone={phoneDigits}";
        if (!string.IsNullOrEmpty(prefilledText)) url += "&text=" + Uri.EscapeDataString(prefilledText);
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
    }

    /// <summary>Brings WhatsApp forward, presses Ctrl+F and types the query. Keys are sent only if WhatsApp has focus.</summary>
    public static async Task<bool> SearchAsync(AppEntry whatsApp, string query)
    {
        AppLauncher.Launch(whatsApp);
        for (int i = 0; i < 50; i++) // up to ~5 s for the window to take focus
        {
            await Task.Delay(100);
            if (IsWhatsAppFocused()) break;
        }
        if (!IsWhatsAppFocused()) return false;

        await Task.Delay(300); // let the UI settle
        KeyboardInjector.CtrlPlus('f');
        await Task.Delay(250);
        if (!IsWhatsAppFocused()) return false;
        KeyboardInjector.TypeText(query);
        return true;
    }

    /// <summary>
    /// Opens a group (or anyone without a saved number) by name: chat search, type the name, Enter opens the chat.
    /// With a draft, the text is typed into the chat's message box and left there; Enter is never pressed after it.
    /// </summary>
    public static async Task<bool> OpenByNameAsync(AppEntry whatsApp, string name, string? draft = null)
    {
        if (!await SearchAsync(whatsApp, name)) return false;
        await Task.Delay(900); // let the results appear
        if (!IsWhatsAppFocused()) return false;
        KeyboardInjector.Enter(); // opens the top result; it does not send anything
        if (string.IsNullOrEmpty(draft)) return true;

        await Task.Delay(800); // wait for the chat to open and take focus
        if (!IsWhatsAppFocused()) return false;
        KeyboardInjector.TypeText(draft);
        return true;
    }

    /// <summary>Types the message into the open chat's box (WhatsApp is brought forward first if needed). It is not sent.</summary>
    public static async Task<bool> TypeDraftAsync(AppEntry whatsApp, string text)
    {
        if (!IsWhatsAppFocused())
        {
            AppLauncher.Launch(whatsApp);
            for (int i = 0; i < 30 && !IsWhatsAppFocused(); i++) await Task.Delay(100);
            if (!IsWhatsAppFocused()) return false;
            await Task.Delay(300);
        }
        KeyboardInjector.TypeText(text);
        return true;
    }

    /// <summary>Presses Enter in WhatsApp to send the drafted message. Only done after the user said yes, and only if WhatsApp has focus (it is brought forward first if not).</summary>
    public static async Task<bool> SendDraftAsync(AppEntry whatsApp)
    {
        if (!IsWhatsAppFocused())
        {
            AppLauncher.Launch(whatsApp);
            for (int i = 0; i < 30 && !IsWhatsAppFocused(); i++) await Task.Delay(100);
            if (!IsWhatsAppFocused()) return false;
            await Task.Delay(300);
        }
        KeyboardInjector.Enter();
        return true;
    }

    [LibraryImport("shlwapi.dll", EntryPoint = "AssocQueryStringW", StringMarshalling = StringMarshalling.Utf16)]
    private static unsafe partial int AssocQueryString(uint flags, int str, string assoc, string? extra, char* output, ref uint length);

    /// <summary>The app Windows would open for a protocol such as ms-voip-call, or null if none is set.</summary>
    public static unsafe string? ProtocolHandlerName(string scheme)
    {
        const uint IsProtocol = 0x1000; const int FriendlyAppName = 4;
        char* buffer = stackalloc char[512];
        uint length = 512;
        return AssocQueryString(IsProtocol, FriendlyAppName, scheme, "open", buffer, ref length) == 0 ? new string(buffer) : null;
    }

    /// <summary>True when Windows sends WhatsApp's call links to WhatsApp itself, so a call never lands in another app.</summary>
    public static bool CallsGoToWhatsApp(bool video) =>
        ProtocolHandlerName(video ? "ms-voip-video" : "ms-voip-call")?.Contains("whatsapp", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>
    /// Starts a WhatsApp voice or video call through the ms-voip-call / ms-voip-video links WhatsApp registers with Windows.
    /// This rings the person: call it only after the user said yes. Returns false if Windows would not hand the link to WhatsApp.
    /// </summary>
    public static bool StartCall(string phoneDigits, bool video)
    {
        if (!CallsGoToWhatsApp(video)) return false;
        var url = (video ? "ms-voip-video:" : "ms-voip-call:") + "+" + phoneDigits.TrimStart('+');
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
        return true;
    }

    /// <summary>True when WhatsApp has the foreground, so a chat that is open there would receive typed text.</summary>
    public static bool IsFocused => IsWhatsAppFocused();

    private static bool IsWhatsAppFocused() =>
        KeyboardInjector.ForegroundProcessName()?.Contains("whatsapp", StringComparison.OrdinalIgnoreCase) == true;
}
