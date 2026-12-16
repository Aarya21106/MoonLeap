using MoonLeap.Core.Apps;
using MoonLeap.Core.Nlu;

namespace MoonLeap.Core.Tests;

public class WindowAndDesktopTests
{
    private static readonly AppEntry[] Installed = [new("Google Chrome", "chrome-id"), new("Spotify", "spotify-id"), new("Notepad", "notepad-id")];
    private static readonly AppEntry[] Running = [new("Google Chrome", "chrome", ["chrome"]), new("Spotify", "Spotify", ["Spotify"])];

    private static Interpretation Run(string text) => CommandInterpreter.Interpret(text, Installed, () => Running);

    [Theory]
    [InlineData("maximize chrome", CommandVerb.Maximize, "Google Chrome")]
    [InlineData("Maximise Chrome.", CommandVerb.Maximize, "Google Chrome")]
    [InlineData("minimize spotify", CommandVerb.Minimize, "Spotify")]
    [InlineData("minimise Spotify", CommandVerb.Minimize, "Spotify")]
    [InlineData("hide spotify", CommandVerb.Minimize, "Spotify")]            // hide is minimize: the taskbar button stays
    [InlineData("restore chrome", CommandVerb.Restore, "Google Chrome")]
    [InlineData("full screen chrome", CommandVerb.FullScreen, "Google Chrome")]
    [InlineData("make chrome full screen", CommandVerb.FullScreen, "Google Chrome")]
    [InlineData("chrome fullscreen", CommandVerb.FullScreen, "Google Chrome")]
    [InlineData("chrome for screen", CommandVerb.FullScreen, "Google Chrome")]   // "full" heard as "for"
    [InlineData("make spotify maximized", CommandVerb.Maximize, "Spotify")]
    public void WindowVerbsActOnTheRunningApp(string said, CommandVerb verb, string app)
    {
        var r = Run(said);
        Assert.Equal(InterpretationKind.Execute, r.Kind);
        Assert.Equal(verb, r.Verb);
        Assert.Equal(app, Assert.Single(r.Apps).DisplayName);
    }

    [Fact]
    public void WindowVerbsOnlySeeRunningApps() =>
        Assert.Equal(InterpretationKind.NotFound, Run("minimize notepad").Kind);

    [Theory]
    [InlineData("open chrome full screen", CommandVerb.FullScreen)]
    [InlineData("open chrome in full screen", CommandVerb.FullScreen)]
    [InlineData("launch spotify maximized", CommandVerb.Maximize)]
    public void OpenCanAskForAWindowChangeAfterwards(string said, CommandVerb then)
    {
        var r = Run(said);
        Assert.Equal(InterpretationKind.Execute, r.Kind);
        Assert.Equal(CommandVerb.Open, r.Verb);
        Assert.Equal(then, r.Then);
    }

    [Theory]
    [InlineData("minimize this window")]
    [InlineData("maximize it")]
    [InlineData("minimize window")]
    public void ThisWindowMeansTheOneInFront(string said)
    {
        var cmd = CommandParser.Parse(said)!;
        Assert.True(ParsedCommand.IsWindowVerb(cmd.Verb));
        Assert.True(CommandParser.IsForegroundReference(cmd.Target));
    }

