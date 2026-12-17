using MoonLeap.Core.Brain;

namespace MoonLeap.Core.Tests;

public class TokenLedgerTests
{
    private static readonly DateOnly Today = new(2026, 12, 17);

    [Fact]
    public void EmptyLedgerIsZero() => Assert.Equal(0, new TokenLedger().UsedOn(Today));

    [Fact]
    public void AddsUpPerDay()
    {
        var l = new TokenLedger();
        l.Add(Today, 100);
        l.Add(Today, 250);
        l.Add(Today.AddDays(-1), 7);
        Assert.Equal(350, l.UsedOn(Today));
        Assert.Equal(7, l.UsedOn(Today.AddDays(-1)));
        Assert.Equal(0, l.UsedOn(Today.AddDays(-2)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(int.MinValue)]
    public void ZeroOrNegativeIsIgnored(int tokens)
    {
        var l = new TokenLedger();
        l.Add(Today, 10);
        l.Add(Today, tokens);
        Assert.Equal(10, l.UsedOn(Today));
    }

    [Fact]
    public void CountStopsAtIntMax()
    {
        var l = new TokenLedger();
        l.Add(Today, int.MaxValue - 1);
        l.Add(Today, 50);
        Assert.Equal(int.MaxValue, l.UsedOn(Today));
    }

    [Fact]
    public void KeepsOnlyTheLastSevenDays()
    {
        var l = new TokenLedger();
        for (int i = 10; i >= 0; i--) l.Add(Today.AddDays(-i), 1);
        for (int i = 0; i < 7; i++) Assert.Equal(1, l.UsedOn(Today.AddDays(-i)));
        Assert.Equal(0, l.UsedOn(Today.AddDays(-7)));
        Assert.Equal(0, l.UsedOn(Today.AddDays(-10)));
    }

    [Fact]
    public void LateAddsWithinTheWindowKeepNewerDays()
    {
        var l = new TokenLedger();
        l.Add(Today, 5);
        l.Add(Today.AddDays(-1), 2);
        l.Add(Today.AddDays(-6), 3);
        Assert.Equal(5, l.UsedOn(Today));
        Assert.Equal(2, l.UsedOn(Today.AddDays(-1)));
        Assert.Equal(3, l.UsedOn(Today.AddDays(-6)));
    }

    [Fact]
    public void AddsOlderThanTheWindowAreIgnored()
    {
        var l = new TokenLedger();
        l.Add(Today, 5);
        l.Add(Today.AddDays(-7), 99);
        Assert.Equal(0, l.UsedOn(Today.AddDays(-7)));
        Assert.Equal(5, l.UsedOn(Today));
    }

    [Fact]
    public void ClockGoingBackMoreThanAWeekStartsOver()
    {
        var l = new TokenLedger();
        l.Add(Today, 5);
        l.Add(Today.AddDays(-30), 99);
        Assert.Equal(99, l.UsedOn(Today.AddDays(-30)));
        Assert.Equal(0, l.UsedOn(Today));
        l.Add(Today, 1);
        Assert.Equal(0, l.UsedOn(Today.AddDays(-30)));
        Assert.Equal(1, l.UsedOn(Today));
    }

    [Fact]
    public void AFutureDateCannotFreezeToday()
    {
        // A damaged file (or a clock set ahead once) left a date far in the future.
        var l = TokenLedger.FromJson("""[{"Day":"2099-01-01","Tokens":5},{"Day":"2026-12-17","Tokens":40}]""");
        l.Add(Today, 10);
        Assert.Equal(10, l.UsedOn(Today)); // counted, and the bogus future date is gone
        Assert.Equal(0, l.UsedOn(new DateOnly(2099, 1, 1)));
    }

    [Fact]
    public void RoundTrips()
    {
        var l = new TokenLedger();
        l.Add(Today.AddDays(-2), 1234);
        l.Add(Today, 42);
        var back = TokenLedger.FromJson(l.ToJson());
        Assert.Equal(1234, back.UsedOn(Today.AddDays(-2)));
        Assert.Equal(42, back.UsedOn(Today));
        Assert.Equal(l.ToJson(), back.ToJson());
    }

    [Fact]
    public void JsonUsesIsoDates()
    {
        var l = new TokenLedger();
        l.Add(Today, 3);
        Assert.Contains("\"2026-12-17\"", l.ToJson());
    }

    [Fact]
    public void EmptyLedgerJsonRoundTrips() => Assert.Equal(0, TokenLedger.FromJson(new TokenLedger().ToJson()).UsedOn(Today));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("null")]
    [InlineData("{")]
    [InlineData("not json at all")]
    [InlineData("{}")]
    [InlineData("42")]
    [InlineData("\"2026-12-17\"")]
    [InlineData("""[{"Day":"2026-12-17","Tokens":"lots"}]""")]
    [InlineData("""[{"Day":"2026-12-17","Tokens":1e30}]""")]
    [InlineData("""[{"Day":"2026-12-17","Tokens":1.5}]""")]
    [InlineData("""{"2026-12-17":5}""")]
    public void BadJsonIsAnEmptyLedger(string json)
    {
        var l = TokenLedger.FromJson(json);
        Assert.Equal(0, l.UsedOn(Today));
        l.Add(Today, 1); // and it still works
        Assert.Equal(1, l.UsedOn(Today));
    }

    [Fact]
    public void NullJsonIsAnEmptyLedger() => Assert.Equal(0, TokenLedger.FromJson(null).UsedOn(Today));

    [Fact]
    public void BadRowsAreSkippedOneByOne()
    {
        var l = TokenLedger.FromJson("""
            [
              {"Day":"2026-12-17","Tokens":10},
              {"Day":"17/12/2026","Tokens":99},
              {"Day":"2026-13-01","Tokens":99},
              {"Day":null,"Tokens":99},
              {"Tokens":99},
              null,
              {"Day":"2026-12-16","Tokens":-4},
              {"Day":"2026-12-15","Tokens":6},
            ]
            """);
        Assert.Equal(10, l.UsedOn(Today));
        Assert.Equal(0, l.UsedOn(Today.AddDays(-1)));
        Assert.Equal(6, l.UsedOn(Today.AddDays(-2)));
    }

    [Fact]
    public void DuplicateDaysAreSummed()
    {
        var l = TokenLedger.FromJson("""[{"Day":"2026-12-17","Tokens":10},{"Day":"2026-12-17","Tokens":5}]""");
        Assert.Equal(15, l.UsedOn(Today));
    }

    [Fact]
    public void LoadingKeepsOnlyTheMostRecentSevenDays()
    {
        var rows = Enumerable.Range(0, 12).Select(i => $$"""{"Day":"{{Today.AddDays(-i):yyyy-MM-dd}}","Tokens":{{i + 1}}}""");
        var l = TokenLedger.FromJson("[" + string.Join(",", rows) + "]");
        Assert.Equal(1, l.UsedOn(Today));
        Assert.Equal(7, l.UsedOn(Today.AddDays(-6)));
        Assert.Equal(0, l.UsedOn(Today.AddDays(-7)));
        Assert.DoesNotContain(Today.AddDays(-7).ToString("yyyy-MM-dd"), l.ToJson());
    }

    [Fact]
    public void ParallelAddsAreAllCounted()
    {
        var l = new TokenLedger();
        Parallel.For(0, 1000, _ => l.Add(Today, 3));
        Assert.Equal(3000, l.UsedOn(Today));
    }
}
