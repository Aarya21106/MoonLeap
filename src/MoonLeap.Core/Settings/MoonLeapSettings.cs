using System.Text.Json;
using System.Text.Json.Serialization;

namespace MoonLeap.Core.Settings;

public enum ThemeChoice { System, Light, Dark }
public enum IdleStyle { Pill, Hidden }
public enum NotchSize { Compact, Comfortable }
public enum NotchDisplay { Primary, CursorDisplay }
public enum DebugAudioMode { Off, Last, All }

public sealed class GeneralSettings
{
    /// <summary>Master switch. Off means the hotkey does nothing (same as Pause in the tray menu).</summary>
    public bool Enabled { get; set; } = true;
    /// <summary>Keep recording this long after the keys come up so the end of the last word is not clipped.</summary>
    public int ReleaseTailMs { get; set; } = 150;
    public ThemeChoice Theme { get; set; } = ThemeChoice.System;
    /// <summary>Read answers to screen questions aloud with the Windows voice (they are also shown in the notch and the moon's bubble).</summary>
    public bool SpeakAnswers { get; set; } = true;
}

public sealed class NotchSettings
{
    public bool Enabled { get; set; } = true;
    public IdleStyle Idle { get; set; } = IdleStyle.Pill;
    public bool ShowTranscript { get; set; } = true;
    public bool ShowActions { get; set; } = true;
    public bool ShowMicLevel { get; set; } = true;
    /// <summary>How long a result (done / failed) stays visible before the notch shrinks back.</summary>
    public double ResultSeconds { get; set; } = 2.5;
    public bool Animations { get; set; } = true;
    public NotchSize Size { get; set; } = NotchSize.Comfortable;
    public NotchDisplay Display { get; set; } = NotchDisplay.Primary;
}

/// <summary>How big the Moon companion is drawn (before display scaling).</summary>
public enum CompanionSize { Small, Medium, Large }

/// <summary>Where the Moon companion rests: beside the mouse pointer, or in the bottom-right corner of the screen under the pointer.</summary>
public enum CompanionPlacement { FollowCursor, Corner }

/// <summary>The Moon companion: a small crescent that shows what MoonLeap is doing and, in agent mode, flies to what it acts on.</summary>
public sealed class CompanionSettings
{
    public bool Enabled { get; set; } = true;
    public CompanionSize Size { get; set; } = CompanionSize.Medium;
    public CompanionPlacement Placement { get; set; } = CompanionPlacement.FollowCursor;
    /// <summary>Flights and pulses; off moves it instantly and keeps it still (for people who prefer reduced motion).</summary>
    public bool Motion { get; set; } = true;
}

public enum SpeechEngine { Local, Cloud }

/// <summary>Where WhatsApp commands go. Auto: the desktop app when it is installed, otherwise WhatsApp Web in Chrome.</summary>
public enum WhatsAppMode { Auto, App, Web }

public sealed class SpeechSettings
{
    /// <summary>Where speech is turned into text: on this PC (a downloaded model) or by Groq's hosted Whisper (needs the user's own API key, stored encrypted outside this file).</summary>
    public SpeechEngine Engine { get; set; } = SpeechEngine.Local;
    /// <summary>Groq model used when <see cref="Engine"/> is Cloud: whisper-large-v3-turbo (fast, cheap) or whisper-large-v3 (most accurate).</summary>
    public string CloudModel { get; set; } = CloudModels.Turbo;

    /// <summary>"auto" picks the most accurate installed model (parakeet-unified, v2, v3, 110m); or a folder name under models/.</summary>
    public string Model { get; set; } = "auto";
    /// <summary>Language for a Whisper model: "en" (Tamil and Hindi words come out in Latin letters, which commands need) or "auto" (detect; Tamil comes out in Tamil script).</summary>
    public string WhisperLanguage { get; set; } = "en";
    /// <summary>Fix misheard command words and app or contact names by how they sound, before a command is understood (never dictation).</summary>
    public bool RepairTranscripts { get; set; } = true;
    public bool LivePreview { get; set; } = true;
    public bool NameHotwords { get; set; }
    public bool BoostQuietAudio { get; set; }
    /// <summary>Unload the speech model (about 700 MB; 190 MB for parakeet-110m) after this many idle minutes.</summary>
    public int UnloadAfterMinutes { get; set; } = 5;
}

public static class CloudModels
{
    public const string Turbo = "whisper-large-v3-turbo";
    public const string Large = "whisper-large-v3";
    public static bool IsKnown(string? id) => id is Turbo or Large;
}

