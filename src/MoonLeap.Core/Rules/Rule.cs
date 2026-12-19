using System.Text.Json.Serialization;

namespace MoonLeap.Core.Rules;

/// <summary>What starts a rule: one of its spoken phrases, or two finger snaps (Settings > Rules > "Snap to trigger").</summary>
public enum RuleTriggerKind { Phrase, DoubleSnap }

/// <summary>
/// What a rule can do, and nothing more: open a web address (http or https only), open an app by name (through the normal "open" command),
/// say something, or run a sentence through the normal command pipeline (which still passes every safety check).
/// </summary>
public enum RuleActionKind { OpenUrl, OpenApp, Say, RunCommand }

/// <summary>The browser an address opens in. Default is whatever Windows uses for web links.</summary>
public enum RuleBrowser { Default, Chrome, Edge, Brave, Firefox }

/// <summary>One step of a rule. <see cref="Value"/> is the address, the app name, the words to say, or the command sentence.</summary>
public sealed class RuleAction
{
    public RuleActionKind Kind { get; set; }
    public string Value { get; set; } = "";
    /// <summary>Only for <see cref="RuleActionKind.OpenUrl"/>.</summary>
    public RuleBrowser Browser { get; set; } = RuleBrowser.Default;

    public static RuleAction Url(string url, RuleBrowser browser = RuleBrowser.Default) => new() { Kind = RuleActionKind.OpenUrl, Value = url, Browser = browser };
    public static RuleAction App(string name) => new() { Kind = RuleActionKind.OpenApp, Value = name };
    public static RuleAction Say(string text) => new() { Kind = RuleActionKind.Say, Value = text };
    public static RuleAction Command(string sentence) => new() { Kind = RuleActionKind.RunCommand, Value = sentence };
}

/// <summary>A rule the user made by talking ("whenever I say anime time, open aniwatch.com in Brave") or in Settings > Rules.</summary>
public sealed class Rule
{
    public string Id { get; set; } = NewId();
    /// <summary>The phrases that start it, stored normalized ("anime time"). Empty for a <see cref="RuleTriggerKind.DoubleSnap"/> rule.</summary>
    public List<string> Triggers { get; set; } = [];
    public RuleTriggerKind TriggerKind { get; set; } = RuleTriggerKind.Phrase;
    public List<RuleAction> Actions { get; set; } = [];
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public bool Enabled { get; set; } = true;

    public static string NewId() => Guid.NewGuid().ToString("N")[..12];
}

/// <summary>The rules.json file.</summary>
public sealed class RuleFile
{
    public int Version { get; set; } = 1;
    public List<Rule> Rules { get; set; } = [];
}

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true, ReadCommentHandling = System.Text.Json.JsonCommentHandling.Skip, AllowTrailingCommas = true)]
[JsonSerializable(typeof(RuleFile))]
internal sealed partial class RuleJson : JsonSerializerContext;
