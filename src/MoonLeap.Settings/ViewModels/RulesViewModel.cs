using System.Collections.ObjectModel;
using System.IO;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using MoonLeap.Core.Rules;

namespace MoonLeap.Settings.ViewModels;

/// <summary>One rule in Settings > Rules: what starts it, what it does, on or off.</summary>
public sealed class RuleRow : INotifyPropertyChanged
{
    private readonly RulesViewModel _owner;
    private bool _enabled;

    public RuleRow(Rule rule, RulesViewModel owner)
    {
        _owner = owner;
        Id = rule.Id;
        _enabled = rule.Enabled;
        Trigger = rule.TriggerKind == RuleTriggerKind.DoubleSnap ? "Two snaps" : string.Join(" · ", rule.Triggers.Select(t => $"“{t}”"));
        Actions = char.ToUpperInvariant(RuleText.DescribeActions(rule)[0]) + RuleText.DescribeActions(rule)[1..];
    }

    public string Id { get; }
    public string Trigger { get; }
    public string Actions { get; }

    public bool Enabled
    {
        get => _enabled;
        set { if (_enabled == value) return; _enabled = value; PropertyChanged?.Invoke(this, new(nameof(Enabled))); _owner.SetEnabled(Id, value); }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>Settings > Rules: the list from rules.json, and "Add rule" with the same parser MoonLeap uses for speech.</summary>
public sealed class RulesViewModel : INotifyPropertyChanged
{
    private readonly RuleStore _store = new();
    private string _newRuleText = "";
    private string _status = "";
    private Rule? _pending;

    public ObservableCollection<RuleRow> Rules { get; } = [];

    public string NewRuleText { get => _newRuleText; set { _newRuleText = value; _pending = null; Raise(); Status = ""; } }
    public string Status { get => _status; private set { _status = value; Raise(); } }
    public bool HasPending => _pending is not null;

    public static IReadOnlyList<string> Examples { get; } =
    [
        "Whenever I say anime time, open aniwatch.com in Brave",
        "When I say kung fu panda, open Wikipedia in Chrome",
        "When I say startup tabs, open ChatGPT, Claude and Google AI Studio",
        "Whenever I snap twice, open ChatGPT",
        "When I say focus time, open Spotify then say let's get to work",
        "anime time sonna aniwatch brave la open pannu",
    ];

    public void Reload()
    {
        Rules.Clear();
        foreach (var r in _store.Load()) Rules.Add(new RuleRow(r, this));
        Raise(nameof(IsEmpty));
    }

    public bool IsEmpty => Rules.Count == 0;

    /// <summary>First press reads the rule back; the second ("Save rule") saves it.</summary>
    public void Check()
    {
        var text = NewRuleText.Trim();
        if (text.Length == 0) { Status = "Type a rule, for example: when I say anime time, open aniwatch.com in Brave."; return; }
        // A sentence typed here is a rule even without "when I say": try it with the cue added.
        var cmd = RuleParser.Parse(text);
        if (cmd.Kind != RuleCommandKind.Define) cmd = RuleParser.Parse("new rule " + text);
        if (cmd.Kind != RuleCommandKind.Define || cmd.Rule is null)
        {
            _pending = null; Raise(nameof(HasPending));
            Status = "MoonLeap couldn't read that. Try: when I say <phrase>, open <site or app> [in Brave/Chrome/Edge/Firefox].";
            return;
        }
        _pending = cmd.Rule;
        Raise(nameof(HasPending));
        var replaces = RuleStore.Replaced(cmd.Rule, _store.Load()).Count > 0 ? " (replaces an existing rule)" : "";
        Status = $"Got it: {RuleText.Describe(cmd.Rule)}{replaces}. Press Save rule.";
    }

    public void Save()
    {
        if (_pending is null) { Check(); return; }
        try { _store.Add(_pending); }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException) { Status = "Not saved: " + ex.Message; return; }
        _newRuleText = ""; Raise(nameof(NewRuleText));
        _pending = null; Raise(nameof(HasPending));
        Status = "Saved.";
        Reload();
    }

    public void Delete(string id)
    {
        try { _store.Remove(id); } catch (IOException ex) { Status = "Not deleted: " + ex.Message; }
        Reload();
    }

    public void SetEnabled(string id, bool enabled)
    {
        try { _store.SetEnabled(id, enabled); } catch (IOException ex) { Status = "Not saved: " + ex.Message; }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void Raise([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
}