public sealed class CommandSettings
{
    public bool OpenApps { get; set; } = true;
    public bool CloseApps { get; set; } = true;
    public bool ForceClose { get; set; } = true;
    /// <summary>Maximize, minimize, hide, restore and full screen.</summary>
    public bool WindowControl { get; set; } = true;
    /// <summary>New desktop, switch desktop, and open or move an app on a desktop.</summary>
    public bool VirtualDesktops { get; set; } = true;
    public bool ChromeSearch { get; set; } = true;
    public bool WhatsApp { get; set; } = true;
    /// <summary>In a WhatsApp chat that is open in front, words that are not a command are typed into the message box (never sent); "send" sends them.</summary>
    public bool TypeInWhatsAppChat { get; set; } = true;
    public WhatsAppMode WhatsAppMode { get; set; } = WhatsAppMode.Auto;
    public bool SystemSettings { get; set; } = true;
    /// <summary>File Explorer places, terminals in a folder, creating a folder or file, and copying a path.</summary>
    public bool Files { get; set; } = true;
    /// <summary>Answer "did you mean...?" by saying yes or no. Off means keyboard only (Y / N).</summary>
    public bool VoiceAnswers { get; set; } = true;
    public int AnswerTimeoutSeconds { get; set; } = 20;
    public bool LearnNicknames { get; set; } = true;
    public bool PreferFrequentApps { get; set; } = true;
}

/// <summary>The key held down to dictate. Off leaves only "type …" with Ctrl+Win.</summary>
public enum DictationHoldKey { RightAlt, Off }

/// <summary>Default keeps capitals and punctuation; Chill writes lowercase with little punctuation, for casual chats.</summary>
public enum DictationStyle { Default, Chill }

/// <summary>Say <see cref="Trigger"/> while dictating and <see cref="Text"/> is typed instead.</summary>
public sealed class DictationSnippet
{
    public string Trigger { get; set; } = "";
    public string Text { get; set; } = "";
}

/// <summary>A word the speech model gets wrong: <see cref="Heard"/> is replaced with <see cref="Write"/>.</summary>
public sealed class DictationWord
{
    public string Heard { get; set; } = "";
    public string Write { get; set; } = "";
}

/// <summary>The style used when <see cref="App"/> (a process name such as "whatsapp" or "slack", without .exe) is in front.</summary>
public sealed class DictationAppStyle
{
    public string App { get; set; } = "";
    public DictationStyle Style { get; set; } = DictationStyle.Default;
}

public sealed class DictationSettings
{
    public bool Enabled { get; set; } = true;
    public DictationHoldKey HoldKey { get; set; } = DictationHoldKey.RightAlt;
    public DictationStyle Style { get; set; } = DictationStyle.Default;
    /// <summary>Drop "um", "uh" and similar.</summary>
    public bool RemoveFillers { get; set; } = true;
    /// <summary>Changes of mind are fixed: "let's meet at 5, no, 6 pm" types "let's meet at 6 pm".</summary>
    public bool FixCorrections { get; set; } = true;
    /// <summary>"comma", "full stop", "new line" … become punctuation.</summary>
    public bool SpokenPunctuation { get; set; } = true;
    public List<DictationAppStyle> AppStyles { get; set; } = [];
    public List<DictationSnippet> Snippets { get; set; } = [];
    public List<DictationWord> Words { get; set; } = [];
}

/// <summary>Auto: local for what it can do, the cloud for harder things (only if allowed). The other two never mix.</summary>
public enum BrainMode { Auto, LocalOnly, CloudOnly }

/// <summary>Every brain MoonLeap can use. Ollama, LM Studio, llama.cpp and BuiltIn run on this PC; the cloud ones need the user's own API key.
/// BuiltIn is MoonLeap's own: a model installed from Settings > Brains, run by a bundled llama.cpp server started on demand.</summary>
public enum BrainProvider { Ollama, LmStudio, LlamaServer, Groq, OpenAI, OpenRouter, Gemini, Anthropic, Custom, BuiltIn }

/// <summary>A provider's chosen model and, for local servers and Custom, its address. Empty means the provider's default.</summary>
public sealed class BrainProviderSettings
{
    public BrainProvider Provider { get; set; }
    public string Model { get; set; } = "";
    public string BaseUrl { get; set; } = "";
}