    [Theory]
    [InlineData("new desktop", DesktopAction.Go, DesktopWhere.New, 0)]
    [InlineData("Create a new virtual desktop.", DesktopAction.Go, DesktopWhere.New, 0)]
    [InlineData("add a desktop", DesktopAction.Go, DesktopWhere.New, 0)]
    [InlineData("next desktop", DesktopAction.Go, DesktopWhere.Next, 0)]
    [InlineData("switch to the previous desktop", DesktopAction.Go, DesktopWhere.Previous, 0)]
    [InlineData("go to desktop 2", DesktopAction.Go, DesktopWhere.Number, 2)]
    [InlineData("D2", DesktopAction.Go, DesktopWhere.Number, 2)]
    [InlineData("go to D 3", DesktopAction.Go, DesktopWhere.Number, 3)]
    [InlineData("Close D2.", DesktopAction.Close, DesktopWhere.Number, 2)]
    [InlineData("go to desktop two", DesktopAction.Go, DesktopWhere.Number, 2)]
    [InlineData("go to desktop to", DesktopAction.Go, DesktopWhere.Number, 2)]      // "two" heard as "to"
    [InlineData("switch to desktop for", DesktopAction.Go, DesktopWhere.Number, 4)] // "four" heard as "for"
    [InlineData("switch to desk top 3", DesktopAction.Go, DesktopWhere.Number, 3)]
    [InlineData("show desktop number 3", DesktopAction.Go, DesktopWhere.Number, 3)]
    public void ParsesDesktopSwitching(string said, DesktopAction action, DesktopWhere where, int number)
    {
        var intent = Assert.IsType<DesktopIntent>(IntentParser.Parse(said));
        Assert.Equal(action, intent.Action);
        Assert.Equal(new DesktopTarget(where, number), intent.Target);
        Assert.Null(intent.App);
    }

    [Theory]
    [InlineData("move chrome to desktop 2", "chrome", DesktopWhere.Number, 2)]
    [InlineData("Move VS Code to D2.", "VS Code", DesktopWhere.Number, 2)]
    [InlineData("send chrome to d1", "chrome", DesktopWhere.Number, 1)]
    [InlineData("send Chrome to desktop two", "Chrome", DesktopWhere.Number, 2)]
    [InlineData("move spotify to a new desktop", "spotify", DesktopWhere.New, 0)]
    [InlineData("move chrome to the next desktop", "chrome", DesktopWhere.Next, 0)]
    [InlineData("move this to desktop 3", null, DesktopWhere.Number, 3)]
    [InlineData("send this window to a new desktop", null, DesktopWhere.New, 0)]
    public void ParsesMovingAnAppToADesktop(string said, string? app, DesktopWhere where, int number)
    {
        var intent = Assert.IsType<DesktopIntent>(IntentParser.Parse(said));
        Assert.Equal(DesktopAction.Move, intent.Action);
        Assert.Equal(new DesktopTarget(where, number), intent.Target);
        Assert.Equal(app, intent.App, ignoreCase: true);
    }

    [Theory]
    [InlineData("open notepad on a new desktop", "notepad", DesktopWhere.New, 0)]
    [InlineData("open Notepad on desktop 2", "Notepad", DesktopWhere.Number, 2)]
    [InlineData("Open VS Code in D2.", "VS Code", DesktopWhere.Number, 2)]
    [InlineData("launch chrome in desktop three", "chrome", DesktopWhere.Number, 3)]
    public void ParsesOpeningAnAppOnADesktop(string said, string app, DesktopWhere where, int number)
    {
        var intent = Assert.IsType<DesktopIntent>(IntentParser.Parse(said));
        Assert.Equal(DesktopAction.Open, intent.Action);
        Assert.Equal(new DesktopTarget(where, number), intent.Target);
        Assert.Equal(app, intent.App, ignoreCase: true);
    }

    [Theory]
    [InlineData("go to desktop")]          // Voice Access's "show the desktop", not a virtual desktop
    [InlineData("open desktop")]
    [InlineData("go to desktop 0")]
    [InlineData("move chrome to desktop")] // no number: nothing to move to
    public void DesktopWordsWithoutATargetAreNotDesktopCommands(string said) =>
        Assert.IsNotType<DesktopIntent>(IntentParser.Parse(said));

    [Theory]
    [InlineData("open chrome")]
    [InlineData("open the family group")]
    [InlineData("move on")]
    public void OrdinaryCommandsAreNotDesktopCommands(string said) => Assert.IsNotType<DesktopIntent>(IntentParser.Parse(said));
}

