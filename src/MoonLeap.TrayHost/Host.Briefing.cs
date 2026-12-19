using MoonLeap.Core.Brain;
using MoonLeap.Core.Briefing;
using MoonLeap.Core.Nlu;
using MoonLeap.Core.Safety;
using MoonLeap.Core.Settings;
using MoonLeap.Core.Ui;
using MoonLeap.Platform.Windows.Audio;
using MoonLeap.Platform.Windows.Briefing;

namespace MoonLeap.TrayHost;

// Calendar and email briefings: "what's on my calendar today", "any important mails", "what's my next meeting".
internal sealed partial class MoonLeapHost
{
    /// <summary>Runs before the screen questions and the parser; false means it was not a briefing.</summary>
    async Task<bool> TryBriefingAsync(string transcript)
    {
        if (SafetyGate.IsUntrusted(origin) || BriefingIntents.Match(transcript) is not { } request) return false;
        Console.WriteLine($"  -> briefing ({(request.Calendar ? "calendar " + request.Range.ToString().ToLowerInvariant() : "")}{(request.Calendar && request.Mail ? " + " : "")}{(request.Mail ? "mail" : "")})");
        notch.Show(NotchKind.Working, "Checking", request.Calendar && request.Mail ? "Calendar and email" : request.Calendar ? "Calendar" : "Email");
        var text = await BriefingRunner.ComposeAsync(Cfg(), request, CancellationToken.None);
        Console.WriteLine($"  briefing: {text}");
        notch.Show(NotchKind.Success, NotchPolicy.TailForDisplay(text, 44), "");
        if (Cfg().General.SpeakAnswers && !dry)
        {
            try { SapiVoice.Speak(text); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { Console.WriteLine($"  (could not speak: {ex.Message})"); }
        }
        return true;
    }
}

internal static class BriefingRunner
{
    /// <summary>Fetches what the request needs, then asks a brain for the summary, or uses the template if none may or can answer.</summary>
    public static async Task<string> ComposeAsync(MoonLeapSettings cfg, BriefingRequest request, CancellationToken ct, Action<string>? log = null)
    {
        var now = DateTime.Now;
        var (from, to) = BriefingComposer.Window(request.Range, now);
        var calendarTask = request.Calendar ? BriefingSources.ReadCalendarAsync(from, to, ct) : Task.FromResult<(List<CalendarOccurrence>?, string?, int)>((null, null, 0));
        var mailTask = request.Mail ? BriefingSources.ReadInboxAsync(cfg.Briefing, ct) : Task.FromResult<(InboxSummary?, string?)>((null, null));
        var cal = await calendarTask;
        var mail = await mailTask;
        var data = new BriefingData(cal.Item1, mail.Item1, cal.Item2, mail.Item2);
        log?.Invoke($"calendar: {(cal.Item2 ?? $"{cal.Item1?.Count ?? 0} in window ({cal.Item3} events in feed)")}; mail: {(mail.Item2 ?? $"{mail.Item1?.Unseen ?? 0} unread, {mail.Item1?.Messages.Count ?? 0} fetched")}");
        var template = BriefingComposer.Template(request, data, now, DateTimeOffset.Now);

        bool anything = (data.Events is { Count: > 0 }) || (data.Inbox is { Messages.Count: > 0 });
        if (!anything || !cfg.Brains.Enabled) return template;
        // Privacy: calendar and mail text reaches a cloud brain only when both the cloud and "Allow cloud for briefings" are on.
        var brains = MoonLeapSettings.Parse(cfg.ToJson()).Brains;
        if (!(brains.AllowCloud && cfg.Briefing.AllowCloud)) brains.Mode = BrainMode.LocalOnly;
        if (!BrainDesk.CanRoute(brains, BrainTask.Answer, null)) return template;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(brains.TimeoutSeconds + 10));
        try
        {
            var outcome = await BrainDesk.AskAsync(brains, BrainTask.Answer, BriefingComposer.BuildBrainRequest(request, data, now, DateTimeOffset.Now), null, cts.Token);
            if (outcome.Reply is { } reply && BriefingComposer.CleanReply(reply.Text) is { Length: > 20 } said)
            {
                log?.Invoke($"brain {reply.Model} ({outcome.Tier.ToString().ToLowerInvariant()}), {reply.InputTokens}+{reply.OutputTokens} tokens");
                return said;
            }
            log?.Invoke("no brain answered; template: " + outcome.Notes);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { log?.Invoke("brain timed out; template"); }
        return template;
    }

    /// <summary>--briefing ["what's my next meeting"] [--template]: prints the briefing (calendar today and mail when no phrase is given).</summary>
    public static async Task<int> RunCliAsync(string[] args)
    {
        var i = Array.IndexOf(args, "--briefing");
        var phrase = i >= 0 && i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal) ? args[i + 1] : null;
        var request = phrase is null ? new BriefingRequest(true, true, BriefingRange.Today) : BriefingIntents.Match(phrase);
        if (request is null) { Console.WriteLine($"Not recognised as a briefing: \"{phrase}\""); return 2; }
        var cfg = MoonLeap.Platform.Windows.Settings.SettingsStore.LoadFromDisk();
        if (args.Contains("--template")) cfg.Brains.Enabled = false;
        try
        {
            var text = await ComposeAsync(cfg, request, CancellationToken.None, line => Console.WriteLine("  " + line));
            Console.WriteLine(text);
            return 0;
        }
        finally { BrainDesk.Shutdown(); }
    }
}
