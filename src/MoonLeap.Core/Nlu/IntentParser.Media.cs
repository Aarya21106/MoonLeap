using System.Text.RegularExpressions;

namespace MoonLeap.Core.Nlu;

/// <summary>
/// Music and media keys: "pause the music", "next song", "turn it up", "play Believer on Spotify". The phrases are explicit on purpose:
/// bare "stop", "next" and "go back" mean other things ("stop Spotify" quits it, "next desktop" switches desktops), so they are left alone.
/// </summary>
public static partial class IntentParser
{
    // Matched against TextNormalizer.Normalize: lowercase, no punctuation, politeness gone.
    /// <summary>"volume up a little", "reduce the volume little bit": how much is not something a media key can say, so it is dropped.</summary>
    private const string Amount = @"(?:\s+(?:a\s+)?(?:little(?:\s+bit)?|bit|lil|slightly|little\s+more|bit\s+more|more))?";

    /// <summary>"song play", "music pause", "song change": the music named first, then what to do with it.</summary>
    [GeneratedRegex(@"^(?:the\s+|this\s+)?(?:music|song|songs|track|player)\s+(?<v>play|start|pause|stop|resume|next|skip|change|previous)$")]
    private static partial Regex MediaThingThenVerb();

    /// <summary>"play time is over", "play date was fun", "let's play a game", "play cricket": talk about playing, not a song to look for.</summary>
    [GeneratedRegex(@"^(?:time|date|ground|station)\s+(?:is|was|are|were|has|had)\b|^(?:(?:a|an|some|the)\s+)?(?:game|games|match|cricket|football|chess|carrom|ludo|badminton|tennis|hide\s+and\s+seek)(?:\s+(?:with|together|now|today|outside))*(?:\s+(?:with\s+)?(?:me|us|you|them|him|her))?$", Opt)]
    private static partial Regex PlayCompound();

    private const string MusicThing = @"(?:(?:the|my|this|that|some)\s+)?(?:music|song|songs|track|playback|audio|tunes|video|spotify|youtube|player)";

    [GeneratedRegex(@"^(?:play\s*pause|play\s+or\s+pause|toggle\s+(?:the\s+)?(?:music|playback|play|pause))$")] private static partial Regex MediaPlayPause();
    [GeneratedRegex(@"^pause(?:\s+(?:it|" + MusicThing + @"))?$")] private static partial Regex MediaPause();
    [GeneratedRegex(@"^(?:stop\s+(?:playing(?:\s+" + MusicThing + @")?|(?:the|my|this|that)\s+(?:music|song|track|playback|audio)|music|playback)|stop\s+the\s+music\s+playing|(?:kill|cut|end|shut\s+off|turn\s+off)\s+(?:the\s+)?(?:music|song|track|playback|audio))$")]
    private static partial Regex MediaStop();
    [GeneratedRegex(@"^(?:resume|unpause|un\s+pause)(?:\s+(?:playing|the\s+playback))?(?:\s+(?:it|" + MusicThing + @"))?$|^(?:continue|keep|start)\s+playing(?:\s+(?:it|" + MusicThing + @"))?$|^(?:continue|start)\s+(?:the\s+)?music$|^play(?:\s+(?:it|(?:(?:the|my|some|a|this|that)\s+)?(?:music|song|songs|tunes|playback)))?(?:\s+again)?$|^turn\s+on\s+(?:the\s+|some\s+)?music$")]
    private static partial Regex MediaPlay();
    [GeneratedRegex(@"^(?:(?:play\s+(?:the\s+)?)?next\s+(?:song|track)|skip(?:\s+(?:it|this|that|ahead|forward|to\s+(?:the\s+)?next(?:\s+(?:song|track|one))?|(?:this|the|that)\s+(?:song|track|one)))?|change\s+(?:(?:the|this|that)\s+)?(?:song|track)|(?:play\s+)?(?:another|a\s+different|some\s+other|other|different)\s+(?:song|track)|(?:go|move|jump|skip|switch)\s+to\s+(?:the\s+)?next\s+(?:song|track))$")]
    private static partial Regex MediaNext();
    [GeneratedRegex(@"^(?:(?:play\s+(?:the\s+)?)?(?:previous|prev|last)\s+(?:song|track)|go\s+back\s+(?:a|one|to\s+the\s+(?:previous|last))\s+(?:song|track)|back\s+(?:a|one)\s+(?:song|track)|(?:go|move|jump|switch)\s+to\s+(?:the\s+)?(?:previous|prev|last)\s+(?:song|track))$")]
    private static partial Regex MediaPrevious();
    [GeneratedRegex(@"^(?:volume\s+up|(?:turn|crank|pump|bump)\s+(?:it|this|that|the\s+(?:volume|music|sound))\s+up|(?:turn|crank|pump|bump)\s+up\s+(?:the\s+)?(?:volume|music|sound)|(?:increase|raise|boost)\s+(?:the\s+)?(?:volume|sound)|(?:a\s+(?:bit|little)\s+)?louder|make\s+(?:it|the\s+(?:volume|sound|music|song))\s+(?:louder|higher)"
        + @"|(?:the\s+)?(?:volume|sound)\s+(?:up|increase|high|higher|more|louder|raise|boost)|sound\s+up|(?:high|higher|up)\s+(?:the\s+)?volume)" + Amount + "$")]
    private static partial Regex MediaVolumeUp();
    [GeneratedRegex(@"^(?:volume\s+down|turn\s+(?:it|this|that|the\s+(?:volume|music|sound))\s+down|turn\s+down\s+(?:the\s+)?(?:volume|music|sound)|(?:decrease|lower|reduce|low|less)\s+(?:the\s+)?(?:volume|sound)|(?:a\s+(?:bit|little)\s+)?(?:quieter|softer)|make\s+(?:it|the\s+(?:volume|sound|music|song))\s+(?:quieter|softer|lower)"
        + @"|(?:the\s+)?(?:volume|sound)\s+(?:down|decrease|reduce|low|lower|less|softer|quieter))" + Amount + "$")]
    private static partial Regex MediaVolumeDown();
    [GeneratedRegex(@"^(?:un)?mute(?:\s+(?:it|the\s+(?:sound|audio|volume|music|computer|pc|laptop)|sound|audio|volume|music))?$|^(?:the\s+)?(?:volume|sound|audio)\s+(?:mute|off)$")]
    private static partial Regex MediaMute();