public sealed class BrainSettings
{
    public bool Enabled { get; set; } = true;
    public BrainMode Mode { get; set; } = BrainMode.Auto;
    /// <summary>Off until the user turns it on: nothing leaves the PC by default.</summary>
    public bool AllowCloud { get; set; }
    public BrainProvider LocalProvider { get; set; } = BrainProvider.BuiltIn;
    /// <summary>The installed model the built-in brain runs (an id from LocalBrainCatalog).</summary>
    public string BuiltInModel { get; set; } = "gemma-4-e2b";
    /// <summary>The built-in brain's server stops after this many idle minutes, freeing its memory (0 = never).</summary>
    public int BuiltInIdleMinutes { get; set; } = 10;
    public BrainProvider CloudProvider { get; set; } = BrainProvider.Groq;
    public List<BrainProviderSettings> Providers { get; set; } = [];
    /// <summary>Programs (process names) whose screen and words never go to the cloud, whatever the mode.</summary>
    public List<string> PrivacyApps { get; set; } = ["1password", "bitwarden", "keepass", "keepassxc", "lastpass", "dashlane", "enpass"];
    /// <summary>Cloud tokens allowed per day; past it, only local brains are used.</summary>
    public int DailyCloudTokens { get; set; } = 100_000;
    /// <summary>When the rules do not understand a sentence, ask a brain to turn it into a known command.</summary>
    public bool UnderstandFallback { get; set; } = true;
    public int TimeoutSeconds { get; set; } = 20;
    public int MaxSteps { get; set; } = 12;
}

/// <summary>"Hey Moon": an on-device keyword spotter listens for the wake phrase, then MoonLeap listens like Ctrl+Win until you stop.</summary>
public sealed class WakeWordSettings
{
    /// <summary>Off until the user turns it on (the microphone stays open while it is on). The phrase is spotted on this PC; the command after it goes to the selected speech engine (Groq when Cloud speech is on).</summary>
    public bool Enabled { get; set; }
    public string Phrase { get; set; } = "hey moon";
    /// <summary>0.1 (wakes easily, more false wakes) to 0.9 (strict).</summary>
    public double Sensitivity { get; set; } = 0.5;
    /// <summary>Seconds of silence that end the command after the wake phrase.</summary>
    public double EndSilenceSeconds { get; set; } = 1.0;
    /// <summary>After "Hey Moon", stay awake this many seconds of quiet for follow-ups without the wake phrase. 0 = one command per wake.</summary>
    public int StayAwakeSeconds { get; set; } = 20;
    /// <summary>Read conversational replies aloud with the Windows voice (they are always shown on the notch).</summary>
    public bool SpokenReplies { get; set; } = true;
}

/// <summary>How MoonLeap acts on the screen: instant commands ("new tab", "scroll down") and the agent for longer tasks.</summary>
public sealed class AgentSettings
{
    public bool InstantCommands { get; set; } = true;
    /// <summary>When neither the rules nor a one-line rewrite can do it, let a brain read the screen and act step by step.</summary>
    public bool Enabled { get; set; } = true;
    /// <summary>DryRun only points; Drive uses the real mouse and keyboard; Background uses UI Automation with the pointer still.</summary>
    public ActModeSetting Mode { get; set; } = ActModeSetting.Background;
    public int MaxSteps { get; set; } = 15;
    public int StepTimeoutSeconds { get; set; } = 30;
    /// <summary>Also ask the brain how risky each mutating agent action is (costs tokens; 2.5 s cap, then the offline heuristic).
    /// Off by default: the offline heuristic alone decides, with zero tokens.</summary>
    public bool BrainRiskCheck { get; set; }
}

public enum ActModeSetting { DryRun, Drive, Background }

/// <summary>Calendar and email briefings. The ICS address and the app password are secrets: DPAPI-encrypted outside this file.</summary>
public sealed class BriefingSettings
{
    public string ImapHost { get; set; } = "imap.gmail.com";
    public string ImapUser { get; set; } = "";
    /// <summary>Unread mail from this many days back.</summary>
    public int MailDays { get; set; } = 2;
    /// <summary>Off by default: calendar and email text goes only to a local brain (or the template), even when the cloud is allowed.</summary>
    public bool AllowCloud { get; set; }
}

/// <summary>Rules the user makes by talking ("whenever I say anime time, open aniwatch.com in Brave"); the rules themselves are in rules.json.</summary>
public sealed class RulesSettings
{
    /// <summary>Two finger snaps start the snap rule. Off by default: the microphone stays open while it is on (nothing is recorded or sent).</summary>
    public bool SnapToTrigger { get; set; }
}

public sealed class PrivacySettings
{
    public DebugAudioMode DebugAudio { get; set; } = DebugAudioMode.Off;
    public bool RememberUsage { get; set; } = true;
}

public sealed class MoonLeapSettings
{
    public int Version { get; set; } = 1;
    public GeneralSettings General { get; set; } = new();
    public NotchSettings Notch { get; set; } = new();
    public CompanionSettings Companion { get; set; } = new();
    public SpeechSettings Speech { get; set; } = new();
    public CommandSettings Commands { get; set; } = new();
    public DictationSettings Dictation { get; set; } = new();
    public BrainSettings Brains { get; set; } = new();
    public WakeWordSettings WakeWord { get; set; } = new();
    public AgentSettings Agent { get; set; } = new();
    public PrivacySettings Privacy { get; set; } = new();
    public RulesSettings Rules { get; set; } = new();
    public BriefingSettings Briefing { get; set; } = new();

