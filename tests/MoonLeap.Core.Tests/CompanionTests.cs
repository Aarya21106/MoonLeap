using MoonLeap.Core.Ui;

namespace MoonLeap.Core.Tests;

public class CompanionTests
{
    private static readonly Vec2 A = new(100, 300);
    private static readonly Vec2 B = new(700, 340);

    [Fact]
    public void FlightHitsExactEndpoints()
    {
        var f = CompanionFlight.Start(A, B, 10, motion: true);
        Assert.Equal(A, f.PositionAt(10));
        Assert.Equal(A, f.PositionAt(9)); // before start
        Assert.Equal(B, f.PositionAt(10 + f.Duration));
        Assert.Equal(B, f.PositionAt(10 + f.Duration + 5));
        Assert.True(f.IsDoneAt(10 + f.Duration));
        Assert.False(f.IsDoneAt(10 + f.Duration / 2));
    }

    [Theory]
    [InlineData(100, 0.6)]
    [InlineData(800, 1.0)]
    [InlineData(1000, 1.25)]
    [InlineData(5000, 1.4)]
    public void DurationIsClamped(double distance, double expected)
    {
        Assert.Equal(expected, CompanionMotion.Duration(distance), 9);
        var f = CompanionFlight.Start(new Vec2(0, 0), new Vec2(distance, 0), 0, true);
        Assert.Equal(expected, f.Duration, 9);
    }

    [Theory]
    [InlineData(0, 0, 600, 40)]
    [InlineData(0, 0, 150, 10)]
    [InlineData(500, 500, 0, 0)]
    [InlineData(0, 0, 0, 900)]
    [InlineData(900, 100, 20, 700)]
    public void PathStaysWithinArcHeight(double x0, double y0, double x1, double y1)
    {
        var from = new Vec2(x0, y0);
        var to = new Vec2(x1, y1);
        var f = CompanionFlight.Start(from, to, 0, true);
        var d = to - from;
        var len = d.Length;
        var limit = Math.Min(len * 0.2, 80);
        Assert.True(CompanionMotion.ArcHeight(len) <= limit + 1e-9);
        for (var i = 0; i <= 200; i++)
        {
            var p = f.PositionAt(f.Duration * i / 200.0);
            var r = p - from;
            var perp = Math.Abs(r.X * d.Y - r.Y * d.X) / len;
            Assert.True(perp <= CompanionMotion.ArcHeight(len) + 0.5, $"deviation {perp} at sample {i}");
        }
    }

    [Fact]
    public void MostlyHorizontalPathBowsUpward()
    {
        var f = CompanionFlight.Start(A, B, 0, true);
        var mid = f.PositionAt(f.Duration / 2);
        var straightY = (A.Y + B.Y) / 2;
        Assert.True(mid.Y < straightY);
        var back = CompanionFlight.Start(B, A, 0, true);
        Assert.True(back.PositionAt(back.Duration / 2).Y < straightY);
    }

    [Fact]
    public void ZeroDistanceLandsImmediately()
    {
        var f = CompanionFlight.Start(A, A, 3, true);
        Assert.Equal(0, f.Duration);
        Assert.Equal(A, f.PositionAt(3));
        Assert.True(f.IsDoneAt(3));
        Assert.Equal(1, f.ProgressAt(3));
        Assert.False(double.IsNaN(f.AngleAt(3)));
        Assert.Equal(1, f.ScaleAt(3));
    }

    [Fact]
    public void MotionOffIsInstant()
    {
        var f = CompanionFlight.Start(A, B, 2, motion: false);
        Assert.Equal(0, f.Duration);
        Assert.Equal(B, f.PositionAt(2));
        Assert.True(f.IsDoneAt(2));
        Assert.Equal(1, f.ScaleAt(2));
        Assert.Equal(1, f.ScaleAt(2.5));
    }