/// <summary>Ordinary speech must not run a command just because some of its words resemble an app name.</summary>
public class MumbledVerbGuardTests
{
    private static readonly AppEntry[] Installed = [new("WhatsApp", "wa"), new("Word", "word"), new("WezTerm - Wez's Terminal Emulator", "wez"), new("Spotify", "sp"), new("Google Chrome", "gc"), new("Notepad", "np")];
    private static readonly AppEntry[] Running =
    [
        new("Word", "WINWORD", ["WINWORD"]), new("WezTerm - Wez's Terminal Emulator", "wezterm-gui", ["wezterm-gui"]),
        new("WhatsApp", "WhatsApp.Root", ["WhatsApp.Root"]), new("Spotify", "Spotify", ["Spotify"]), new("Google Chrome", "chrome", ["chrome"]), new("Notepad", "Notepad", ["Notepad"]),
    ];
    private static readonly AppEntry[] Tools = SystemSettings.Entries.ToArray();

    // A user who opens WhatsApp all the time gets a large preference for it, which must not turn "what about" into "open WhatsApp".
    private static double Prior(AppEntry a) => a.DisplayName == "WhatsApp" ? 0.18 : 0;

    private static Interpretation Run(string said) => CommandInterpreter.Interpret(said, Installed, () => Running, Prior, Tools);

    [Theory]
    [InlineData("No, what about")]
    [InlineData("No what about it")]
    [InlineData("what about")]
    [InlineData("Desktop one")]
    [InlineData("Move whatsapp to disturb")]    // a garbled "desktop 2" must not become "close WhatsApp"
    [InlineData("put spotify on")]               // sounds 0.52 like "quit"
    [InlineData("take notepad to")]
    public void SpeechThatIsNotACommandRunsNothing(string said) => Assert.NotEqual(InterpretationKind.Execute, Run(said).Kind);

    [Theory]
    [InlineData("Claude display settings")]       // "close display settings", heard as "Claude"
    [InlineData("Claude installed apps")]
    public void AClearlyMumbledVerbStillWorks(string said)
    {
        var r = Run(said);
        Assert.Equal(InterpretationKind.Execute, r.Kind);
        Assert.Equal(CommandVerb.Close, r.Verb);
    }

    [Theory]
    [InlineData("Desktop one", 1)]
    [InlineData("desktop two", 2)]
    [InlineData("Desktop 3.", 3)]
    public void ABareDesktopNumberGoesThere(string said, int number)
    {
        var intent = Assert.IsType<DesktopIntent>(IntentParser.Parse(said));
        Assert.Equal(new DesktopTarget(DesktopWhere.Number, number), intent.Target);
    }
}

public class DesktopCloseAndNameTests
{
    [Theory]
    [InlineData("Close Desktop Two.", DesktopWhere.Number, 2)]
    [InlineData("close desktop 3", DesktopWhere.Number, 3)]
    [InlineData("remove desktop number two", DesktopWhere.Number, 2)]
    [InlineData("close this desktop", DesktopWhere.Current, 0)]
    [InlineData("close the current virtual desktop", DesktopWhere.Current, 0)]
    public void ParsesClosingADesktop(string said, DesktopWhere where, int number)
    {
        var intent = Assert.IsType<DesktopIntent>(IntentParser.Parse(said));
        Assert.Equal(DesktopAction.Close, intent.Action);
        Assert.Equal(new DesktopTarget(where, number), intent.Target);
    }

    [Theory]
    [InlineData("close desktop")]            // could be an app or a settings page
    [InlineData("close desktop icon settings")]
    [InlineData("close remote desktop")]
    public void ClosingWithoutANumberIsNotADesktopCommand(string said) => Assert.IsNotType<DesktopIntent>(IntentParser.Parse(said));

    [Fact]
    public void AStutteredAppNameIsCollapsed() =>
        Assert.Equal("whatsapp", Assert.IsType<DesktopIntent>(IntentParser.Parse("Move WhatsApp WhatsApp WhatsApp to Desktop 2")).App);
}

/// <summary>The many spoken forms of window size, desktops and show-desktop.</summary>
public class SpokenPhraseTests
{
    private static ParsedCommand? Cmd(string said) => (IntentParser.Parse(said) as AppIntent)?.Command;

