using MoonLeap.Core.Agent;
using MoonLeap.Core.Safety;
using MoonLeap.Platform.Windows.Input;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.HiDpi;

namespace MoonLeap.Platform.Windows.Automation;

/// <summary>
/// Carries out <see cref="AgentCommand"/>s on the real screen (Phase 6). Keys go to the window in front with SendInput; clicks use UI
/// Automation patterns in Background mode (the pointer stays still) and a real click at the element's centre in Drive mode; text is
/// typed with the same checks as dictation (the window in front, a writable field, never a password field). Every action passes
/// <see cref="SafetyGate"/> first: Deny is Refused and Confirm is NeedsConfirmation, both without acting, unless the caller already
/// asked the user (<see cref="ExecuteConfirmedAsync"/>). An element is found again in the live tree before it is used; one that moved
/// or changed its name is StaleTarget. MoonLeap never takes the focus, so the window in front is the one the user meant.
/// </summary>
public sealed class WindowsScreenActor : IConfirmingScreenActor
{
    /// <summary>How long a shortcut that moves the focus (Ctrl+T, Ctrl+L, Ctrl+F) may take before typing gives up.</summary>
    private static readonly TimeSpan FocusWait = TimeSpan.FromMilliseconds(700);
    /// <summary>Push-to-talk's Ctrl+Win may still be held when a command arrives: Ctrl+T would become Win+Ctrl+T.</summary>
    private static readonly TimeSpan ModifierWait = TimeSpan.FromMilliseconds(600);

    /// <summary>What this actor typed since its last Enter, so the gate judges a split command whole (see <see cref="TypedLineTracker"/>).</summary>
    public TypedLineTracker Line { get; } = new();

    /// <summary>An optional brain risk decider for mutating agent actions (2.5 s cap, then the offline heuristic). Null: heuristic only.</summary>
    public IRiskDecider? RiskDecider { get; init; }

    // The actor whose command is running on this thread (Act runs synchronously inside one Task.Run).
    [ThreadStatic] private static WindowsScreenActor? current;

    public Task<UiSnapshot?> PerceiveAsync(CancellationToken ct) => Task.Run(() => UiaSnapshotReader.CaptureForeground(), ct);

    public Task<ActResult> ExecuteAsync(AgentCommand command, UiSnapshot? snapshot, ActionOrigin origin, ActMode mode, CancellationToken ct) =>
        RunAsync(this, command, snapshot, origin, mode, confirmed: false, ct);

    /// <summary>The same, after the user said yes to the gate's question: Confirm now goes ahead (Deny is still refused).</summary>
    public Task<ActResult> ExecuteConfirmedAsync(AgentCommand command, UiSnapshot? snapshot, ActionOrigin origin, ActMode mode, CancellationToken ct) =>
        RunAsync(this, command, snapshot, origin, mode, confirmed: true, ct);

    private static async Task<ActResult> RunAsync(WindowsScreenActor self, AgentCommand command, UiSnapshot? snapshot, ActionOrigin origin, ActMode mode, bool confirmed, CancellationToken ct)
    {
        if (ct.IsCancellationRequested) return new ActResult(ActStatus.Cancelled, "cancelled");
        switch (command)
        {
            case WaitCommand w:
                try { await Task.Delay(Math.Clamp(w.Milliseconds, 0, CommandGrammar.MaxWaitMs), ct); }
                catch (OperationCanceledException) { return new ActResult(ActStatus.Cancelled, "cancelled"); }
                return new ActResult(ActStatus.Done, $"waited {w.Milliseconds} ms");
            case OpenCommand:
                return new ActResult(ActStatus.Failed, "use reflex");
            case PointCommand p:
                return new ActResult(ActStatus.Done, $"pointed at #{p.Ref}");
            case SayCommand s:
                return new ActResult(ActStatus.Done, s.Text);
            case DoneCommand d:
                return new ActResult(ActStatus.Done, d.Summary);
            case FailCommand f:
                return new ActResult(ActStatus.Failed, f.Reason);
            case null:
                return new ActResult(ActStatus.Failed, "no command");
        }
        try
        {
            return await Task.Run(() =>
            {
                current = self;
                try { return WithPhysicalPixels(() => Act(command, snapshot, origin, mode, confirmed, ct)); }
                finally { current = null; }
            }, ct);
        }
        catch (OperationCanceledException) { return new ActResult(ActStatus.Cancelled, "cancelled"); }
        catch (Exception ex) { return new ActResult(ActStatus.Failed, ex.Message); }
    }

