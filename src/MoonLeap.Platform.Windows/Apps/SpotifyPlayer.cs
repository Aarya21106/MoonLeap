using System.Diagnostics;
using MoonLeap.Core.Media;
using MoonLeap.Platform.Windows.Automation;
using Windows.Win32.Foundation;

namespace MoonLeap.Platform.Windows.Apps;

/// <summary>
/// "Play Believer on Spotify": opens Spotify's own search for the song, waits for the results, and presses the play button of the
/// best match through UI Automation (Spotify labels them "Play &lt;title&gt;"). No account access, no web API: the same button a
/// person would press, found by its name.
/// </summary>
public static class SpotifyPlayer
{
    /// <summary>What happened: the title that was started, or why nothing was.</summary>
    public sealed record PlayResult(bool Played, string? Title, string Detail);

    /// <param name="autoPlay">False: only open the search (the user said "play X" without naming music or Spotify).</param>
    public static async Task<PlayResult> PlayAsync(string query, bool autoPlay, CancellationToken ct = default)
    {
        // A cold start (Spotify not running) takes far longer than a warm search.
        var timeout = TimeSpan.FromSeconds(MainWindow() == 0 ? 20 : 10);
        Process.Start(new ProcessStartInfo("spotify:search:" + Uri.EscapeDataString(query)) { UseShellExecute = true })?.Dispose();
        if (!autoPlay) return new(false, null, "Search opened in Spotify");
        var words = SongMatcher.Words(query);
        var until = Stopwatch.GetTimestamp() + (long)(timeout.TotalSeconds * Stopwatch.Frequency);
        // Results from an earlier search can still be on screen for a moment: give the new page a head start.
        await Task.Delay(900, ct).ConfigureAwait(false);
        while (Stopwatch.GetTimestamp() < until)
        {
            ct.ThrowIfCancellationRequested();
            var window = MainWindow();
            if (window != 0)
            {
                var pressed = await Task.Run(() => RawUia.InvokeBestButton((HWND)window, name => SongMatcher.Score(name, words) is var score && score >= SongMatcher.AutoPlay ? score : 0), ct).ConfigureAwait(false);
                if (pressed is not null)
                {
                    var title = SongMatcher.TitleOf(pressed);
                    // Confirm it really started: Spotify's main play button turns into "Pause".
                    for (int i = 0; i < 10; i++)
                    {
                        await Task.Delay(250, ct).ConfigureAwait(false);
                        if (await Task.Run(() => RawUia.HasButton((HWND)window, "Pause"), ct).ConfigureAwait(false)) return new(true, title, "Playing");
                    }
                    return new(true, title, "Pressed play");
                }
            }
            await Task.Delay(300, ct).ConfigureAwait(false);
        }
        return new(false, null, "No exact match in Spotify");
    }

    private static nint MainWindow()
    {
        foreach (var p in Process.GetProcessesByName("Spotify"))
        {
            using (p)
            {
                if (p.MainWindowHandle != 0) return p.MainWindowHandle;
            }
        }
        return 0;
    }
}