    /// <summary>Clamps values to the ranges the UI offers, so a hand-edited file cannot break the app.</summary>
    public MoonLeapSettings Normalize()
    {
        Rules ??= new();
        General ??= new(); Notch ??= new(); Companion ??= new(); Speech ??= new(); Commands ??= new(); Privacy ??= new(); Dictation ??= new(); Brains ??= new(); WakeWord ??= new(); Agent ??= new();
        Briefing ??= new();
        Briefing.ImapHost = (Briefing.ImapHost ?? "").Trim();
        Briefing.ImapUser = (Briefing.ImapUser ?? "").Trim();
        Briefing.MailDays = Math.Clamp(Briefing.MailDays, 1, 14);
        WakeWord.Phrase = string.IsNullOrWhiteSpace(WakeWord.Phrase) ? "hey moon" : WakeWord.Phrase.Trim().ToLowerInvariant();
        WakeWord.Sensitivity = Math.Clamp(WakeWord.Sensitivity, 0.1, 0.9);
        WakeWord.EndSilenceSeconds = Math.Clamp(WakeWord.EndSilenceSeconds, 0.5, 3.0);
        WakeWord.StayAwakeSeconds = WakeWord.StayAwakeSeconds <= 0 ? 0 : Math.Clamp(WakeWord.StayAwakeSeconds, 5, 120);
        Agent.MaxSteps = Math.Clamp(Agent.MaxSteps, 1, 50);
        Agent.StepTimeoutSeconds = Math.Clamp(Agent.StepTimeoutSeconds, 5, 120);
        Brains.Providers = (Brains.Providers ?? []).Where(b => b is not null).GroupBy(b => b.Provider).Select(g => g.Last()).ToList();
        foreach (var b in Brains.Providers) { b.Model = (b.Model ?? "").Trim(); b.BaseUrl = (b.BaseUrl ?? "").Trim(); }
        Brains.PrivacyApps = (Brains.PrivacyApps ?? []).Where(a => !string.IsNullOrWhiteSpace(a)).Select(a => a.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Take(200).ToList();
        Brains.DailyCloudTokens = Math.Clamp(Brains.DailyCloudTokens, 0, 10_000_000);
        Brains.TimeoutSeconds = Math.Clamp(Brains.TimeoutSeconds, 3, 120);
        Brains.MaxSteps = Math.Clamp(Brains.MaxSteps, 1, 50);
        Brains.BuiltInModel = (Brains.BuiltInModel ?? "").Trim();
        Brains.BuiltInIdleMinutes = Math.Clamp(Brains.BuiltInIdleMinutes, 0, 240);
        Dictation.AppStyles = (Dictation.AppStyles ?? []).Where(a => a is not null && !string.IsNullOrWhiteSpace(a.App)).Take(200).ToList();
        Dictation.Snippets = (Dictation.Snippets ?? []).Where(x => x is not null && !string.IsNullOrWhiteSpace(x.Trigger) && x.Text is not null).Take(500).ToList();
        Dictation.Words = (Dictation.Words ?? []).Where(w => w is not null && !string.IsNullOrWhiteSpace(w.Heard) && w.Write is not null).Take(500).ToList();
        General.ReleaseTailMs = Math.Clamp(General.ReleaseTailMs, 0, 600);
        Notch.ResultSeconds = double.IsFinite(Notch.ResultSeconds) ? Math.Clamp(Notch.ResultSeconds, 1, 10) : 2.5;
        Speech.Model = string.IsNullOrWhiteSpace(Speech.Model) ? "auto" : Speech.Model.Trim();
        Speech.CloudModel = CloudModels.IsKnown(Speech.CloudModel?.Trim()) ? Speech.CloudModel!.Trim() : CloudModels.Turbo;
        Speech.UnloadAfterMinutes = Math.Clamp(Speech.UnloadAfterMinutes, 1, 120);
        Commands.AnswerTimeoutSeconds = Math.Clamp(Commands.AnswerTimeoutSeconds, 5, 120);
        return this;
    }

    public static MoonLeapSettings Parse(string json)
    {
        try { return (JsonSerializer.Deserialize(json, MoonLeapSettingsJson.Default.MoonLeapSettings) ?? new()).Normalize(); }
        catch (JsonException) { return new MoonLeapSettings(); } // damaged file: fall back to defaults
    }

    public string ToJson() => JsonSerializer.Serialize(this, MoonLeapSettingsJson.Default.MoonLeapSettings);
}

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true)]
[JsonSerializable(typeof(MoonLeapSettings))]
internal sealed partial class MoonLeapSettingsJson : JsonSerializerContext;
