using Web.Api.Common;

namespace Web.Api.UnitTests.Common;

/// <summary>Length caps on stored text never split a surrogate pair (no malformed UTF-16 in Postgres / JSON).</summary>
public sealed class StringExtensionsTests
{
    private const string Emoji = "\U0001F600";   // one code point, two UTF-16 units (high + low surrogate)

    [Fact]
    public void Truncate_Should_ReturnTheSameString_When_WithinTheLimit()
    {
        string text = new('s', 5);

        text.Truncate(5).ShouldBeSameAs(text);
    }

    [Fact]
    public void Truncate_Should_CutAtTheLimit_When_NoSurrogateIsSplit()
    {
        "abcdef".Truncate(4).ShouldBe("abcd");
    }

    [Fact]
    public void Truncate_Should_DropTheWholePair_When_TheCutWouldSplitIt()
    {
        string text = "abc" + Emoji + "def";   // the pair sits at indexes 3 and 4

        string cut = text.Truncate(4);

        cut.ShouldBe("abc");
        char.IsSurrogate(cut[^1]).ShouldBeFalse();
    }

    [Fact]
    public void Truncate_Should_KeepThePair_When_TheCutFallsAfterIt()
    {
        string text = "abc" + Emoji + "def";

        text.Truncate(5).ShouldBe("abc" + Emoji);
    }

    [Fact]
    public void Truncate_Should_ReturnEmpty_When_LimitIsZero()
    {
        "abc".Truncate(0).ShouldBeEmpty();
    }
}
