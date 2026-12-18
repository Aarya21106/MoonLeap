using MoonLeap.Core.Agent;

namespace MoonLeap.Core.Tests;

public class CommandGrammarTests
{
    public static TheoryData<string, AgentCommand> Lines => new()
    {
        { "click #12", new ClickCommand(12) },
        { "Click #12.", new ClickCommand(12) },
        { "  click   12 ", new ClickCommand(12) },
        { "double click #3", new ClickCommand(3, Double: true) },
        { "double-click #3", new ClickCommand(3, Double: true) },
        { "doubleclick #3", new ClickCommand(3, Double: true) },
        { "right click #3", new ClickCommand(3, Right: true) },
        { "RIGHT CLICK #3", new ClickCommand(3, Right: true) },
        { "type #4 \"hello\"", new TypeCommand(4, "hello") },
        { "type \"hello world\"", new TypeCommand(null, "hello world") },
        { "type “curly quotes”", new TypeCommand(null, "curly quotes") },
        { "type hello there", new TypeCommand(null, "hello there") },
        { "type \"say \\\"hi\\\"\"", new TypeCommand(null, "say \"hi\"") },
        { "type #4 \"a. b.\"", new TypeCommand(4, "a. b.") },
        { "press ctrl+s", new PressCommand("ctrl+s") },
        { "press Ctrl + Shift + T", new PressCommand("ctrl+shift+t") },
        { "press control shift t", new PressCommand("ctrl+shift+t") },
        { "press shift+ctrl+tab", new PressCommand("ctrl+shift+tab") },
        { "press enter", new PressCommand("enter") },
        { "press Escape", new PressCommand("esc") },
        { "press page down", new PressCommand("pagedown") },
        { "press \"ctrl+l\"", new PressCommand("ctrl+l") },
        { "press alt+left", new PressCommand("alt+left") },
        { "press ctrl+plus", new PressCommand("ctrl+plus") },
        { "press f5", new PressCommand("f5") },
        { "press win+d", new PressCommand("win+d") },
        { "scroll down 3", new ScrollCommand("down", 3) },
        { "scroll down", new ScrollCommand("down", 3) },
        { "scroll up #5", new ScrollCommand("up", 3, 5) },
        { "scroll up 4 #5", new ScrollCommand("up", 4, 5) },
        { "scroll left #5 2", new ScrollCommand("left", 2, 5) },
        { "wait 500", new WaitCommand(500) },
        { "wait 500ms", new WaitCommand(500) },
        { "open notepad", new OpenCommand("notepad") },
        { "open \"Google Chrome\"", new OpenCommand("Google Chrome") },
        { "open https://example.com", new OpenCommand("https://example.com") },
        { "point #7 \"Wi-Fi\"", new PointCommand(7, "Wi-Fi") },
        { "point #7", new PointCommand(7, "") },
        { "say \"All set\"", new SayCommand("All set") },
        { "done \"Saved the file\"", new DoneCommand("Saved the file") },
        { "done", new DoneCommand("") },
        { "fail \"No save button\"", new FailCommand("No save button") },
        { "- click #2", new ClickCommand(2) },
        { "1. click #2", new ClickCommand(2) },
    };

    [Theory]
    [MemberData(nameof(Lines))]
    public void ParsesLines(string line, AgentCommand expected) => Assert.Equal(expected, CommandGrammar.Parse(line));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("click")]
    [InlineData("click #0")]
    [InlineData("click #abc")]
    [InlineData("click #12345")]
    [InlineData("tap #3")]
    [InlineData("press")]
    [InlineData("press ctrl+banana")]
    [InlineData("press a+b")]
    [InlineData("press ctrl+shift+alt+win+t")]
    [InlineData("press rm -rf")]
    [InlineData("type \"unclosed")]
    [InlineData("type \"two\" \"strings\"")]
    [InlineData("type")]
    [InlineData("scroll sideways 3")]
    [InlineData("scroll down 0")]
    [InlineData("scroll down 999")]
    [InlineData("scroll down #2 3 #4")]
    [InlineData("wait 20000")]
    [InlineData("wait soon")]
    [InlineData("say")]
    [InlineData("click #3\nclick #4")]
    [InlineData("please click the button")]
    [InlineData("rm -rf /")]
    public void RejectsEverythingElse(string line) => Assert.Null(CommandGrammar.Parse(line));

    [Theory]
    [InlineData("type #10")]
    [InlineData("type {Enter}")]
    [InlineData("type #4 {ctrl+a}")]
    [InlineData("type <enter>")]
    public void UnquotedTargetsOrKeysAreNotTyped(string line) => Assert.Null(CommandGrammar.Parse(line));

    [Fact]
    public void QuotedBracesAreTypedAsWritten() => Assert.Equal(new TypeCommand(null, "{Enter}"), CommandGrammar.Parse("type \"{Enter}\""));

    [Fact]
    public void RejectsTooLong()
    {
        Assert.Null(CommandGrammar.Parse("type \"" + new string('a', CommandGrammar.MaxTextLength + 1) + "\""));
        Assert.Null(CommandGrammar.Parse("open " + new string('a', CommandGrammar.MaxOpenLength + 1)));
        Assert.Null(CommandGrammar.Parse("point #3 \"" + new string('a', CommandGrammar.MaxLabelLength + 1) + "\""));
        Assert.NotNull(CommandGrammar.Parse("type \"" + new string('a', CommandGrammar.MaxTextLength) + "\""));
    }

    [Theory]
    [MemberData(nameof(Lines))]
    public void FormatReadsBack(string line, AgentCommand command)
    {
        _ = line;
        Assert.Equal(command, CommandGrammar.Parse(CommandGrammar.Format(command)));
    }

    [Theory]
    [InlineData("Control+S", "ctrl+s")]
    [InlineData("ctrl and t", "ctrl+t")]
    [InlineData("escape", "esc")]
    [InlineData("return", "enter")]
    [InlineData("windows d", "win+d")]
    [InlineData("alt + f4", "alt+f4")]
    [InlineData("shift", "shift")]
    [InlineData("the enter key", "enter")]
    [InlineData("up arrow", "up")]
    public void NormalizesKeys(string keys, string expected) => Assert.Equal(expected, CommandGrammar.NormalizeKeys(keys));

    [Fact]
    public void FormatsCanonically()
    {
        Assert.Equal("type #4 \"say \\\"hi\\\"\"", CommandGrammar.Format(new TypeCommand(4, "say \"hi\"")));
        Assert.Equal("scroll down 3 #2", CommandGrammar.Format(new ScrollCommand("down", 3, 2)));
        Assert.Equal("double click #1", CommandGrammar.Format(new ClickCommand(1, Double: true)));
    }
}