    [Theory]
    [InlineData("make chrome bigger", CommandVerb.Maximize, "chrome")]
    [InlineData("make chrome big", CommandVerb.Maximize, "chrome")]
    [InlineData("enlarge chrome", CommandVerb.Maximize, "chrome")]
    [InlineData("expand this", CommandVerb.Maximize, "this")]
    [InlineData("max chrome", CommandVerb.Maximize, "chrome")]
    [InlineData("chrome maximize", CommandVerb.Maximize, "chrome")]
    [InlineData("spotify bigger", CommandVerb.Maximize, "spotify")]
    [InlineData("chrome full screen mode", CommandVerb.FullScreen, "chrome")]
    [InlineData("put chrome in full screen", CommandVerb.FullScreen, "chrome")]
    [InlineData("min chrome", CommandVerb.Minimize, "chrome")]
    [InlineData("min this", CommandVerb.Minimize, "this")]
    [InlineData("chrome minimize", CommandVerb.Minimize, "chrome")]
    [InlineData("spotify hide", CommandVerb.Minimize, "spotify")]
    [InlineData("send chrome to the taskbar", CommandVerb.Minimize, "chrome")]
    [InlineData("put it on the taskbar", CommandVerb.Minimize, "it")]
    [InlineData("chrome to the taskbar", CommandVerb.Minimize, "chrome")]
    [InlineData("get this out of the way", CommandVerb.Minimize, "this")]
    [InlineData("put chrome away", CommandVerb.Minimize, "chrome")]
    [InlineData("tuck it away", CommandVerb.Minimize, "it")]
    [InlineData("move it aside", CommandVerb.Minimize, "it")]
    [InlineData("park spotify", CommandVerb.Minimize, "spotify")]
    [InlineData("background chrome", CommandVerb.Minimize, "chrome")]
    [InlineData("drop it down", CommandVerb.Minimize, "it")]
    [InlineData("shrink this", CommandVerb.Shrink, "this")]
    [InlineData("make it smaller", CommandVerb.Shrink, "it")]
    [InlineData("make chrome small", CommandVerb.Shrink, "chrome")]
    [InlineData("bring chrome back", CommandVerb.Restore, "chrome")]
    [InlineData("get chrome back", CommandVerb.Restore, "chrome")]
    [InlineData("unhide spotify", CommandVerb.Restore, "spotify")]
    [InlineData("unminimize chrome", CommandVerb.Restore, "chrome")]
    [InlineData("pop it back up", CommandVerb.Restore, "it")]
    [InlineData("put it back", CommandVerb.Restore, "it")]
    [InlineData("chrome back", CommandVerb.Restore, "chrome")]
    [InlineData("show spotify again", CommandVerb.Restore, "spotify")]
    [InlineData("restore down chrome", CommandVerb.Restore, "chrome")]
    [InlineData("make it a window", CommandVerb.Restore, "it")]
    [InlineData("put chrome in a window", CommandVerb.Restore, "chrome")]
    public void WindowSizePhrases(string said, CommandVerb verb, string target)
    {
        var cmd = Cmd(said);
        Assert.NotNull(cmd);
        Assert.Equal(verb, cmd!.Verb);
        Assert.Equal(target, cmd.Target);
    }

    [Theory]
    [InlineData("bigger", CommandVerb.Maximize)]
    [InlineData("smaller", CommandVerb.Shrink)]
    [InlineData("full screen", CommandVerb.FullScreen)]
    [InlineData("go full screen", CommandVerb.FullScreen)]
    [InlineData("full screen mode", CommandVerb.FullScreen)]
    [InlineData("fill the screen", CommandVerb.Maximize)]
    [InlineData("exit full screen", CommandVerb.Restore)]
    [InlineData("leave full screen", CommandVerb.Restore)]
    [InlineData("get out of full screen", CommandVerb.Restore)]
    [InlineData("restore down", CommandVerb.Restore)]
    [InlineData("unmaximize", CommandVerb.Restore)]
    [InlineData("windowed mode", CommandVerb.Restore)]
    [InlineData("normal size", CommandVerb.Restore)]
    [InlineData("make it normal", CommandVerb.Restore)]
    public void WindowPhrasesWithNoAppMeanTheWindowInFront(string said, CommandVerb verb)
    {
        var cmd = Cmd(said);
        Assert.NotNull(cmd);
        Assert.Equal(verb, cmd!.Verb);
        Assert.True(CommandParser.IsForegroundReference(cmd.Target));
    }

