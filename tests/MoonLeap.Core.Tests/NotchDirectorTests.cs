using MoonLeap.Core.Ui;

namespace MoonLeap.Core.Tests;

public class NotchDirectorTests
{
    private sealed class Recording : INotch
    {
        public readonly List<NotchStatus> Shown = [];
        public NotchStatus Last => Shown[^1];
        public void Show(NotchKind kind, string title = "", string detail = "") => Shown.Add(new(kind, title, detail));
        public void SetLevel(float level) { }
    }

    private static (Recording Screen, NotchDirector Notch) Create()
    {
        var screen = new Recording();
        return (screen, new NotchDirector(screen));
    }

    [Fact]
    public void WhileTheKeysAreHeldNothingReplacesListening()
    {
        var (screen, notch) = Create();
        notch.StartListening();
        notch.Show(NotchKind.Success, "Opened", "Chrome"); // the previous command finishing
        Assert.Equal(NotchKind.Listening, screen.Last.Kind);
        notch.StopListening("Understanding");
        Assert.Equal(NotchKind.Thinking, screen.Last.Kind);
    }

    [Fact]
    public void AnAbandonedPressShowsWhatArrivedMeanwhile()
    {
        var (screen, notch) = Create();
        notch.StartListening();
        notch.Show(NotchKind.Error, "Not found", "Chrmoe");
        notch.CancelListening();
        Assert.Equal(new NotchStatus(NotchKind.Error, "Not found", "Chrmoe"), screen.Last);
    }

    [Fact]
    public void AnOpenQuestionComesBackInsteadOfABlankNotch()
    {
        var (screen, notch) = Create();
        notch.Ask("Send this message to Mom?", "Say yes or no");
        notch.StartListening();
        notch.StopListening("Understanding");
        notch.Show(NotchKind.Idle); // the press was too short
        Assert.Equal(new NotchStatus(NotchKind.Question, "Send this message to Mom?", "Say yes or no"), screen.Last);

        notch.StartListening();
        notch.CancelListening();    // another key was pressed
        Assert.Equal(NotchKind.Question, screen.Last.Kind);
    }

    [Fact]
    public void ARemindKeepsTheQuestionAndChangesTheHint()
    {
        var (screen, notch) = Create();
        Assert.False(notch.Remind("Didn't catch that"));
        notch.Ask("Force close Chrome?", "Say yes or no");
        Assert.True(notch.Remind("Didn't catch that · say yes or no"));
        Assert.Equal(new NotchStatus(NotchKind.Question, "Force close Chrome?", "Didn't catch that · say yes or no"), screen.Last);
    }

    [Fact]
    public void AfterTheQuestionEndsIdleMeansIdle()
    {
        var (screen, notch) = Create();
        notch.Ask("Force close Chrome?", "Say yes or no");
        notch.EndQuestion();
        Assert.False(notch.HasQuestion);
        notch.Show(NotchKind.Idle);
        Assert.Equal(NotchKind.Idle, screen.Last.Kind);
    }

    [Fact]
    public void AQuestionAskedWhileTheKeysAreHeldAppearsIfThePressIsAbandoned()
    {
        var (screen, notch) = Create();
        notch.StartListening();
        notch.Ask("Close Chrome?", "Say yes or no");
        Assert.Equal(NotchKind.Listening, screen.Last.Kind);
        notch.CancelListening();
        Assert.Equal(NotchKind.Question, screen.Last.Kind);
    }

    [Fact]
    public void ASpinnerNobodyReplacedIsClearedOnceEverythingIsDone()
    {
        var (screen, notch) = Create();
        notch.StartListening();
        notch.Settle();
        Assert.Equal(NotchKind.Listening, screen.Last.Kind); // still holding the keys
        notch.StopListening("Understanding");
        notch.Settle();
        Assert.Equal(NotchKind.Idle, screen.Last.Kind);

        notch.Show(NotchKind.Success, "Opened", "Chrome");
        notch.Settle();
        Assert.Equal(NotchKind.Success, screen.Last.Kind);   // a result is left alone

        notch.Ask("Close Chrome?", "Say yes or no");
        notch.Show(NotchKind.Thinking, "Understanding");
        notch.Settle();
        Assert.Equal(NotchKind.Question, screen.Last.Kind);  // the open question, not a blank notch
    }

    [Fact]
    public void ALateLiveTranscriptIsDroppedOnceTheKeysAreUp()
    {
        var (screen, notch) = Create();
        notch.StartListening();
        notch.Show(NotchKind.Listening, "Listening", "open chr");
        notch.StopListening("Understanding");
        notch.Show(NotchKind.Listening, "Listening", "open chrome"); // preview that finished decoding late
        Assert.Equal(NotchKind.Thinking, screen.Last.Kind);
    }
}