    /// <summary>"paws the music", "pores the song": pause misheard, read as it only before the music.</summary>
    [GeneratedRegex(@"^(?:paws|pores|pours)\s+(?=" + MusicThing + "$)")] private static partial Regex HeardAsPause();

    /// <summary>"play Believer on Spotify yeah": an acknowledgement after the app named last is not part of the song.</summary>
    private const string TrailingAck = @"(?:[\s,.!]+(?:yeah|yes|okay|ok|please|thanks|thank\s+you|now))*";

    private const string PlayerApp = @"(?<app>spotify|you\s?tube(?:\s+music)?)";

    // "open Spotify and play Believer", "go to YouTube, then play lofi beats"
    [GeneratedRegex(@"^(?:open|launch|start|go\s+to)\s+" + PlayerApp + @"[,.]?\s+(?:and\s+(?:then\s+)?|then\s+)?play\s+(?<q>\S.*)$", Opt)]
    private static partial Regex OpenPlayerAndPlay();

    // "on Spotify play Believer", "on YouTube, play lofi beats"
    [GeneratedRegex(@"^(?:on|in|using|with)\s+" + PlayerApp + @"[,]?\s+play\s+(?<q>\S.*)$", Opt)]
    private static partial Regex OnPlayerPlay();

    // "play Believer on Spotify", "play Believer by Imagine Dragons on YouTube"
    [GeneratedRegex(@"^play\s+(?<q>\S.*?)\s+(?:on|in|using|with|from|via)\s+" + PlayerApp + TrailingAck + @"$", Opt)]
    private static partial Regex PlayOnPlayer();

    // "play Believer", "play the song Believer", "play me some lofi beats"
    [GeneratedRegex(@"^play\s+(?<q>\S.*)$", Opt)]
    private static partial Regex PlayAnything();

    [GeneratedRegex(@"^(?:me\s+)?(?:(?:the|a)\s+(?:song|track|album|playlist)\s+(?:called\s+|named\s+)?|some\s+)?", Opt)] private static partial Regex QueryLead();
    [GeneratedRegex(@"\s+(?:song|track)$", Opt)] private static partial Regex QueryTail();

    /// <summary>"play this music", "play some songs": nothing particular to look for, so it is just the play key.</summary>
    [GeneratedRegex(@"^(?:(?:me|some|the|my|this|that|a|any|something|anything)\s+)*(?:music|songs?|tracks?|tunes|something|anything|it|playback)?$")]
    private static partial Regex NothingParticular();