    private static ActResult Act(AgentCommand command, UiSnapshot? snapshot, ActionOrigin origin, ActMode mode, bool confirmed, CancellationToken ct) => command switch
    {
        PressCommand p => Press(p, snapshot, origin, mode, confirmed, ct),
        TypeCommand t => Type(t, snapshot, origin, mode, confirmed, ct),
        ClickCommand c => Click(c, snapshot, origin, mode, confirmed),
        ScrollCommand s => Scroll(s, snapshot, mode),
        _ => new ActResult(ActStatus.Failed, "unknown command"),
    };

    // ---- keys ----

    private static ActResult Press(PressCommand p, UiSnapshot? snapshot, ActionOrigin origin, ActMode mode, bool confirmed, CancellationToken ct)
    {
        if (CommandGrammar.NormalizeKeys(p.Keys) is not { } keys) return new ActResult(ActStatus.Failed, $"unknown keys \"{p.Keys}\"");
        var window = Foreground();
        var (cls, process, title) = WindowFacts(window);
        if (Gate(new ActionRecord(ActionKind.PressKeys, AppOf(snapshot), keys, origin, mode, WindowClass: cls, Process: process, WindowTitle: title,
            Focus: FocusKind()), confirmed) is { } stop) return stop;
        if (snapshot is not null && snapshot.WindowHandle != 0 && snapshot.WindowHandle != window)
            return new ActResult(ActStatus.StaleTarget, "a different window is in front now");
        if (DeletesFiles(keys) && IsShellWindow(window))
            return new ActResult(ActStatus.Refused, "Delete keys are never pressed in File Explorer or on the desktop.");
        if (mode == ActMode.DryRun) return new ActResult(ActStatus.Done, $"would press {keys}");
        // Only the modifiers the chord does not use are waited for: a Ctrl still down from Ctrl+Win is the Ctrl of "ctrl+t" too.
        if (!WaitForModifiersUp(ct, keys)) return new ActResult(ActStatus.Failed, "a modifier key is still held down: let go of it and say it again");
        if (Foreground() != window) return new ActResult(ActStatus.StaleTarget, "the window in front changed");
        return KeyboardInjector.Press(keys) ? new ActResult(ActStatus.Done, $"pressed {keys}") : new ActResult(ActStatus.Failed, $"could not press {keys}");
    }

    private static bool DeletesFiles(string keys) =>
        keys.Split('+') is var parts && parts[^1] is "delete" or "backspace";

    // File Explorer's windows and the desktop: Delete there recycles files, Backspace goes up a folder.
    private static unsafe bool IsShellWindow(nint window)
    {
        if (window == 0) return false;
        Span<char> buffer = stackalloc char[64];
        fixed (char* b = buffer)
        {
            int n = PInvoke.GetClassName((HWND)window, b, buffer.Length);
            var cls = new string(b, 0, Math.Max(0, n));
            return cls is "CabinetWClass" or "ExploreWClass" or "Progman" or "WorkerW";
        }
    }

    /// <summary>Waits (up to <see cref="ModifierWait"/>) until no modifier key is held that the chord does not use; false if one still is.</summary>
    private static bool WaitForModifiersUp(CancellationToken ct, string? chord = null)
    {
        var parts = chord is null ? [] : chord.Split('+');
        bool ctrlOk = parts.Contains("ctrl"), shiftOk = parts.Contains("shift"), altOk = parts.Contains("alt"), winOk = parts.Contains("win");
        var until = DateTime.UtcNow + ModifierWait;
        while (true)
        {
            bool held = (!ctrlOk && Held(0x11)) || (!shiftOk && Held(0x10)) || (!altOk && Held(0x12)) || (!winOk && (Held(0x5B) || Held(0x5C)));
            if (!held) return true;
            if (DateTime.UtcNow >= until || ct.IsCancellationRequested) return false;
            Thread.Sleep(15);
        }
    }