    [Theory]
    [InlineData("minimize the one in front")]
    [InlineData("maximize the front window")]
    [InlineData("minimize whatever's in front")]
    [InlineData("hide the top window")]
    public void WindowInFrontWordings(string said)
    {
        var cmd = Cmd(said);
        Assert.NotNull(cmd);
        Assert.True(CommandParser.IsForegroundReference(cmd!.Target));
    }

    [Theory]
    [InlineData("show desktop")]
    [InlineData("show the desktop")]
    [InlineData("show me the desktop")]
    [InlineData("go to the desktop")]
    [InlineData("go to desktop")]
    [InlineData("minimize all")]
    [InlineData("minimize everything")]
    [InlineData("hide everything")]
    [InlineData("hide all the windows")]
    [InlineData("clear the screen")]
    [InlineData("get everything out of the way")]
    public void ShowDesktop(string said) => Assert.IsType<ShowDesktopIntent>(IntentParser.Parse(said));

    // Phrases the design deliberately leaves alone: they need the window's state, or mean something else.
    [Theory]
    [InlineData("show chrome")]
    [InlineData("zoom chrome")]
    [InlineData("snap chrome left")]
    [InlineData("half screen")]
    [InlineData("split screen")]
    [InlineData("make the text bigger")]
    [InlineData("go back")]
    [InlineData("call mom back")]
    [InlineData("bring me back")]
    [InlineData("restore")]
    [InlineData("store")]
    [InlineData("many mice")]
    [InlineData("mini mice")]
    [InlineData("kill the window")]
    public void LeftUnmatchedOnPurpose(string said)
    {
        var cmd = Cmd(said);
        Assert.False(IntentParser.Parse(said) is ShowDesktopIntent or DesktopIntent);
        Assert.False(cmd is { Verb: CommandVerb.Maximize or CommandVerb.Minimize or CommandVerb.Restore or CommandVerb.Shrink or CommandVerb.FullScreen },
            $"\"{said}\" must not be a window change");
    }

    [Theory]
    [InlineData("another desktop")]
    [InlineData("one more desktop")]
    [InlineData("add another desktop")]
    [InlineData("give me a desktop")]
    [InlineData("give me a new desktop")]
    [InlineData("fresh desktop")]
    [InlineData("blank desktop")]
    [InlineData("new workspace")]
    [InlineData("new space")]
    [InlineData("add a workspace")]
    [InlineData("another space")]
    public void NewDesktopPhrases(string said)
    {
        var intent = Assert.IsType<DesktopIntent>(IntentParser.Parse(said));
        Assert.Equal(DesktopAction.Go, intent.Action);
        Assert.Equal(DesktopWhere.New, intent.Target.Where);
    }

    [Theory]
    [InlineData("second desktop", DesktopWhere.Number, 2)]
    [InlineData("go to the second desktop", DesktopWhere.Number, 2)]
    [InlineData("take me to desktop 2", DesktopWhere.Number, 2)]
    [InlineData("bring me to desktop 2", DesktopWhere.Number, 2)]
    [InlineData("switch over to desktop 2", DesktopWhere.Number, 2)]
    [InlineData("back to desktop 1", DesktopWhere.Number, 1)]
    [InlineData("go back to the first desktop", DesktopWhere.Number, 1)]
    [InlineData("first desktop", DesktopWhere.Number, 1)]
    [InlineData("fifth desktop", DesktopWhere.Number, 5)]
    [InlineData("the last desktop", DesktopWhere.Last, 0)]
    [InlineData("go to the last one", DesktopWhere.Last, 0)]
    [InlineData("go to the second one", DesktopWhere.Number, 2)]
    [InlineData("desk 2", DesktopWhere.Number, 2)]
    [InlineData("sec desktop", DesktopWhere.Number, 2)]
    [InlineData("fast desktop", DesktopWhere.Number, 1)]
    [InlineData("switch desktop", DesktopWhere.Other, 0)]
    [InlineData("flip desktops", DesktopWhere.Other, 0)]
    [InlineData("other desktop", DesktopWhere.Other, 0)]
    [InlineData("the other desktop", DesktopWhere.Other, 0)]
    [InlineData("desktop left", DesktopWhere.Previous, 0)]
    [InlineData("desktop right", DesktopWhere.Next, 0)]
    [InlineData("next workspace", DesktopWhere.Next, 0)]
    [InlineData("next space", DesktopWhere.Next, 0)]
    [InlineData("previous space", DesktopWhere.Previous, 0)]
    public void GoToDesktopPhrases(string said, DesktopWhere where, int number)
    {
        var intent = Assert.IsType<DesktopIntent>(IntentParser.Parse(said));
        Assert.Equal(DesktopAction.Go, intent.Action);
        Assert.Equal(new DesktopTarget(where, number), intent.Target);
    }