    [Fact]
    public void ProgressNeverDecreases()
    {
        var f = CompanionFlight.Start(A, B, 1, true);
        var last = -1.0;
        for (var i = 0; i < 200; i++)
        {
            var now = 0.5 + i * (f.Duration + 1) / 199.0;
            var p = f.ProgressAt(now);
            Assert.InRange(p, 0, 1);
            Assert.True(p >= last);
            Assert.False(double.IsNaN(f.AngleAt(now)));
            last = p;
        }
        Assert.Equal(1, last);
    }

    [Fact]
    public void ScalePulsesMidFlight()
    {
        var f = CompanionFlight.Start(A, B, 0, true);
        Assert.Equal(1, f.ScaleAt(0), 9);
        Assert.Equal(1.12, f.ScaleAt(f.Duration / 2), 9);
        Assert.Equal(1, f.ScaleAt(f.Duration), 9);
    }

    [Fact]
    public void AngleFollowsDirectionOfTravel()
    {
        var f = CompanionFlight.Start(new Vec2(0, 0), new Vec2(1000, 0), 0, true);
        Assert.Equal(0, f.AngleAt(f.Duration / 2), 6);
        Assert.True(f.AngleAt(0) < 0); // heading up-right at the start of the upward arc
    }

    [Fact]
    public void SmoothstepEndpoints()
    {
        Assert.Equal(0, CompanionMotion.Smoothstep(0));
        Assert.Equal(1, CompanionMotion.Smoothstep(1));
        Assert.Equal(0.5, CompanionMotion.Smoothstep(0.5));
        Assert.Equal(0, CompanionMotion.Smoothstep(-1));
        Assert.Equal(1, CompanionMotion.Smoothstep(2));
    }

    [Fact]
    public void ShakeEndsAndRespectsMotion()
    {
        Assert.NotEqual(0, CompanionMotion.ShakeOffset(0.05, true));
        Assert.Equal(0, CompanionMotion.ShakeOffset(0.45, true));
        Assert.Equal(0, CompanionMotion.ShakeOffset(2, true));
        Assert.Equal(0, CompanionMotion.ShakeOffset(0.05, false));
        for (var s = 0.0; s < 0.45; s += 0.01) Assert.InRange(CompanionMotion.ShakeOffset(s, true), -8, 8);
    }

    [Fact]
    public void BreathIsGentleAndOnlyForIdle()
    {
        for (var s = 0.0; s < 10; s += 0.1) Assert.InRange(CompanionMotion.BreathScale(s, CompanionState.Idle, true), 0.97 - 1e-9, 1 + 1e-9);
        Assert.Equal(1, CompanionMotion.BreathScale(1.3, CompanionState.Idle, false));
        Assert.Equal(1, CompanionMotion.BreathScale(1.3, CompanionState.Paused, true));
    }

    [Fact]
    public void NeedsFramesOnlyWhenSomethingMoves()
    {
        Assert.False(CompanionMotion.NeedsFrames(CompanionState.Idle, false, true, 5));
        Assert.False(CompanionMotion.NeedsFrames(CompanionState.Paused, false, true, 0));
        Assert.True(CompanionMotion.NeedsFrames(CompanionState.Idle, true, true, 5));
        Assert.True(CompanionMotion.NeedsFrames(CompanionState.Idle, true, false, 5));
        Assert.True(CompanionMotion.NeedsFrames(CompanionState.Listening, false, true, 9));
        Assert.True(CompanionMotion.NeedsFrames(CompanionState.Thinking, false, true, 9));
        Assert.True(CompanionMotion.NeedsFrames(CompanionState.Working, false, true, 9));
        Assert.False(CompanionMotion.NeedsFrames(CompanionState.Working, false, false, 0));
        Assert.True(CompanionMotion.NeedsFrames(CompanionState.Error, false, true, 0.2));
        Assert.False(CompanionMotion.NeedsFrames(CompanionState.Error, false, true, 0.5));
        Assert.True(CompanionMotion.NeedsFrames(CompanionState.Done, false, true, 0.3));
        Assert.False(CompanionMotion.NeedsFrames(CompanionState.Done, false, true, 0.7));
    }

