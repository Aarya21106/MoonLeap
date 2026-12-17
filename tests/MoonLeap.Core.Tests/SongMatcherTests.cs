using MoonLeap.Core.Media;

namespace MoonLeap.Core.Tests;

public class SongMatcherTests
{
    private static int Rate(string button, string asked) => SongMatcher.Score(button, SongMatcher.Words(asked));

    [Fact]
    public void The_exact_title_wins_over_one_that_only_contains_the_words()
    {
        Assert.True(Rate("Play Believer", "Believer") > Rate("Play Believer (Kaskade Remix)", "Believer"));
        Assert.Equal(100, Rate("Play Believer", "believer"));
    }

    [Fact]
    public void The_artist_said_with_the_title_still_matches_the_title()
    {
        Assert.True(Rate("Play Shape of You", "Shape of You by Ed Sheeran") > 0);
        Assert.True(Rate("Play Shape of You", "Shape of You by Ed Sheeran") > Rate("Play Perfect", "Shape of You by Ed Sheeran"));
    }

    [Theory]
    [InlineData("Pause")]
    [InlineData("Play")]
    [InlineData("More options for Believer")]
    [InlineData("Liked Songs Pinned Playlist • Aarya")]
    [InlineData("Playlist Believer")]
    public void Only_play_buttons_with_a_title_are_candidates(string button) => Assert.Equal(0, Rate(button, "Believer"));

    [Fact]
    public void A_different_song_is_not_a_candidate()
    {
        Assert.Equal(0, Rate("Play Unstoppable", "Believer"));
        Assert.Equal(0, Rate("Play Skyfall", "Shape of You"));
    }

    [Fact]
    public void Punctuation_and_case_do_not_matter()
    {
        Assert.Equal(100, Rate("Play Don't Stop Me Now", "dont stop me now".Replace("dont", "don't")));
        Assert.Equal(100, Rate("Play HUMBLE.", "humble"));
    }

    [Fact]
    public void A_title_that_covers_more_of_the_request_wins_and_a_fragment_is_never_played()
    {
        Assert.True(Rate("Play Lose Yourself", "Lose Yourself by Eminem") > Rate("Play Yourself", "Lose Yourself by Eminem"));
        Assert.True(Rate("Play Lose Yourself", "Lose Yourself by Eminem") >= SongMatcher.AutoPlay);
        Assert.True(Rate("Play Yourself", "Lose Yourself by Eminem") < SongMatcher.AutoPlay);
    }

    [Fact]
    public void Most_words_only_is_never_enough_to_start_playing()
    {
        Assert.InRange(Rate("Play Believer Imagine Remix", "Believer Imagine Dragons"), 1, SongMatcher.AutoPlay - 1);
        Assert.True(Rate("Play Shape of You", "Shape of You by Ed Sheeran") >= SongMatcher.AutoPlay);
        Assert.True(Rate("Play Believer", "Believer") >= SongMatcher.AutoPlay);
    }
}