    [Theory]
    [InlineData("throw chrome on desktop 2", "chrome", DesktopWhere.Number, 2)]
    [InlineData("stick chrome on desktop 2", "chrome", DesktopWhere.Number, 2)]
    [InlineData("drop spotify on the second desktop", "spotify", DesktopWhere.Number, 2)]
    [InlineData("shift this to desktop 2", null, DesktopWhere.Number, 2)]
    [InlineData("slide this over to desktop 2", null, DesktopWhere.Number, 2)]
    [InlineData("put this on the other desktop", null, DesktopWhere.Other, 0)]
    [InlineData("chrome to desktop 2", "chrome", DesktopWhere.Number, 2)]
    [InlineData("this to desktop 2", null, DesktopWhere.Number, 2)]
    [InlineData("move chrome over to desktop 2", "chrome", DesktopWhere.Number, 2)]
    [InlineData("move chrome to the last desktop", "chrome", DesktopWhere.Last, 0)]
    public void MoveToDesktopPhrases(string said, string? app, DesktopWhere where, int number)
    {
        var intent = Assert.IsType<DesktopIntent>(IntentParser.Parse(said));
        Assert.Equal(DesktopAction.Move, intent.Action);
        Assert.Equal(new DesktopTarget(where, number), intent.Target);
        Assert.Equal(app, intent.App);
    }

    [Theory]
    [InlineData("run notepad on desktop 2", "notepad", DesktopWhere.Number, 2)]
    [InlineData("start notepad on the second desktop", "notepad", DesktopWhere.Number, 2)]
    [InlineData("fire up notepad on a new desktop", "notepad", DesktopWhere.New, 0)]
    [InlineData("notepad on desktop 2", "notepad", DesktopWhere.Number, 2)]
    [InlineData("i want notepad on desktop 2", "notepad", DesktopWhere.Number, 2)]
    [InlineData("can i have notepad on a new desktop", "notepad", DesktopWhere.New, 0)]
    [InlineData("put notepad on desktop 2", "notepad", DesktopWhere.Number, 2)] // works whether or not Notepad is open
    public void OpenOnDesktopPhrases(string said, string app, DesktopWhere where, int number)
    {
        var intent = Assert.IsType<DesktopIntent>(IntentParser.Parse(said));
        Assert.Equal(DesktopAction.Open, intent.Action);
        Assert.Equal(new DesktopTarget(where, number), intent.Target);
        Assert.Equal(app, intent.App);
    }

    [Theory]
    [InlineData("remove this desktop", DesktopWhere.Current, 0)]
    [InlineData("delete this desktop", DesktopWhere.Current, 0)]
    [InlineData("get rid of this desktop", DesktopWhere.Current, 0)]
    [InlineData("drop this desktop", DesktopWhere.Current, 0)]
    [InlineData("close the last desktop", DesktopWhere.Last, 0)]
    public void CloseDesktopPhrases(string said, DesktopWhere where, int number)
    {
        var intent = Assert.IsType<DesktopIntent>(IntentParser.Parse(said));
        Assert.Equal(DesktopAction.Close, intent.Action);
        Assert.Equal(new DesktopTarget(where, number), intent.Target);
    }