    private static MediaIntent? ParseMedia(string raw)
    {
        var n = HeardAsPause().Replace(TextNormalizer.Normalize(raw), "pause ");
        if (n.Length == 0) return null;
        if (MediaPlayPause().IsMatch(n)) return new MediaIntent(MediaAction.PlayPause);
        if (MediaPause().IsMatch(n)) return new MediaIntent(MediaAction.Pause);
        if (MediaStop().IsMatch(n)) return new MediaIntent(MediaAction.Stop);
        if (MediaNext().IsMatch(n)) return new MediaIntent(MediaAction.Next);
        if (MediaPrevious().IsMatch(n)) return new MediaIntent(MediaAction.Previous);
        if (MediaPlay().IsMatch(n)) return new MediaIntent(MediaAction.Play);
        if (MediaVolumeUp().IsMatch(n)) return new MediaIntent(MediaAction.VolumeUp);
        if (MediaVolumeDown().IsMatch(n)) return new MediaIntent(MediaAction.VolumeDown);
        if (MediaMute().IsMatch(n)) return new MediaIntent(MediaAction.Mute);
        if (MediaThingThenVerb().Match(n) is { Success: true } t)
            return new MediaIntent(t.Groups["v"].Value switch
            {
                "pause" => MediaAction.Pause,
                "stop" => MediaAction.Stop,
                "next" or "skip" or "change" => MediaAction.Next,
                "previous" => MediaAction.Previous,
                _ => MediaAction.Play,
            });
        return null;
    }

    /// <summary>
    /// "play Believer on Spotify". When nothing particular is named: "play me a song" is the play key, "play some music on Spotify" is
    /// PlayMusicIntent with an empty query (open the app and play), and "open Spotify and play some music" is null, because that is the
    /// app plus the play key, which CommandSequence splits into two commands.
    /// </summary>
    // Other ways to say play: "put on Believer", "queue up Believer", "listen to Believer", "start playing Believer". Never a person or a
    // thing to wear ("listen to me", "put on your shoes", "put on weight").
    [GeneratedRegex(@"^(?:put\s+on|queue(?:\s+up)?|listen\s+to|start\s+playing|i\s+want\s+to\s+hear)\s+(?!(?:me|us|him|her|them|you|u|it|this|that|my|your|his|their|our|a|an|the\s+(?:kettle|tv|lights?|shoes|jacket|coat))\b)(?!(?:weight|makeup|shoes|clothes|glasses|sunscreen|lipstick|perfume|socks|a\s+show|some\s+clothes)\b)(?=\S)", Opt)]
    private static partial Regex PlaySynonym();

    // "play Believer for me", "play Believer now please": words after the song, kept only when they are all there is ("play Right Now").
    [GeneratedRegex(@"(?<=\S)(?:[\s,]+(?:for\s+me|now|right\s+now|please|pls|quickly|thanks|thank\s+you))+$", Opt)]
    private static partial Regex QueryFillers();

    private static Intent? ParsePlayMusic(string raw)
    {
        raw = PlaySynonym().Replace(raw, "play ", 1);
        if (raw.StartsWith("play ", StringComparison.OrdinalIgnoreCase) && QueryFillers().Replace(raw, "") is { } trimmed && trimmed.Length > 5) raw = trimmed;
        var opened = Match(OpenPlayerAndPlay(), raw);
        var m = opened ?? Match(OnPlayerPlay(), raw) ?? Match(PlayOnPlayer(), raw) ?? Match(PlayAnything(), raw);
        if (m is null) return null;
        if (PlayCompound().IsMatch(m.Groups["q"].Value)) return null;
        string? app = m.Groups["app"].Success
            ? (m.Groups["app"].Value.StartsWith("spot", StringComparison.OrdinalIgnoreCase) ? "spotify" : "youtube")
            : null;
        var query = m.Groups["q"].Value.Trim().Trim('"', '\'', ',', '\u201C', '\u201D', '.', '!', '?').Trim();
        var stripped = QueryTail().Replace(QueryLead().Replace(query, ""), "").Trim().Trim('"', '\'', '\u201C', '\u201D').Trim();
        // "the believer song": "the" goes with "song", it is not part of the name.
        if (QueryTail().IsMatch(query) && stripped.StartsWith("the ", StringComparison.OrdinalIgnoreCase) && stripped.Length > 4) stripped = stripped[4..];
        if (stripped.Length > 0) query = stripped;
        if (NothingParticular().IsMatch(TextNormalizer.Normalize(m.Groups["q"].Value)) || NothingParticular().IsMatch(TextNormalizer.Normalize(query)))
            return opened is not null ? null : app is null ? new MediaIntent(MediaAction.Play) : new PlayMusicIntent("", app);
        return new PlayMusicIntent(query, app);
    }
}