    [Fact]
    public void FollowTargetUsesScaledOffset()
    {
        Assert.Equal(new Vec2(118, 222), CompanionMotion.FollowTarget(new Vec2(100, 200), 1));
        Assert.Equal(new Vec2(127, 233), CompanionMotion.FollowTarget(new Vec2(100, 200), 1.5));
    }

    [Theory]
    [InlineData(0, 0, 1920, 1040, 48)]
    [InlineData(-1920, 0, 0, 1080, 64)]
    [InlineData(0, 0, 40, 40, 48)]
    public void CornerTargetIsInsideWorkArea(double l, double t, double r, double b, double size)
    {
        var p = CompanionMotion.CornerTarget(l, t, r, b, size);
        Assert.InRange(p.X, l, r);
        Assert.InRange(p.Y, t, b);
        if (r - l >= size + 48)
        {
            Assert.Equal(r - 24 - size, p.X);
            Assert.Equal(b - 24 - size, p.Y);
        }
    }

    [Theory]
    [InlineData(NotchKind.Idle, CompanionState.Idle)]
    [InlineData(NotchKind.Listening, CompanionState.Listening)]
    [InlineData(NotchKind.Thinking, CompanionState.Thinking)]
    [InlineData(NotchKind.Working, CompanionState.Working)]
    [InlineData(NotchKind.Success, CompanionState.Done)]
    [InlineData(NotchKind.Warning, CompanionState.Error)]
    [InlineData(NotchKind.Error, CompanionState.Error)]
    [InlineData(NotchKind.Question, CompanionState.Paused)]
    public void DirectorMapsEveryNotchKind(NotchKind kind, CompanionState expected)
    {
        Assert.Equal(expected, CompanionDirector.FromNotch(kind, paused: false));
        Assert.Equal(CompanionState.Paused, CompanionDirector.FromNotch(kind, paused: true));
    }

    [Fact]
    public void DirectorCoversAllKinds()
    {
        foreach (var kind in Enum.GetValues<NotchKind>())
            Assert.True(Enum.IsDefined(CompanionDirector.FromNotch(kind, false)));
    }

    [Fact]
    public void DirectorTracksChangesAndEntryTime()
    {
        var d = new CompanionDirector();
        Assert.Equal(CompanionState.Idle, d.State);
        Assert.False(d.Update(NotchKind.Idle, false, 1));
        Assert.True(d.Update(NotchKind.Working, false, 2, "Opening"));
        Assert.Equal(CompanionState.Working, d.State);
        Assert.Equal(2, d.EnteredAt);
        Assert.Equal("Opening", d.Label);
        Assert.False(d.Update(NotchKind.Working, false, 3, "Opening"));
        Assert.True(d.Update(NotchKind.Working, false, 4, "Closing"));
        Assert.Equal(2, d.EnteredAt); // same state, label only
        Assert.True(d.Update(NotchKind.Idle, false, 5, "ignored"));
        Assert.Equal("", d.Label);
        Assert.Equal(5, d.EnteredAt);
    }

    [Fact]
    public void LabelIsTruncatedWithEllipsis()
    {
        var d = new CompanionDirector();
        d.Update(NotchKind.Working, false, 0, "Opening a very long application name indeed");
        Assert.True(d.Label.Length <= 32);
        Assert.EndsWith("…", d.Label);
        Assert.StartsWith("Opening a very long", d.Label);
        Assert.Equal("Short", CompanionDirector.Shorten("  Short  "));
        Assert.Equal(new string('x', 32), CompanionDirector.Shorten(new string('x', 32)));
        Assert.Equal(new string('x', 31) + "…", CompanionDirector.Shorten(new string('x', 33)));
        Assert.Equal("", CompanionDirector.Shorten(null));
    }
}
