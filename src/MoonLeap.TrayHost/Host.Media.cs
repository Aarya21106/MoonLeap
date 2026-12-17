using System.Diagnostics;
using MoonLeap.Core.Apps;
using MoonLeap.Core.Nlu;
using MoonLeap.Core.Ui;
using MoonLeap.Platform.Windows.Apps;
using MoonLeap.Platform.Windows.Input;

namespace MoonLeap.TrayHost;

// Music: the media keys ("pause the music", "next song") and "play <song> on Spotify / YouTube".
internal sealed partial class MoonLeapHost
{
    void Media(MediaAction action)
    {
        // Windows has one play/pause key: "play" and "pause" both press it, so they toggle whatever is playing.
        var (key, title) = action switch
        {
            MediaAction.Next => (MediaKey.Next, "Next track"),
            MediaAction.Previous => (MediaKey.Previous, "Previous track"),
            MediaAction.Stop => (MediaKey.Stop, "Stopped"),
            MediaAction.VolumeUp => (MediaKey.VolumeUp, "Volume up"),
            MediaAction.VolumeDown => (MediaKey.VolumeDown, "Volume down"),
            MediaAction.Mute => (MediaKey.Mute, "Mute on/off"),
            MediaAction.Play => (MediaKey.PlayPause, "Play"),
            MediaAction.Pause => (MediaKey.PlayPause, "Pause"),
            _ => (MediaKey.PlayPause, "Play / pause"),
        };
        Console.WriteLine($"  -> media key: {title}");
        if (dry) return;
        if (action is MediaAction.VolumeUp or MediaAction.VolumeDown) for (int i = 0; i < 4; i++) KeyboardInjector.Media(key); // 4 steps = 8 %
        else KeyboardInjector.Media(key);
        notch.Show(NotchKind.Success, title);
    }

    async Task PlayMusicAsync(PlayMusicIntent play)
    {
        var query = play.Query.Trim();
        // "play Valorant", "play store": an installed app or game by that name is opened, not searched for as a song.
        if (play.App is null && query.Length > 0
            && AppMatcher.Rank(query, catalog.Apps).FirstOrDefault() is { } best && best.Score >= CommandInterpreter.ExecuteThreshold)
        {
            Console.WriteLine($"  -> \"{query}\" is an installed app: opening it");
            await HandleAppAsync("open " + query);
            return;
        }

        var spotify = AppMatcher.Rank("spotify", catalog.Apps).FirstOrDefault(m => m.Score >= CommandInterpreter.ExecuteThreshold)?.App;
        bool useYouTube = play.App == "youtube" || play.App is null && spotify is null;
        if (play.App == "spotify" && spotify is null)
        {
            Console.WriteLine("  Spotify is not installed.");
            notch.Show(NotchKind.Error, "Spotify not found", "It does not seem to be installed");
            return;
        }

        if (useYouTube)
        {
            if (query.Length == 0) { Media(MediaAction.Play); return; }
            var url = "https://www.youtube.com/results?search_query=" + Uri.EscapeDataString(query);
            Console.WriteLine($"  -> YouTube search: \"{query}\"");
            if (dry) return;
            ChromeSearch.OpenUrl(url);
            notch.Show(NotchKind.Success, "YouTube", $"Results for “{NotchPolicy.TailForDisplay(query, 28)}”");
            return;
        }

        if (query.Length == 0)
        {
            // "Open Spotify and play some music": open it, give it a moment, then press play.
            Console.WriteLine("  -> open Spotify, then press play");
            if (dry) return;
            await HandleAppAsync("open spotify");
            await Task.Delay(2500);
            KeyboardInjector.Media(MediaKey.PlayPause);
            notch.Show(NotchKind.Success, "Spotify", "Pressed play");
            return;
        }

        // Spotify's own link opens its search for the song; picking and pressing play on the result is left to the user until
        // MoonLeap can see the screen (a later phase), so nothing unexpected starts playing.
        Console.WriteLine($"  -> Spotify search: \"{query}\"");
        if (dry) return;
        Process.Start(new ProcessStartInfo("spotify:search:" + Uri.EscapeDataString(query)) { UseShellExecute = true })?.Dispose();
        notch.Show(NotchKind.Success, $"“{NotchPolicy.TailForDisplay(query, 24)}” in Spotify", "Press play on the song you want");
    }
}
