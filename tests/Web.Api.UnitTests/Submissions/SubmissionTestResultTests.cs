using Web.Api.Features.Submissions;

namespace Web.Api.UnitTests.Submissions;

/// <summary>2.1.2: one row per test; measures non-negative, long messages cut, blank optional values stored as null.</summary>
public sealed class SubmissionTestResultTests
{
    private static readonly Guid SubmissionId = Guid.NewGuid();

    [Fact]
    public void Create_Should_CopyTheOutcome_When_Valid()
    {
        var result = SubmissionTestResult.Create(SubmissionId, new SubmissionTestResultContent
        {
            TestName = "200k elements",
            IsHidden = true,
            Passed = true,
            ElapsedMicros = 412,
            AllocatedBytes = 0,
            Message = "",
            DetailsJson = " "
        });

        result.SubmissionId.ShouldBe(SubmissionId);
        result.TestName.ShouldBe("200k elements");
        result.IsHidden.ShouldBeTrue();
        result.Passed.ShouldBeTrue();
        result.ElapsedMicros.ShouldBe(412);
        result.Message.ShouldBeNull();
        result.DetailsJson.ShouldBeNull();
    }

    [Fact]
    public void Create_Should_TruncateMessage_When_TooLong()
    {
        var result = SubmissionTestResult.Create(SubmissionId, new SubmissionTestResultContent
        {
            TestName = "Example",
            Message = new string('m', SubmissionTestResult.MaxMessageLength + 10)
        });

        result.Message!.Length.ShouldBe(SubmissionTestResult.MaxMessageLength);
    }

    [Fact]
    public void Create_Should_Throw_When_TestNameIsBlank()
    {
        Should.Throw<ArgumentException>(() => SubmissionTestResult.Create(SubmissionId, new SubmissionTestResultContent { TestName = " " }));
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(0, -1)]
    public void Create_Should_Throw_When_AMeasureIsNegative(long elapsedMicros, long allocatedBytes)
    {
        Should.Throw<ArgumentOutOfRangeException>(() => SubmissionTestResult.Create(SubmissionId, new SubmissionTestResultContent
        {
            TestName = "Example",
            ElapsedMicros = elapsedMicros,
            AllocatedBytes = allocatedBytes
        }));
    }

    [Fact]
    public void Create_Should_NotSplitASurrogatePair_When_TruncatingTheMessage()
    {
        // The emoji's high surrogate would be the last kept code unit (index MaxMessageLength - 1).
        string message = new string('m', SubmissionTestResult.MaxMessageLength - 1) + "\U0001F600tail";

        var result = SubmissionTestResult.Create(SubmissionId, new SubmissionTestResultContent { TestName = "Example", Message = message });

        result.Message!.Length.ShouldBe(SubmissionTestResult.MaxMessageLength - 1);
        char.IsSurrogate(result.Message[^1]).ShouldBeFalse();
    }
}
