using System.Text;

namespace MoonLeap.Core.Agent;

/// <summary>A screen rectangle in physical pixels (the window a snapshot is clipped to).</summary>
public readonly record struct UiRect(int X, int Y, int Width, int Height)
{
    public bool Intersects(int x, int y, int width, int height) =>
        x < X + Width && X < x + width && y < Y + Height && Y < y + height;
}

/// <summary>
/// Turns the raw UI Automation tree of a window into the short list a brain reads: the controls it can act on and the text that
/// says what they are. Pure: the Windows reader hands over every element in document (pre-)order with its tree depth and Ref 0;
/// this keeps the useful ones, numbers them 1..N in reading order (top to bottom, left to right) and caps the list.
/// </summary>
public static class TreePruner
{
    public const int MaxTextLength = 80;

    /// <summary>Rows whose tops are this close (pixels) count as one visual line, so a row of buttons reads left to right.</summary>
    public const int LineTolerance = 8;

    private static readonly HashSet<string> Interactive = new(StringComparer.Ordinal)
    {
        "button", "edit", "link", "hyperlink", "menuitem", "tabitem", "checkbox", "radio", "combobox", "listitem", "treeitem", "slider",
    };

    // Typing targets: kept even without a name (an unlabelled search box is still where text goes).
    private static readonly HashSet<string> Typeable = new(StringComparer.Ordinal) { "edit", "combobox", "document", "slider" };

    // Structure only: their children carry the meaning. Kept only when they hold the focus.
    private static readonly HashSet<string> Containers = new(StringComparer.Ordinal) { "window", "pane", "list", "tab", "toolbar" };

    /// <summary>The contract's role for a UI Automation control type id (UIA_*ControlTypeId).</summary>
    public static string RoleOf(int controlType) => controlType switch
    {
        50000 or 50031 or 50035 => "button",   // Button, SplitButton, HeaderItem (column headers sort when clicked)
        50002 => "checkbox",
        50003 => "combobox",
        50004 => "edit",
        50005 => "link",                       // Hyperlink
        50006 => "image",
        50007 or 50029 => "listitem",          // ListItem, DataItem
        50008 or 50028 or 50036 => "list",     // List, DataGrid, Table
        50011 => "menuitem",
        50013 => "radio",
        50015 or 50016 => "slider",            // Slider, Spinner
        50018 => "tab",
        50019 => "tabitem",
        50020 => "text",
        50021 or 50040 or 50010 => "toolbar",  // ToolBar, AppBar, MenuBar
        50024 => "treeitem",
        50030 => "document",
        50032 => "window",
        50033 => "pane",
        _ => "other",                          // Calendar, Menu, ProgressBar, ScrollBar, StatusBar, ToolTip, Tree, Custom, Group, ...
    };

    /// <summary>Trims, folds whitespace (newlines included) to single spaces and cuts to <see cref="MaxTextLength"/> characters.</summary>
    public static string Clip(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var sb = new StringBuilder(Math.Min(text.Length, MaxTextLength + 1));
        bool space = false;
        foreach (var c in text)
        {
            if (char.IsWhiteSpace(c) || char.IsControl(c)) { space = sb.Length > 0; continue; }
            if (space) { sb.Append(' '); space = false; }
            sb.Append(c);
            if (sb.Length >= MaxTextLength) break;
        }
        if (sb.Length > MaxTextLength) sb.Length = MaxTextLength;
        if (sb.Length == MaxTextLength && char.IsHighSurrogate(sb[^1])) sb.Length--; // never split a surrogate pair
        return sb.ToString();
    }

    /// <summary>
    /// A stable path for one element: up to the last three ancestor roles, then its own role, AutomationId and name, e.g.
    /// <c>pane/list/listitem#Row3"Pricing"</c>. The same across runs while the app's tree is the same.
    /// </summary>
    public static string MakeSelector(IReadOnlyList<string> ancestorRoles, string role, string automationId, string name)
    {
        var sb = new StringBuilder();
        for (int i = Math.Max(0, ancestorRoles.Count - 3); i < ancestorRoles.Count; i++) sb.Append(ancestorRoles[i]).Append('/');
        sb.Append(role);
        if (!string.IsNullOrEmpty(automationId)) sb.Append('#').Append(Clip(automationId));
        if (!string.IsNullOrEmpty(name)) sb.Append('"').Append(Clip(name).Replace('"', '\'')).Append('"');
        return sb.ToString();
    }