    private static bool Held(int vk) => (PInvoke.GetAsyncKeyState(vk) & 0x8000) != 0;

    // ---- typing ----

    private static ActResult Type(TypeCommand t, UiSnapshot? snapshot, ActionOrigin origin, ActMode mode, bool confirmed, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(t.Text) || t.Text.Length > CommandGrammar.MaxTextLength) return new ActResult(ActStatus.Failed, "nothing to type");
        LiveElement? live = null;
        try
        {
            if (t.Ref is { } reference)
            {
                if (snapshot?.Find(reference) is not { } element) return new ActResult(ActStatus.NotFound, $"#{reference} is not on the screen");
                if (element.IsPassword) return new ActResult(ActStatus.Refused, "MoonLeap never reads or types into password fields.");
                var (cls, process, title) = WindowFacts((nint)snapshot.WindowHandle);
                if (Gate(new ActionRecord(ActionKind.TypeText, AppOf(snapshot), t.Text, origin, mode, element.IsPassword,
                    WindowClass: cls, Process: process, WindowTitle: title), confirmed) is { } stop) return stop;
                live = UiaActions.FindAgain((nint)snapshot.WindowHandle, element);
                if (live is null) return new ActResult(ActStatus.StaleTarget, $"#{reference} \"{element.Name}\" is not there any more");
                if (live.Value.IsPassword) return new ActResult(ActStatus.Refused, "MoonLeap never reads or types into password fields.");
                if (mode == ActMode.DryRun) return new ActResult(ActStatus.Done, $"would type into #{reference}");
                if (mode == ActMode.Background)
                    return UiaActions.SetValue(live.Value.Pointer, t.Text)
                        ? new ActResult(ActStatus.Done, $"set #{reference} to the text")
                        : new ActResult(ActStatus.Failed, $"#{reference} does not take text without the keyboard");
                if (Foreground() != snapshot.WindowHandle) return new ActResult(ActStatus.StaleTarget, "a different window is in front now");
                if (!UiaActions.Focus(live.Value.Pointer)) return new ActResult(ActStatus.Failed, $"could not put the cursor in #{reference}");
            }
            else
            {
                // No element: the text goes wherever the focus is, so the window in front must still be the one the brain saw.
                var front = Foreground();
                if (snapshot is not null && snapshot.WindowHandle != 0 && snapshot.WindowHandle != front)
                    return new ActResult(ActStatus.StaleTarget, "a different window is in front now");
                var (cls, process, title) = WindowFacts(front);
                if (Gate(new ActionRecord(ActionKind.TypeText, AppOf(snapshot), t.Text, origin, mode,
                    WindowClass: cls, Process: process, WindowTitle: title), confirmed) is { } stop) return stop;
                if (mode == ActMode.DryRun) return new ActResult(ActStatus.Done, "would type where the cursor is");
            }

            var window = Foreground();
            WaitForModifiersUp(ct);
            // A shortcut just before (Ctrl+T, Ctrl+L, Ctrl+F) moves the focus a moment later: wait for a text field.
            var check = TypeOutcome.NoTextField;
            var until = DateTime.UtcNow + FocusWait;
            while (!ct.IsCancellationRequested)
            {
                check = DictationTyper.Check(window);
                if (check is TypeOutcome.Typed or TypeOutcome.PasswordField or TypeOutcome.WindowChanged || DateTime.UtcNow >= until) break;
                Thread.Sleep(25);
            }
            if (check == TypeOutcome.PasswordField) return new ActResult(ActStatus.Refused, "MoonLeap never reads or types into password fields.");
            if (check != TypeOutcome.Typed) return new ActResult(ActStatus.Failed, Why(check));
            var (outcome, typed, user) = TypeSlowly(t.Text, window, ct);
            if (user) return new ActResult(ActStatus.Cancelled, $"stopped after {typed} characters: you took over (a modifier key is held)");
            return outcome switch
            {
                TypeOutcome.Typed => new ActResult(ActStatus.Done, $"typed {typed} characters"),
                TypeOutcome.PasswordField => new ActResult(ActStatus.Refused, $"stopped after {typed} characters: a password field"),
                _ => new ActResult(ActStatus.Failed, $"stopped after {typed} characters: {Why(outcome)}"),
            };
        }
        finally { if (live is { } l) UiaActions.Release(l.Pointer); }
    }

    /// <summary>
    /// One character at a time with dictation's checks before each (same window, writable field, not a password), sent as the real
    /// key where the layout has one (see <see cref="KeyboardInjector.TypeCharAsKey"/>), paced at the system tick (~15 ms). A URL or
    /// a search is short, so the pace costs well under a second.
    /// </summary>
    private static (TypeOutcome Outcome, int Typed, bool User) TypeSlowly(string text, nint window, CancellationToken ct)
    {
        int typed = 0;
        for (int at = 0; at < text.Length;)
        {
            if (ct.IsCancellationRequested) return (TypeOutcome.WindowChanged, typed, false);
            // Takeover: another window in front, or the user holding Shift, Ctrl, Alt or Win, stops the line before the next character.
            // MoonLeap's own Shift goes down and up inside one SendInput, so a held modifier here is the user's.
            if (Foreground() != window) return (TypeOutcome.WindowChanged, typed, false);
            if (Held(0x10) || Held(0x11) || Held(0x12) || Held(0x5B) || Held(0x5C)) return (TypeOutcome.WindowChanged, typed, true);
            var check = DictationTyper.Check(window);
            if (check != TypeOutcome.Typed) return (check, typed, false);
            int length = char.IsHighSurrogate(text[at]) && at + 1 < text.Length ? 2 : 1;
            var piece = text.Substring(at, length);
            if (piece is "\n" or "\r") { if (piece == "\n") KeyboardInjector.ShiftEnter(); }
            else KeyboardInjector.TypeCharAsKey(piece, window);
            typed += length;
            at += length;
            Thread.Sleep(10);
        }
        return (TypeOutcome.Typed, typed, false);
    }

    private static string Why(TypeOutcome outcome) => outcome switch
    {
        TypeOutcome.WindowChanged => "the window in front changed",
        TypeOutcome.ReadOnlyField => "the field in front is read-only",
        TypeOutcome.PasswordField => "a password field",
        _ => "no text box has the cursor",
    };

    // ---- clicks ----

    private static ActResult Click(ClickCommand c, UiSnapshot? snapshot, ActionOrigin origin, ActMode mode, bool confirmed)
    {
        if (snapshot?.Find(c.Ref) is not { } element) return new ActResult(ActStatus.NotFound, $"#{c.Ref} is not on the screen");
        var label = element.Name.Length > 0 ? element.Name : element.Role;
        var (cls, process, title) = WindowFacts((nint)snapshot.WindowHandle);
        if (Gate(new ActionRecord(ActionKind.Click, AppOf(snapshot), label, origin, mode, element.IsPassword, WindowClass: cls, Process: process,
            WindowTitle: title, Context: DialogText(snapshot, cls)), confirmed) is { } stop) return stop;
        var found = UiaActions.FindAgain((nint)snapshot.WindowHandle, element);
        if (found is not { } live) return new ActResult(ActStatus.StaleTarget, $"#{c.Ref} \"{label}\" is not there any more");
        try
        {
            if (!live.Enabled) return new ActResult(ActStatus.Failed, $"\"{label}\" is greyed out");
            if (mode == ActMode.DryRun) return new ActResult(ActStatus.Done, $"would click \"{label}\"");
            if (mode == ActMode.Background)
            {
                if (c.Right) return new ActResult(ActStatus.Failed, "a right click needs Drive mode");
                return UiaActions.Press(live.Pointer) is { } how
                    ? new ActResult(ActStatus.Done, $"pressed \"{label}\" ({how})")
                    : new ActResult(ActStatus.Failed, $"\"{label}\" cannot be pressed without the mouse");
            }
            if (Foreground() != snapshot.WindowHandle) return new ActResult(ActStatus.StaleTarget, "a different window is in front now");
            if (live.Width <= 0 || live.Height <= 0) return new ActResult(ActStatus.Failed, $"\"{label}\" is not visible");
            MouseInjector.Click(live.CenterX, live.CenterY, c.Right, c.Double);
            return new ActResult(ActStatus.Done, $"{(c.Double ? "double clicked" : c.Right ? "right clicked" : "clicked")} \"{label}\"");
        }
        finally { UiaActions.Release(live.Pointer); }
    }

    // ---- scrolling ----

    // Scrolling changes nothing in the app, so it has no safety kind of its own; the gate is about keys, clicks and text.
    private static ActResult Scroll(ScrollCommand s, UiSnapshot? snapshot, ActMode mode)
    {
        var direction = s.Direction.ToLowerInvariant();
        if (direction is not ("up" or "down" or "left" or "right")) return new ActResult(ActStatus.Failed, $"cannot scroll \"{s.Direction}\"");
        int notches = Math.Clamp(s.Amount, 1, CommandGrammar.MaxScroll);
        if (mode == ActMode.DryRun) return new ActResult(ActStatus.Done, $"would scroll {direction} {notches}");
        int x, y;
        if (s.Ref is { } reference)
        {
            if (snapshot?.Find(reference) is not { } element) return new ActResult(ActStatus.NotFound, $"#{reference} is not on the screen");
            if (UiaActions.FindAgain((nint)snapshot.WindowHandle, element) is not { } live) return new ActResult(ActStatus.StaleTarget, $"#{reference} is not there any more");
            try
            {
                if (mode == ActMode.Background)
                    return UiaActions.Scroll(live.Pointer, direction, notches)
                        ? new ActResult(ActStatus.Done, $"scrolled {direction}")
                        : new ActResult(ActStatus.Failed, $"#{reference} cannot be scrolled without the mouse");
                (x, y) = (live.CenterX, live.CenterY);
            }
            finally { UiaActions.Release(live.Pointer); }
        }
        else
        {
            var window = snapshot?.WindowHandle is > 0 and var h ? (nint)h : Foreground();
            // The wheel goes to whatever is under the point: the window the words were heard in must still be in front.
            if (mode == ActMode.Drive && snapshot?.WindowHandle is > 0 && Foreground() != window)
                return new ActResult(ActStatus.StaleTarget, "a different window is in front now");
            if (window == 0 || !PInvoke.GetWindowRect((HWND)window, out var r)) return new ActResult(ActStatus.Failed, "no window to scroll");
            (x, y) = ((r.left + r.right) / 2, (r.top + r.bottom) / 2);
        }
        bool horizontal = direction is "left" or "right";
        MouseInjector.Wheel(x, y, direction is "up" or "left" ? notches : -notches, horizontal);
        return new ActResult(ActStatus.Done, $"scrolled {direction}");
    }

    // ---- helpers ----

    private static ActResult? Gate(ActionRecord action, bool confirmed)
    {
        var self = current;
        if (self is not null && action.Kind == ActionKind.TypeText)
        {
            var (line, overflow) = self.Line.Preview(action.Detail);
            action = action with { Line = line, LineOverflow = overflow };
        }
        else if (self is not null && action.Kind == ActionKind.PressKeys)
        {
            var (line, overflow) = self.Line.Pending;
            action = action with { Line = line, LineOverflow = overflow };
        }
        var verdict = SafetyGate.Evaluate(action);
        // The risk decider (offline heuristic, or a brain with a 2.5 s cap) for an agent's clicks, typing and keys. A confirmed action
        // was already asked; a score never lowers Deny or Confirm. Act runs on a pool thread with no synchronization context.
        if (verdict.Allowed && !confirmed && RiskCheck.Applies(action))
            verdict = RiskCheck.DecideAsync(verdict, action, self?.RiskDecider, CancellationToken.None).GetAwaiter().GetResult();
        // Remembered as soon as it may go ahead (even if acting then fails): the line errs towards being longer, never shorter.
        if (self is not null && action.Mode != ActMode.DryRun && !verdict.Denied && (confirmed || verdict.Allowed))
        {
            if (action.Kind == ActionKind.TypeText) self.Line.Typed(action.Detail);
            else if (action.Kind == ActionKind.PressKeys) self.Line.Pressed(action.Detail);
        }
        if (verdict.Denied) return new ActResult(ActStatus.Refused, verdict.Reason);
        if (verdict.NeedsConfirmation && !confirmed) return new ActResult(ActStatus.NeedsConfirmation, verdict.Reason);
        return null;
    }

    private static string AppOf(UiSnapshot? snapshot) =>
        snapshot is { App.Length: > 0 } ? snapshot.App : KeyboardInjector.ForegroundProcessName() ?? "the window in front";

    private static nint Foreground() => DictationTyper.Foreground();

    /// <summary>The window's class, owning process and title, for the gate's terminal and Run-box checks. Empty strings when unknown.</summary>
    private static unsafe (string Class, string Process, string Title) WindowFacts(nint window)
    {
        if (window == 0) return ("", "", "");
        Span<char> buffer = stackalloc char[256];
        string cls, title;
        fixed (char* b = buffer)
        {
            cls = new string(b, 0, Math.Max(0, PInvoke.GetClassName((HWND)window, b, buffer.Length)));
            title = new string(b, 0, Math.Max(0, PInvoke.GetWindowText((HWND)window, b, buffer.Length)));
        }
        string process = "";
        uint pid;
        if (PInvoke.GetWindowThreadProcessId((HWND)window, &pid) != 0 && pid != 0)
        {
            try { using var p = System.Diagnostics.Process.GetProcessById((int)pid); process = p.ProcessName; }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { }
        }
        return (cls, process, title);
    }

    /// <summary>
    /// What has the keyboard focus right now, for the gate's Enter check: "address" or "search" (a box that only goes somewhere),
    /// "edit" (any other writable text box: Enter may send), "other" (not a text box), or null when UI Automation cannot tell.
    /// </summary>
    private static string? FocusKind()
    {
        if (RawUia.FocusedFieldInfo() is not { } field) return null;
        if (field.ControlType is not (RawUia.ControlTypeEditId or RawUia.ControlTypeDocumentId) || field.ValueReadOnly == true) return "other";
        var name = RawUia.FocusedName().ToLowerInvariant();
        if (name.Contains("address", StringComparison.Ordinal) || name.Contains("url", StringComparison.Ordinal)
            || name.Contains("location", StringComparison.Ordinal)) return "address";
        if (name.Contains("search", StringComparison.Ordinal) || name.Contains("find", StringComparison.Ordinal)) return "search";
        return "edit";
    }

    /// <summary>A standard dialog's title and text (what its OK would agree to); null for any other window.</summary>
    private static string? DialogText(UiSnapshot snapshot, string cls)
    {
        if (cls != "#32770") return null;
        var text = snapshot.Title + " " + string.Join(' ', snapshot.Elements.Where(e => e.Role == "text").Select(e => e.Name));
        return text.Length > 1000 ? text[..1000] : text;
    }

    // UI Automation reports physical pixels to a per-monitor aware thread, which is what SendInput's absolute moves use.
    private static T WithPhysicalPixels<T>(Func<T> work)
    {
        var previous = PInvoke.SetThreadDpiAwarenessContext(new DPI_AWARENESS_CONTEXT(-4)); // PER_MONITOR_AWARE_V2
        try { return work(); }
        finally { PInvoke.SetThreadDpiAwarenessContext(previous); }
    }
}
