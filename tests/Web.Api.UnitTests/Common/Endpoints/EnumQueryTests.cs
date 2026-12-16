using Web.Api.Common.Endpoints;
using Web.Api.Features.Problems;

namespace Web.Api.UnitTests.Common.Endpoints;

public sealed class EnumQueryTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void TryParse_Should_MeanNoFilter_When_Absent(string? value)
    {
        EnumQuery.TryParse(value, out ProblemStatus? status).ShouldBeTrue();
        status.ShouldBeNull();
    }

    [Theory]
    [InlineData("draft", ProblemStatus.Draft)]
    [InlineData(" Published ", ProblemStatus.Published)]
    [InlineData("ARCHIVED", ProblemStatus.Archived)]
    public void TryParse_Should_MatchAnyCase_When_Named(string value, ProblemStatus expected)
    {
        EnumQuery.TryParse(value, out ProblemStatus? status).ShouldBeTrue();
        status.ShouldBe(expected);
    }

    [Theory]
    [InlineData("deleted")]
    [InlineData("1")]
    [InlineData("draft,published")]
    public void TryParse_Should_Fail_When_NotANamedMember(string value)
    {
        EnumQuery.TryParse(value, out ProblemStatus? _).ShouldBeFalse();
    }
}