    /// <summary>
    /// Keeps the useful elements of <paramref name="raw"/> (document order, depths filled), at most <paramref name="maxElements"/>,
    /// numbered 1..N in reading order. Password fields never keep a value. Elements outside <paramref name="window"/> are dropped.
    /// </summary>
    public static IReadOnlyList<UiElement> Prune(IReadOnlyList<UiElement> raw, int maxElements = UiSnapshot.MaxElements, UiRect? window = null)
    {
        if (raw.Count == 0 || maxElements <= 0) return [];

        // Pass 1: decide which elements to keep. Ancestry comes from the depths (pre-order: a node's ancestors are the open stack).
        var keep = new List<(UiElement Element, int Index)>();
        var stack = new List<(int Depth, int Index, UiElement? Kept)>(); // raw ancestors, with what was kept for each (or null)
        int focusedIndex = -1;
        for (int i = 0; i < raw.Count; i++)
        {
            var e = raw[i];
            while (stack.Count > 0 && stack[^1].Depth >= e.Depth) stack.RemoveAt(stack.Count - 1);
            bool isLeaf = i + 1 >= raw.Count || raw[i + 1].Depth <= e.Depth;
            var kept = Decide(e, stack, isLeaf, window);
            if (kept is not null)
            {
                keep.Add((kept, i));
                if (kept.Focused && focusedIndex < 0) focusedIndex = i;
            }
            stack.Add((e.Depth, i, kept));
        }

        // Pass 2: a label or picture that repeats an overlapping control's name says nothing new (web pages often put the
        // title text beside its link rather than inside it).
        var controls = keep.Where(k => Interactive.Contains(k.Element.Role) && k.Element.Name.Length > 0).Select(k => k.Element).ToList();
        if (controls.Count > 0)
            keep.RemoveAll(k => k.Element is { Focused: false, Role: "text" or "image" or "other" } e
                && controls.Any(c => c.Name == e.Name && Overlap(c, e)));

        // Pass 3: cap. Focus first, then typing targets and other controls, then text; near the focus beats far from it.
        if (keep.Count > maxElements)
        {
            var (scopeStart, scopeEnd) = FocusScope(raw, focusedIndex);
            keep = keep
                .Select((k, order) => (k, order, score: Score(k.Element) + (k.Index >= scopeStart && k.Index < scopeEnd ? 15 : 0)))
                .OrderByDescending(x => x.score).ThenBy(x => x.order)
                .Take(maxElements)
                .OrderBy(x => x.order)
                .Select(x => x.k)
                .ToList();
        }

        // Pass 4: reading order and numbering.
        // Elements of an open dialog, menu or popup come first: that is where the next step almost always is.
        var all = keep.Select(k => k.Element).ToList();
        var ordered = ReadingOrder(all.Where(e => e.Layer is not null).ToList());
        ordered.AddRange(ReadingOrder(all.Where(e => e.Layer is null).ToList()));
        var result = new List<UiElement>(ordered.Count);
        for (int i = 0; i < ordered.Count; i++) result.Add(ordered[i] with { Ref = i + 1 });
        return result;
    }

    private static UiElement? Decide(UiElement e, List<(int Depth, int Index, UiElement? Kept)> ancestors, bool isLeaf, UiRect? window)
    {
        if (e.Width <= 0 || e.Height <= 0) return null;
        if (window is { } w && !w.Intersects(e.X, e.Y, e.Width, e.Height)) return null;

        var name = Clip(e.Name);
        var value = e.IsPassword ? null : Clip(e.Value) is { Length: > 0 } v ? v : null;
        var role = string.IsNullOrEmpty(e.Role) ? "other" : e.Role;

        bool keep;
        if (e.Focused) keep = true;
        else if (Typeable.Contains(role)) keep = true;
        else if (Interactive.Contains(role)) keep = name.Length > 0 || value is not null;
        else if (Containers.Contains(role)) keep = false;
        else keep = name.Length > 0 && (role is "text" or "image" || isLeaf) // a named leaf of an unusual type reads as text
            && name.Any(char.IsLetterOrDigit);                               // "…", "|", "•" are decoration
        if (!keep) return null;

        // Collapse noise against the nearest kept ancestor: a label repeating its button, a button wrapped in a same-named button.
        UiElement? parent = null;
        for (int a = ancestors.Count - 1; a >= 0 && parent is null; a--) parent = ancestors[a].Kept;
        if (parent is not null && !e.Focused && name.Length > 0)
        {
            bool sameName = string.Equals(name, parent.Name, StringComparison.Ordinal);
            if (role is "text" or "image" or "other" && (sameName || (parent.Name.Length > 0 && Interactive.Contains(parent.Role) && parent.Name.Contains(name, StringComparison.Ordinal))))
                return null;
            if (sameName && role == parent.Role && SameBox(e, parent)) return null;
        }

        return e with { Ref = 0, Role = role, Name = name, Value = value };
    }

    private static bool Overlap(UiElement a, UiElement b) =>
        a.X < b.X + b.Width && b.X < a.X + a.Width && a.Y < b.Y + b.Height && b.Y < a.Y + a.Height;

    private static bool SameBox(UiElement a, UiElement b) =>
        Math.Abs(a.X - b.X) <= 2 && Math.Abs(a.Y - b.Y) <= 2 && Math.Abs(a.Width - b.Width) <= 2 && Math.Abs(a.Height - b.Height) <= 2;

    private static int Score(UiElement e) =>
        e.Focused ? 1000 : e.Layer is not null ? 500 : Typeable.Contains(e.Role) ? 60 : Interactive.Contains(e.Role) ? 50 : 20;

    /// <summary>The raw index range of the subtree around the focus (three levels up), so its neighbours survive the cap.</summary>
    private static (int Start, int End) FocusScope(IReadOnlyList<UiElement> raw, int focused)
    {
        if (focused < 0) return (0, 0);
        int targetDepth = Math.Max(0, raw[focused].Depth - 3), start = focused;
        while (start > 0 && raw[start].Depth > targetDepth) start--;
        int end = start + 1;
        while (end < raw.Count && raw[end].Depth > raw[start].Depth) end++;
        return (start, end);
    }

    /// <summary>
    /// Sorts top to bottom, then left to right within a visual line (tops within <see cref="LineTolerance"/> pixels of the line's
    /// first element). Ties keep document order, so the result is the same on every run.
    /// </summary>
    public static List<UiElement> ReadingOrder(IReadOnlyList<UiElement> elements)
    {
        var byTop = elements.Select((e, i) => (e, i)).OrderBy(x => x.e.Y).ThenBy(x => x.i).ToList();
        var result = new List<UiElement>(elements.Count);
        int start = 0;
        while (start < byTop.Count)
        {
            int lineTop = byTop[start].e.Y, end = start + 1;
            while (end < byTop.Count && byTop[end].e.Y - lineTop <= LineTolerance) end++;
            result.AddRange(byTop.GetRange(start, end - start).OrderBy(x => x.e.X).ThenBy(x => x.i).Select(x => x.e));
            start = end;
        }
        return result;
    }
}
