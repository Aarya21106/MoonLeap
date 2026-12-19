using MoonLeap.Core.Brain;
using MoonLeap.Core.Rules;
using MoonLeap.Core.Safety;
using MoonLeap.Core.Settings;
using MoonLeap.Core.Ui;
using MoonLeap.Platform.Windows.Apps;
using MoonLeap.Platform.Windows.Audio;
using MoonLeap.Platform.Windows.Input;

namespace MoonLeap.TrayHost;

// Rules the user makes by talking: "new rule: whenever I say anime time, open aniwatch.com in Brave". Checked before the normal rules
// (a rule's phrase means what the user said it means). A rule only opens http(s) addresses, opens apps by name through the normal
// "open" command, says something, or runs a sentence through HandleAsync, where every usual setting and SafetyGate check still applies.
// Only the user's own words make, change or start rules: a brain's rewrite or the agent never gets here.
internal sealed partial class MoonLeapHost
{
    readonly RuleStore ruleStore = new();
    bool runningRule;                         // a rule's own actions never start rules (no loops)
    const string SnapMarker = "\u0001double-snap"; // queued by the snap listener; no transcript can hold a control character
    SnapListener? snap;

    /// <summary>True when the utterance was about rules or started one.</summary>
    async Task<bool> TryRulesAsync(string transcript)
    {
        if (runningRule || SafetyGate.IsUntrusted(origin)) return false;
        if (transcript == SnapMarker)
        {
            var snapRule = ruleStore.Current.FirstOrDefault(r => r.Enabled && r.TriggerKind == RuleTriggerKind.DoubleSnap);
            if (snapRule is null || !Cfg().Rules.SnapToTrigger) return true;
            Console.WriteLine("  -> double snap");
            await RunRuleAsync(snapRule, "two snaps");
            return true;
        }

        var cmd = RuleParser.Parse(transcript);
        switch (cmd.Kind)
        {
            case RuleCommandKind.List: ListRules(); return true;
            case RuleCommandKind.Delete: await DeleteRuleAsync(cmd.Name ?? ""); return true;
            case RuleCommandKind.DeleteAll: await DeleteAllRulesAsync(); return true;
            case RuleCommandKind.Enable or RuleCommandKind.Disable: ToggleRule(cmd.Name ?? "", cmd.Kind == RuleCommandKind.Enable); return true;
            case RuleCommandKind.Define: await OfferRuleAsync(cmd.Rule!); return true;
            case RuleCommandKind.DefineUnclear:
                if (await RuleFromBrainAsync(transcript) is { } guessed) await OfferRuleAsync(guessed);
                else
                {
                    Console.WriteLine("  -> Rule not understood. Try: \"new rule: when I say anime time, open aniwatch.com in Brave\"");
                    notch.Show(NotchKind.Warning, "Couldn't make that rule", "Try “when I say … open …”");
                }
                return true;
        }

        if (RuleMatcher.Match(transcript, ruleStore.Current) is { } hit)
        {
            Console.WriteLine($"  -> rule \"{hit.Trigger}\"");
            await RunRuleAsync(hit.Rule, hit.Trigger);
            return true;
        }
        return false;
    }

    /// <summary>Rule sentences and rule phrases are not "repaired" by sound against app names first ("anime time" must stay itself).</summary>
    bool IsRuleText(string text)
    {
        try { return RuleParser.LooksLikeDefinition(text) || RuleParser.Parse(text).Kind != RuleCommandKind.None || RuleMatcher.Match(text, ruleStore.Current) is not null; }
        catch (Exception) { return false; }
    }

    async Task OfferRuleAsync(Rule rule)
    {
        var said = RuleText.Describe(rule);
        var replaced = RuleStore.Replaced(rule, ruleStore.Current);
        var question = $"Got it: {said}." + (replaced.Count > 0 ? " That replaces your old rule." : "") + " Save?";
        Console.WriteLine("  -> " + question);
        if (rule.TriggerKind == RuleTriggerKind.DoubleSnap && !Cfg().Rules.SnapToTrigger)
            Console.WriteLine("     (snaps are off: turn on Settings > Rules > Snap to trigger)");
        if (dry) { Console.WriteLine("     (dry run: not saved)"); return; }
        if (!await AskAsync(question)) { Console.WriteLine("  Not saved."); return; }
        var saved = ruleStore.Add(rule);
        Console.WriteLine($"  Saved rule {saved.Id} in {ruleStore.FilePath}");
        notch.Show(NotchKind.Success, "Rule saved", NotchPolicy.TailForDisplay(RuleText.DescribeTrigger(saved), 40));
        ApplySnap(Cfg());
    }

