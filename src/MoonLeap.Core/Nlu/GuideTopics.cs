namespace MoonLeap.Core.Nlu;

/// <summary>Something to say, and how to try it right now.</summary>
public sealed record GuideExample(string Say, string TryIt);

/// <summary>
/// One section of the guide in plain words: what it is, examples with a "try it" hint, and short notes. <see cref="Groups"/> are the
/// <see cref="CommandCatalog"/> groups listed under it; <see cref="Titles"/> adds single catalog entries from other groups.
/// </summary>
public sealed record GuideTopic(
    string Id, string Title, string Summary, string Body,
    IReadOnlyList<GuideExample> Examples, IReadOnlyList<string> Notes,
    IReadOnlyList<string> Groups, IReadOnlyList<string> Titles);

/// <summary>The guide's sections, in reading order. Settings pages link to them by <see cref="GuideTopic.Id"/>.</summary>
public static class GuideTopics
{
    public const string Talk = "Talk", Dictate = "Dictate", Apps = "Apps & windows", Browser = "Browser", Editing = "Editing", Music = "Music",
        Screen = "Screen questions", Agent = "Agent tasks", Brains = "Brains", Privacy = "Privacy";

    private const string HoldTalk = "Hold Ctrl+Win, say it, let go.";

    public static IReadOnlyList<GuideTopic> All { get; } =
    [
        new(Talk, "Talk to MoonLeap",
            "Hold Ctrl+Win and speak, or say “Hey Moon”.",
            "Hold Ctrl and the Windows key together, say what you want, and let go: MoonLeap does it. The notch at the top of the screen shows what it heard and what it did. With “Hey Moon” turned on (Speech page) you don't need the keys: say “Hey Moon”, then the command; a short pause ends it. Press Esc while it listens to cancel.",
            [
                new("open Spotify", HoldTalk),
                new("Hey Moon, open downloads", "Turn on Hey Moon on the Speech page, then say it from your chair."),
                new("yes", "When MoonLeap asks “Close Cursor?”, answer out loud, or press Y or N."),
            ],
            [
                "Speak normally. Everyday words, slang and Tanglish work: “Spotify open pannu”.",
                "If it mishears a name it asks “Did you mean…?”. Confirm once and it remembers.",
            ],
            [CommandCatalog.GroupAnswers], []),

        new(Dictate, "Dictate",
            "Hold Right Alt and speak: your words are typed where the cursor is.",
            "Click where you want to type (an email, a chat, a document), hold the Right Alt key, speak, and let go. MoonLeap types what you said, with capitals and punctuation. It works in any app and never types into password boxes.",
            [
                new("I'll be there in five minutes", "Click in Notepad, hold Right Alt, say it, let go."),
                new("hello comma how are you question mark", "Say the punctuation you want while holding Right Alt."),
                new("new line", "Say it while dictating to start a new line."),
                new("scratch that", "Right after dictating, hold Ctrl+Win and say it: the last words are removed."),
            ],
            [
                "Dictation page: a relaxed style for chats, snippets (“my address” types your address) and words it should spell your way.",
                "Fillers like “um” and “uh” are removed.",
            ],
            [], ["Dictate anywhere"]),

        new(Apps, "Apps & windows",
            "Open, close and arrange apps, desktops and folders.",
            "Say an app's name to open it or bring it to the front. Close it the same way; it can still ask you to save. Maximize, minimize, move apps between virtual desktops, and open folders like Downloads.",
            [
                new("open Spotify", HoldTalk),
                new("close Chrome", HoldTalk),
                new("maximize Chrome", "Open Chrome, then hold Ctrl+Win and say it."),
                new("move Chrome to desktop 2", HoldTalk),
                new("open downloads", HoldTalk),
            ],
            [
                "“Force close” ends a frozen app at once. MoonLeap always asks first, because unsaved work is lost.",
                "Each kind of command has a switch on the Commands page.",
            ],
            [CommandCatalog.GroupApps, CommandCatalog.GroupWindows, CommandCatalog.GroupFiles], []),

        new(Browser, "Browser",
            "Tabs, websites, scrolling and going back, hands-free.",
            "These work in the browser in front (Chrome, Edge, Firefox, Brave) and run instantly, with no brain needed.",
            [
                new("new tab", "Open Chrome or Edge, then hold Ctrl+Win and say it."),
                new("go to youtube.com", "Hold Ctrl+Win and say the address."),
                new("scroll down", "On a long page, hold Ctrl+Win and say it. Say “again” to keep going."),
                new("go back", "After clicking a link, hold Ctrl+Win and say it."),
            ],
            ["“Search Chrome for…” opens a Google search even when Chrome is not open."],
            [CommandCatalog.GroupBrowser], ["Search in Chrome"]),

        new(Editing, "Editing",
            "Select, copy, erase, undo and save without the keyboard.",
            "These press the usual shortcuts in the app in front, so they work in Word, Notepad, VS Code, browsers and most other apps.",
            [
                new("select all", "Click in a document, then hold Ctrl+Win and say it."),
                new("erase it", "Click in a text box with text in it, then say it. Say “undo” to bring the text back."),
                new("undo", HoldTalk),
                new("save", "In a document with changes, hold Ctrl+Win and say it."),
            ],
            ["“Erase it” only works in a text box, so it can never empty a folder in File Explorer."],
            [CommandCatalog.GroupEditing], []),

        new(Music, "Music",
            "Play, pause, skip and change the volume.",
            "MoonLeap presses the media keys, so it works with Spotify, YouTube in the browser and most players. Name a song to play it on Spotify or YouTube.",
            [
                new("pause the music", "While something is playing, hold Ctrl+Win and say it."),
                new("next song", HoldTalk),
                new("play Believer on Spotify", HoldTalk),
                new("turn it up", HoldTalk),
            ],
            ["Windows has one play/pause key, so “play” and “pause” both toggle."],
            [], ["Music controls", "Play a song"]),

        new(Screen, "Screen questions",
            "Ask about what you see: “what's on my screen”, “where is…”, “how do I…”.",
            "MoonLeap can look at the window in front to answer a question, point at a button you can't find, or show you the steps for something. Nothing is clicked when you ask “where is” or “how do I”: the Moon flies to the right place and the notch tells you what to do.",
            [
                new("what's on my screen", "Hold Ctrl+Win and ask while the window is in front."),
                new("where is the Wi-Fi setting", "Open Windows Settings, then hold Ctrl+Win and ask."),
                new("how do I change my wallpaper", "Hold Ctrl+Win and ask. Follow the Moon."),
            ],
            [
                "The screen is read only when you ask, and is not saved.",
                "It needs a brain (Brains page). A picture is sent to a cloud brain only if you allowed cloud brains.",
            ],
            [CommandCatalog.GroupScreen], []),

        new(Agent, "Agent tasks",
            "Longer jobs done step by step on your screen. Esc twice stops.",
            "When what you ask takes several steps, MoonLeap's brain reads the window in front and works through it, showing each step on the notch. You can watch, or keep working.",
            [
                new("open Notepad and write a shopping list", "Hold Ctrl+Win and describe the task in one sentence."),
                new("turn on dark mode", "Hold Ctrl+Win and say it. Press Esc twice to stop."),
            ],
            [
                "Press Esc twice quickly to stop a task at any time.",
                "It asks before anything risky: sending a message, deleting, buying, or closing something unsaved.",
                "It never types into password boxes.",
            ],
            [CommandCatalog.GroupAgent], []),

        new(Brains, "Brains",
            "The language model that understands harder sentences. Local is free and private.",
            "Simple commands run instantly without a brain. For anything else MoonLeap asks a brain. The built-in brain (Gemma) runs on this PC: free, private, and about a second per command. If you already use Ollama, MoonLeap can use your Gemma model there instead. A cloud brain (Groq, OpenAI, Gemini, Claude…) is optional, uses your own API key, and is only used when you turn on “Allow cloud brains”.",
            [],
            [
                "Local brain: nothing leaves your PC and it costs nothing. It needs about 4 GB of memory.",
                "Cloud brain: your words go to that company. Cost is on your own account; set a daily limit on the Brains page.",
                "Apps on the privacy list (password managers) are never sent to a cloud brain.",
            ],
            [], []),

        new(Privacy, "Privacy",
            "What stays on your PC, and what can leave it.",
            "By default everything happens on this PC: your voice is turned into text here, the “Hey Moon” listener runs here, and the built-in brain runs here. Nothing is uploaded and nothing is recorded.",
            [],
            [
                "Stays on this PC: your voice, settings, contacts, nicknames and app usage counts.",
                "Leaves only if you choose: Cloud speech (Groq) sends recordings; a cloud brain gets the words of a command, and the screen when you ask about it.",
                "Recordings are kept only if you turn on “Save recordings for debugging” (Privacy & data page).",
                "API keys are encrypted for your Windows account and never written to settings.json.",
            ],
            [], []),
    ];

    public static GuideTopic? Find(string? id) => All.FirstOrDefault(t => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase));
}
