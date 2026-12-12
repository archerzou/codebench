using CodeBench.Sandbox.Runner.TestCases;

namespace Sandbox.Runner.UnitTests.TestCases;

/// <summary>SplitMix64 matches the published reference output, so seeded data is the same everywhere.</summary>
public sealed class DeterministicRandomTests
{
    [Fact]
    public void NextUInt64_Should_MatchTheSplitMix64ReferenceVector_When_SeedIsZero()
    {
        var random = new DeterministicRandom(0);

        random.NextUInt64().ShouldBe(0xE220A8397B1DCDAFUL);   // first output of SplitMix64(seed 0)
    }

    [Fact]
    public void NextInt_Should_CoverTheFullIntRange_When_BoundsAreExtreme()
    {
        var random = new DeterministicRandom(1);

        Should.NotThrow(() => random.NextInt(int.MinValue, int.MaxValue));
        random.NextInt(7, 7).ShouldBe(7);
    }
}
