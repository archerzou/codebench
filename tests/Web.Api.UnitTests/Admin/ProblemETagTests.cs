using Web.Api.Features.Admin;

namespace Web.Api.UnitTests.Admin;

/// <summary>The strong ETag over <c>xmin</c> that UpdateProblem requires as If-Match (DM-07).</summary>
public sealed class ProblemETagTests
{
    [Fact]
    public void Format_Should_QuoteTheRowVersion_When_Called()
    {
        ProblemETag.Format(4_000_000_000).ShouldBe("\"4000000000\"");
    }

    [Theory]
    [InlineData("\"123\"", 123u)]
    [InlineData("123", 123u)]
    [InlineData("  \"0\" ", 0u)]
    public void TryParse_Should_ReadTheVersion_When_StrongTag(string ifMatch, uint expected)
    {
        ProblemETag.TryParse(ifMatch, out uint version).ShouldBeTrue();
        version.ShouldBe(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("W/\"123\"")]   // weak tags can't guard a write
    [InlineData("\"abc\"")]
    [InlineData("-1")]
    [InlineData("\"99999999999\"")]
    [InlineData("*")]
    public void TryParse_Should_Fail_When_NotAStrongNumericTag(string? ifMatch)
    {
        ProblemETag.TryParse(ifMatch, out _).ShouldBeFalse();
    }
}