    /// <summary>The brain's guess for a rule sentence the parser missed, checked fail closed (RuleParser.ParseBrainReply).</summary>
    async Task<Rule?> RuleFromBrainAsync(string transcript)
    {
        var settings = Cfg().Brains;
        if (!settings.Enabled || !settings.UnderstandFallback) return null;
        var app = KeyboardInjector.ForegroundProcessName();
        notch.Show(NotchKind.Working, "Thinking", "Reading the rule");
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(settings.TimeoutSeconds + 2));
            var outcome = await BrainDesk.AskAsync(settings, BrainTask.Rewrite, RuleParser.BuildBrainRequest(transcript), app, cts.Token);
            var rule = RuleParser.ParseBrainReply(outcome.Reply?.Text, transcript);
            Console.WriteLine($"  brain rule: {(rule is null ? "no usable rule" : RuleText.Describe(rule))}");
            return rule;
        }
        catch (OperationCanceledException) { return null; }
    }

    async Task RunRuleAsync(Rule stored, string trigger)
    {
        // Checked again right before it runs: the file may have been edited by hand.
        if (RuleSafety.Validate(stored, out var why) is not { } rule)
        {
            Console.WriteLine($"  rule refused: {why}");
            notch.Show(NotchKind.Error, "Rule refused", why);
            return;
        }
        notch.Show(NotchKind.Working, "Rule", NotchPolicy.TailForDisplay(trigger, 40));
        runningRule = true;
        try
        {
            foreach (var action in rule.Actions)
            {
                switch (action.Kind)
                {
                    case RuleActionKind.OpenUrl:
                        Console.WriteLine($"  -> open {action.Value} in {RuleSites.BrowserName(action.Browser)} ({BrowserLauncher.Describe(action.Browser)})");
                        if (!dry) await Task.Run(() => BrowserLauncher.Open(action.Value, action.Browser));
                        break;
                    case RuleActionKind.OpenApp:
                        await HandleAsync("open " + action.Value);
                        break;
                    case RuleActionKind.Say:
                        Console.WriteLine($"  -> say \"{action.Value}\"");
                        notch.Show(NotchKind.Success, NotchPolicy.TailForDisplay(action.Value, 40));
                        if (!dry && Cfg().General.SpeakAnswers)
                        {
                            try { SapiVoice.Speak(action.Value); } catch (Exception ex) { Console.WriteLine($"  (voice unavailable: {ex.Message})"); }
                        }
                        break;
                    case RuleActionKind.RunCommand:
                        Console.WriteLine($"> \"{action.Value}\" (from the rule)");
                        await HandleAsync(action.Value);
                        break;
                }
            }
            notch.Show(NotchKind.Success, "Done", NotchPolicy.TailForDisplay(trigger, 40));
        }
        finally { runningRule = false; }
    }

    void ListRules()
    {
        var rules = ruleStore.Current;
        if (rules.Count == 0)
        {
            Console.WriteLine("  -> You have no rules yet. Say \"new rule: when I say … open …\"");
            notch.Show(NotchKind.Success, "No rules yet", "Say “when I say … open …”");
            return;
        }
        Console.WriteLine($"  -> {rules.Count} rule(s):");
        foreach (var r in rules) Console.WriteLine($"     {(r.Enabled ? "" : "(off) ")}{RuleText.Describe(r)}");
        notch.Show(NotchKind.Success, $"{rules.Count} rule{(rules.Count == 1 ? "" : "s")}",
            NotchPolicy.TailForDisplay(string.Join(", ", rules.Select(r => r.TriggerKind == RuleTriggerKind.DoubleSnap ? "snap" : r.Triggers[0])), 44));
        if (!dry && Cfg().General.SpeakAnswers)
        {
            try { SapiVoice.Speak($"You have {rules.Count} rule{(rules.Count == 1 ? "" : "s")}: " + RuleText.JoinList(rules.Select(r => r.TriggerKind == RuleTriggerKind.DoubleSnap ? "double snap" : r.Triggers[0]).ToList())); }
            catch (Exception) { }
        }
    }

    async Task DeleteRuleAsync(string name)
    {
        if (RuleMatcher.Find(name, ruleStore.Current) is not { } rule)
        {
            Console.WriteLine($"  -> No rule called \"{name}\".");
            notch.Show(NotchKind.Warning, "No such rule", NotchPolicy.TailForDisplay(name, 40));
            return;
        }
        var question = $"Delete the rule: {RuleText.Describe(rule)}?";
        Console.WriteLine("  -> " + question);
        if (dry) { Console.WriteLine("     (dry run: not deleted)"); return; }
        if (!await AskAsync(question)) return;
        ruleStore.Remove(rule.Id);
        Console.WriteLine("  Rule deleted.");
        notch.Show(NotchKind.Success, "Rule deleted", NotchPolicy.TailForDisplay(name, 40));
        ApplySnap(Cfg());
    }

    async Task DeleteAllRulesAsync()
    {
        var count = ruleStore.Current.Count;
        if (count == 0) { ListRules(); return; }
        Console.WriteLine($"  -> Delete all {count} rules?");
        if (dry) { Console.WriteLine("     (dry run: not deleted)"); return; }
        if (!await AskAsync($"Delete all {count} rules?", keyOnly: true)) return;
        ruleStore.Save([]);
        notch.Show(NotchKind.Success, "Rules deleted");
        ApplySnap(Cfg());
    }

    void ToggleRule(string name, bool on)
    {
        if (RuleMatcher.Find(name, ruleStore.Current) is not { } rule)
        {
            Console.WriteLine($"  -> No rule called \"{name}\".");
            notch.Show(NotchKind.Warning, "No such rule", NotchPolicy.TailForDisplay(name, 40));
            return;
        }
        Console.WriteLine($"  -> turn {(on ? "on" : "off")}: {RuleText.Describe(rule)}");
        if (dry) return;
        ruleStore.SetEnabled(rule.Id, on);
        notch.Show(NotchKind.Success, on ? "Rule on" : "Rule off", NotchPolicy.TailForDisplay(name, 40));
        ApplySnap(Cfg());
    }

    // ---- double snap (Settings > Rules > Snap to trigger, off by default) ----

    void StartSnap()
    {
        ApplySnap(Cfg());
        settingsStore.Changed += ApplySnap;
    }

    /// <summary>The microphone is open for snaps only while the switch is on, MoonLeap is not paused and a snap rule exists.</summary>
    void ApplySnap(MoonLeapSettings cfg)
    {
        try
        {
            bool want = cfg.Rules.SnapToTrigger && cfg.General.Enabled
                && ruleStore.Current.Any(r => r.Enabled && r.TriggerKind == RuleTriggerKind.DoubleSnap);
            if (!want) { if (snap?.IsListening == true) Console.WriteLine("Snap to trigger: off"); snap?.Stop(); return; }
            if (snap is null)
            {
                snap = new SnapListener(SnapBusy);
                snap.DoubleSnap += () =>
                {
                    if (SnapBusy() || Volatile.Read(ref commandsInFlight) > 0) return;
                    EnqueueCommand(SnapMarker, wake: true); // an open microphone: runs as Wake, so typing into terminals is asked first
                };
            }
            if (!snap.IsListening) { snap.Start(); Console.WriteLine("Snap to trigger: listening for two snaps"); }
        }
        catch (Exception ex) { Console.WriteLine($"Snap to trigger unavailable: {ex.Message}"); }
    }

    bool SnapBusy() => paused || capturing || dictating || Volatile.Read(ref voiceInFlight) > 0;

    void DisposeSnap()
    {
        settingsStore.Changed -= ApplySnap;
        snap?.Dispose();
    }
}