    [Theory]
    [InlineData("left")]
    [InlineData("right")]
    [InlineData("go to desktop 0")]
    [InlineData("open desktop")]
    [InlineData("make space")]
    [InlineData("go on desktop")]
    public void NotDesktopCommands(string said) => Assert.IsNotType<DesktopIntent>(IntentParser.Parse(said));
}

/// <summary>Spoken forms found in real recordings: WhatsApp messages with "tell him", misheard verbs, and chatter that must not run.</summary>
public class RecordedPhraseTests
{
    [Theory]
    [InlineData("Message Julian Class. Tell him that you are late", "Julian Class", "you are late")]
    [InlineData("Message Julian class. Tell him to bring the car", "Julian class", "bring the car")]
    [InlineData("Message brain class that he is late", "brain class", "he is late")]
    [InlineData("Tell Brian Class that he is late", "Brian Class", "he is late")]
    [InlineData("Send a message to Print Class. Hi from MoonLeap", "Print Class", "Hi from MoonLeap")]
    public void WhatsAppMessagesWithTheWordsAfterAPause(string said, string contact, string body)
    {
        var m = Assert.IsType<WhatsAppMessageIntent>(IntentParser.Parse(said));
        Assert.Equal(contact, m.Contact);
        Assert.Equal(body, m.Text, ignoreCase: true);
    }

    [Theory]
    [InlineData("Messier Julian Class.")]
    [InlineData("massage Mom")]
    public void MessageHeardAsAnotherWord(string said) => Assert.IsType<WhatsAppLooseIntent>(IntentParser.Parse(said));

    [Fact]
    public void WhatsAppCalledIsACall() => Assert.IsType<WhatsAppCallIntent>(IntentParser.Parse("WhatsApp called Julian Plus."));

    [Theory]
    [InlineData("Send a message to Julian Class.")]
    [InlineData("Send a message to Mom. Tell her I am late")]   // ComposeMessage reads the tell
    public void ComposeStillWorks(string said) => Assert.IsAssignableFrom<Intent>(IntentParser.Parse(said));

    [Theory]
    [InlineData("tell me that again")]
    [InlineData("tell him that to fuck himself")]
    [InlineData("Search for Danus tidy window What the fuck, bro? What do you mean by danas?")]
    [InlineData("search for the thing I was looking at yesterday when we were talking about the other thing at the office")]
    [InlineData("the desktop is messy")]
    [InlineData("messy desktop")]
    [InlineData("massive")]
    public void ChatterRunsNothing(string said)
    {
        var intent = IntentParser.Parse(said);
        Assert.False(intent is WhatsAppMessageIntent or WebSearchIntent or WhatsAppLooseIntent or DesktopIntent);
    }

    [Theory]
    [InlineData("D1.", 1)]
    [InlineData("d 2", 2)]
    public void DesktopHeardAsALetterAndDigit(string said, int number) =>
        Assert.Equal(new DesktopTarget(DesktopWhere.Number, number), Assert.IsType<DesktopIntent>(IntentParser.Parse(said)).Target);

    [Theory]
    [InlineData("Fluid screen WhatsApp", CommandVerb.FullScreen, "whatsapp")]
    [InlineData("Chrome fluid screen", CommandVerb.FullScreen, "chrome")]
    public void FullHeardAsFluid(string said, CommandVerb verb, string target)
    {
        var cmd = Assert.IsType<AppIntent>(IntentParser.Parse(said)).Command;
        Assert.Equal(verb, cmd.Verb);
        Assert.Equal(target, cmd.Target);
    }
}

/// <summary>After a wrong "Use contact X?", saying the name again must correct it instead of being ignored.</summary>
public class ContactReplyTests
{
    private static readonly AppEntry[] Contacts = [new("Raghul Class", "1"), new("Ani Varshan", "2"), new("Julian Class", "3"), new("Priyan Class", "4")];

