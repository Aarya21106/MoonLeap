using MoonLeap.Core.Briefing;
using MoonLeap.Platform.Windows.Briefing;
using MoonLeap.Platform.Windows.Settings;

namespace MoonLeap.Settings.ViewModels;

// Settings > Calendar & email: the ICS address and the app password are saved with DPAPI (BriefingSecrets), never in settings.json.
public sealed partial class SettingsViewModel
{
    private string _calendarStatus = "";
    private string _mailStatus = "";

    public string ImapHost { get => _s.Briefing.ImapHost; set => Set(_s.Briefing.ImapHost, (value ?? "").Trim(), v => _s.Briefing.ImapHost = v); }
    public string ImapUser { get => _s.Briefing.ImapUser; set => Set(_s.Briefing.ImapUser, (value ?? "").Trim(), v => _s.Briefing.ImapUser = v); }
    public bool BriefingAllowCloud { get => _s.Briefing.AllowCloud; set => Set(_s.Briefing.AllowCloud, value, v => _s.Briefing.AllowCloud = v); }

    public bool HasCalendarUrl => BriefingSecrets.Exists(BriefingSecret.CalendarUrl);
    public bool HasMailPassword => BriefingSecrets.Exists(BriefingSecret.MailPassword);
    public string CalendarStatus { get => _calendarStatus.Length > 0 ? _calendarStatus : HasCalendarUrl ? "Saved (encrypted)" : "Not set"; private set { _calendarStatus = value; Raise(); } }
    public string MailStatus { get => _mailStatus.Length > 0 ? _mailStatus : HasMailPassword ? "App password saved (encrypted)" : "Not set"; private set { _mailStatus = value; Raise(); } }

    /// <summary>Saves the calendar address; an error sentence if it is not https.</summary>
    public void SaveCalendarUrl(string url)
    {
        if (BriefingSources.NormalizeIcsUrl(url) is null) { CalendarStatus = "The address must start with https:// (or webcal://)."; return; }
        BriefingSecrets.Save(BriefingSecret.CalendarUrl, url);
        CalendarStatus = "Saved (encrypted)";
        Raise(nameof(HasCalendarUrl));
    }

    public void RemoveCalendarUrl() { BriefingSecrets.Delete(BriefingSecret.CalendarUrl); CalendarStatus = "Not set"; Raise(nameof(HasCalendarUrl)); }

    public void SaveMailPassword(string password)
    {
        try { BriefingSecrets.Save(BriefingSecret.MailPassword, password); MailStatus = "App password saved (encrypted)"; }
        catch (ArgumentException ex) { MailStatus = ex.Message; }
        Raise(nameof(HasMailPassword));
    }

    public void RemoveMailPassword() { BriefingSecrets.Delete(BriefingSecret.MailPassword); MailStatus = "Not set"; Raise(nameof(HasMailPassword)); }

    public async Task TestCalendarAsync()
    {
        CalendarStatus = "Testing…";
        var now = DateTime.Now;
        var (events, error, total) = await Task.Run(() => BriefingSources.ReadCalendarAsync(now.Date, now.Date.AddDays(1), CancellationToken.None));
        CalendarStatus = error ?? $"Works: {total} events in the calendar, {events!.Count} today.";
    }

    public async Task TestMailAsync()
    {
        MailStatus = "Testing…";
        SaveNow();
        var (inbox, error) = await Task.Run(() => BriefingSources.ReadInboxAsync(_s.Briefing, CancellationToken.None));
        MailStatus = error ?? $"Signed in: {inbox!.Unseen} unread in the last {_s.Briefing.MailDays} days. Nothing was marked read.";
    }
}
