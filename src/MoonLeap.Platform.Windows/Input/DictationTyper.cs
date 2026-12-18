using MoonLeap.Core.Dictation;
using MoonLeap.Platform.Windows.Automation;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Input.KeyboardAndMouse;
using Windows.Win32.UI.WindowsAndMessaging;

namespace MoonLeap.Platform.Windows.Input;

/// <summary>Why dictated text was or was not typed.</summary>
public enum TypeOutcome { Typed, WindowChanged, NoTextField, PasswordField, ReadOnlyField }

/// <summary>
/// Types dictation where the cursor is, safely: only into the window that was in front when the user started speaking, only into a
/// writable text field, never into a password field. Keys already sent cannot be taken back once the app has them queued, so text
/// goes one character at a time: the checks run before every character, with a short pause after it so the app has handled it
/// before the next check. A focus change half-way (a click elsewhere, a password prompt popping up) therefore stops the typing
/// within a character instead of sending the rest somewhere else. Newlines are Shift+Enter, which never sends in chat apps.
/// Unicode key events are used, so the clipboard is never touched and any keyboard layout works.
/// </summary>
public static unsafe class DictationTyper
{
    // After each character, so the app has handled it before the next check. Thread.Sleep would round this up to the 15.6 ms
    // system tick (a 100-character sentence would take 1.6 s), so it is a short yielding wait instead.
    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(2);

    private static void PauseBriefly()
    {
        var until = System.Diagnostics.Stopwatch.GetTimestamp() + (long)(Pause.TotalSeconds * System.Diagnostics.Stopwatch.Frequency);
        while (System.Diagnostics.Stopwatch.GetTimestamp() < until) Thread.Yield();
    }

    /// <summary>The window in front now (pass it back as the expected window).</summary>
    public static unsafe nint Foreground() => (nint)PInvoke.GetForegroundWindow().Value;

    /// <summary>Whether text may be typed into the focused field of <paramref name="expectedWindow"/> right now.</summary>
    public static TypeOutcome Check(nint expectedWindow)
    {
        if (expectedWindow == 0 || Foreground() != expectedWindow) return TypeOutcome.WindowChanged;
        if (Win32FocusIsPassword(expectedWindow)) return TypeOutcome.PasswordField;
        var field = RawUia.FocusedFieldInfo();
        if (field is null) return TypeOutcome.NoTextField;
        if (field.IsPassword) return TypeOutcome.PasswordField;
        return field.ControlType switch
        {
            RawUia.ControlTypeEditId => field.ValueReadOnly == true ? TypeOutcome.ReadOnlyField : TypeOutcome.Typed,
            // A document is a text editor (Notepad, Word) only when it says it can be written; a web page that merely has the focus
            // says it is read-only, and typing there would trigger the site's keyboard shortcuts.
            RawUia.ControlTypeDocumentId => field.ValueReadOnly == false ? TypeOutcome.Typed : TypeOutcome.ReadOnlyField,
            _ => TypeOutcome.NoTextField,
        };
    }

    /// <summary>Types the pieces. Returns the outcome and how many characters went in (for "scratch that").</summary>
    public static (TypeOutcome Outcome, int Typed) Type(IReadOnlyList<DictationPiece> pieces, nint expectedWindow)
    {
        int typed = 0;
        foreach (var piece in pieces)
        {
            if (piece.Kind == DictationPieceKind.Text)
            {
                var text = piece.Text;
                for (int at = 0; at < text.Length;)
                {
                    var check = Check(expectedWindow);
                    if (check != TypeOutcome.Typed) return (check, typed);
                    int length = char.IsHighSurrogate(text[at]) && at + 1 < text.Length ? 2 : 1; // a surrogate pair goes together
                    // Real key presses where the keyboard layout has the character (Unicode events otherwise), about 15 ms apart:
                    // Windows 11 Notepad garbles fast Unicode key events ("phase six" came out as "sssse xxx" at 2 ms).
                    KeyboardInjector.TypeCharAsKey(text.Substring(at, length), expectedWindow);
                    typed += length;
                    at += length;
                    Thread.Sleep(10);
                }
            }
            else
            {
                var check = Check(expectedWindow);
                if (check != TypeOutcome.Typed) return (check, typed);
                int lines = piece.Kind == DictationPieceKind.NewParagraph ? 2 : 1;
                for (int i = 0; i < lines; i++) { KeyboardInjector.ShiftEnter(); PauseBriefly(); }
                typed += lines;
            }
        }
        return (TypeOutcome.Typed, typed);
    }

    /// <summary>Removes the last <paramref name="count"/> characters typed ("scratch that"), with the same checks.</summary>
    public static TypeOutcome Erase(int count, nint expectedWindow)
    {
        var check = Check(expectedWindow);
        if (check != TypeOutcome.Typed || count <= 0) return check;
        KeyboardInjector.Backspace(Math.Min(count, 5000));
        return TypeOutcome.Typed;
    }

    /// <summary>Presses Enter ("send it"), with the same checks.</summary>
    public static TypeOutcome PressEnter(nint expectedWindow)
    {
        var check = Check(expectedWindow);
        if (check == TypeOutcome.Typed) KeyboardInjector.Enter();
        return check;
    }

    // Classic Win32 edit boxes mark password fields with ES_PASSWORD; checked as well as UI Automation's IsPassword.
    private static unsafe bool Win32FocusIsPassword(nint window)
    {
        uint thread = PInvoke.GetWindowThreadProcessId((HWND)window, null);
        var info = new GUITHREADINFO { cbSize = (uint)sizeof(GUITHREADINFO) };
        if (!PInvoke.GetGUIThreadInfo(thread, ref info) || info.hwndFocus.IsNull) return false;
        Span<char> name = stackalloc char[64];
        fixed (char* p = name)
        {
            int length = PInvoke.GetClassName(info.hwndFocus, p, name.Length);
            var cls = new string(p, 0, Math.Max(0, length));
            if (!cls.Contains("edit", StringComparison.OrdinalIgnoreCase)) return false;
        }
        const nint EsPassword = 0x20;
        return (PInvoke.GetWindowLongPtr(info.hwndFocus, WINDOW_LONG_PTR_INDEX.GWL_STYLE) & EsPassword) != 0;
    }
}