    [Theory]
    [InlineData("Ragul Class", "Ragul Class")]
    [InlineData("Ragul Class.", "Ragul Class")]
    [InlineData("Send a message to Ragul Class.", "Ragul Class")]
    [InlineData("Call Julian Class", "Julian Class")]
    [InlineData("Message Julian Class hi", "Julian Class")]
    public void ANameInTheReplyIsACorrection(string reply, string name) => Assert.Equal(name, ContactResolver.NameFromReply(reply, Contacts));

    [Theory]
    [InlineData("What time is it?")]
    [InlineData("close chrome")]
    [InlineData("open the door")]
    [InlineData("the weather is nice today")]
    [InlineData("")]
    public void OtherSpeechIsNotACorrection(string reply) => Assert.Null(ContactResolver.NameFromReply(reply, Contacts));

    [Fact]
    public void TheCorrectionFindsTheRightContact() =>
        Assert.Equal("Raghul Class", ContactResolver.Resolve(ContactResolver.NameFromReply("Send a message to Ragul Class.", Contacts)!, Contacts).Contact!.DisplayName);
}

public class ContactSplitTests
{
    private static readonly AppEntry[] Contacts = [new("Raghul Class", "1"), new("Rahul_chem Class", "2"), new("Julian Class", "3"), new("Hari Class", "4")];

    [Fact]
    public void ANameWordIsNotLeftBehindAsTheMessage()
    {
        var split = ContactResolver.SplitLeading("Rahul Class", Contacts);
        Assert.Equal("Rahul Class", split!.Value.Name);
        Assert.Null(split.Value.Body);
    }

    [Fact]
    public void TheMessageAfterTheNameIsKept()
    {
        var split = ContactResolver.SplitLeading("Julian Class hi from MoonLeap", Contacts);
        Assert.Equal("Julian Class", split!.Value.Name);
        Assert.Equal("hi from MoonLeap", split.Value.Body);
    }

    [Fact]
    public void ADeclinedGuessLeavesTheNextClosestToAsk()
    {
        var r = ContactResolver.Resolve("Rahul Class", Contacts);
        Assert.Equal(ContactResolution.Ambiguous, r.Kind);
        Assert.Contains(r.Candidates, c => c.DisplayName == "Raghul Class");
        Assert.Contains(r.Candidates, c => c.DisplayName == "Rahul_chem Class");
    }
}

public class ChatDictationTests
{
    private static Interpretation R(InterpretationKind k) => new(k, CommandVerb.Open, [], "");

    [Theory]
    [InlineData("send")]
    [InlineData("Send it.")]
    [InlineData("send message")]
    [InlineData("send the message")]
    public void SendCommands(string said) => Assert.True(ChatDictation.IsSendCommand(said));

    [Theory]
    [InlineData("send a message to Mom")]
    [InlineData("I will send it tomorrow")]
    public void NotSendCommands(string said) => Assert.False(ChatDictation.IsSendCommand(said));

    [Theory]
    [InlineData("I'll be there in five minutes")]
    public void NoCommandShapeIsSpeech(string said) => Assert.True(ChatDictation.IsPlainSpeech(said, null));

    [Fact]
    public void ANotUnderstoodGuessIsSpeech() => Assert.True(ChatDictation.IsPlainSpeech("the desktop is messy", R(InterpretationKind.NotUnderstood)));

    [Fact]
    public void ALongSentenceThatFindsNoAppIsSpeech() =>
        Assert.True(ChatDictation.IsPlainSpeech("open the door when you come", R(InterpretationKind.NotFound)));

    [Fact]
    public void AShortFailedCommandIsNotSpeech() => Assert.False(ChatDictation.IsPlainSpeech("open chrmoe", R(InterpretationKind.NotFound)));

    [Theory]
    [InlineData(InterpretationKind.Execute)]
    [InlineData(InterpretationKind.Confirm)]
    public void RealCommandsAreNeverTyped(InterpretationKind kind) => Assert.False(ChatDictation.IsPlainSpeech("open chrome", R(kind)));

    [Fact]
    public void SilenceAndSendAreNeverTyped()
    {
        Assert.False(ChatDictation.IsPlainSpeech("", null));
        Assert.False(ChatDictation.IsPlainSpeech("send it", null));
    }
}

