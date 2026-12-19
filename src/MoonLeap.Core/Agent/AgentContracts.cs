using MoonLeap.Core.Safety;

namespace MoonLeap.Core.Agent;

// Shared contracts for reading the screen (Phase 5), acting on it (Phase 6) and the agent loop (Phase 7). Pure data: the Windows side
// fills a UiSnapshot from UI Automation and carries out AgentCommands; the loop and the parsers here never touch Windows.

/// <summary>One element on the screen, numbered for this snapshot (#Ref). Password fields never carry a value.</summary>
/// <param name="Ref">The number the brain uses ("click #12"); 1-based, stable only within one snapshot.</param>
/// <param name="Role">Short lower-case role: button, edit, document, link, menuitem, tab, tabitem, checkbox, radio, combobox, list,
/// listitem, treeitem, text, image, slider, window, pane, toolbar, hyperlink, other.</param>
/// <param name="Selector">A stable path for skills (Phase 9): AutomationId + Name + role chain, the same across runs when the app is.</param>
public sealed record UiElement(
    int Ref,
    string Role,
    string Name,
    string? Value,
    int X, int Y, int Width, int Height,
    bool Enabled,
    bool Focused,
    bool IsPassword,
    string AutomationId,
    string Selector,
    int Depth)
{
    /// <summary>"dialog", "menu" or "popup" when the element sits in an open one (listed first and marked); null otherwise.</summary>
    public string? Layer { get; init; }
}

/// <summary>What is in the window in front: its elements (pruned to the useful ones, at most <see cref="MaxElements"/>).</summary>
public sealed record UiSnapshot(string App, string Title, long WindowHandle, IReadOnlyList<UiElement> Elements, DateTimeOffset Taken)
{
    public const int MaxElements = 150;
    public UiElement? Find(int reference) => Elements.FirstOrDefault(e => e.Ref == reference);
}

/// <summary>One step an agent (or an instant command) asks for. Parsed from one line by CommandGrammar (Phase 6).</summary>
public abstract record AgentCommand;
public sealed record ClickCommand(int Ref, bool Double = false, bool Right = false) : AgentCommand;
public sealed record TypeCommand(int? Ref, string Text) : AgentCommand;          // Ref null = where the focus is
public sealed record PressCommand(string Keys) : AgentCommand;                   // "ctrl+t", "enter", "pagedown", "ctrl+shift+tab"
public sealed record ScrollCommand(string Direction, int Amount, int? Ref = null) : AgentCommand; // up/down/left/right, notches
public sealed record WaitCommand(int Milliseconds) : AgentCommand;
public sealed record OpenCommand(string Target) : AgentCommand;                  // an app or a URL, through the normal reflex path
public sealed record PointCommand(int Ref, string Label) : AgentCommand;         // guide mode: the companion points, nothing is clicked
public sealed record SayCommand(string Text) : AgentCommand;                     // tell the user something (notch)
public sealed record DoneCommand(string Summary) : AgentCommand;                 // the task is finished
public sealed record FailCommand(string Reason) : AgentCommand;                  // the agent gives up

public enum ActStatus { Done, Refused, NeedsConfirmation, StaleTarget, NotFound, Failed, Cancelled }

/// <summary>What happened when a command ran. <see cref="Detail"/> is one short line for the notch, console and the next brain turn.</summary>
public sealed record ActResult(ActStatus Status, string Detail);

/// <summary>Carries out commands on the real screen (Platform.Windows implements it).</summary>
public interface IScreenActor
{
    /// <summary>The window in front, read through UI Automation (no pixels).</summary>
    Task<UiSnapshot?> PerceiveAsync(CancellationToken ct);

    /// <summary>
    /// Runs one command against <paramref name="snapshot"/>. Must re-check that the target still matches (StaleTarget otherwise), never
    /// type into a password field, and pass every action through <see cref="SafetyGate"/> with the given origin and mode; a Confirm
    /// verdict returns NeedsConfirmation without acting.
    /// </summary>
    Task<ActResult> ExecuteAsync(AgentCommand command, UiSnapshot? snapshot, ActionOrigin origin, ActMode mode, CancellationToken ct);
}
