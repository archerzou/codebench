namespace CodeBench.Sandbox.Runner.TestCases;

/// <summary>
/// SplitMix64: a tiny, well-known PRNG with a fixed algorithm, so a generator with a given seed produces the same data
/// on every machine and every .NET version (<see cref="Random"/> makes no such promise). Not for cryptography.
/// </summary>
internal sealed class DeterministicRandom(long seed)
{
    private ulong _state = unchecked((ulong)seed);

    public ulong NextUInt64()
    {
        unchecked
        {
            ulong z = _state += 0x9E3779B97F4A7C15UL;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }
    }

    /// <summary>Uniform in <c>[min, max]</c>, both inclusive.</summary>
    public int NextInt(int min, int max)
    {
        if (max < min)
        {
            throw new ArgumentOutOfRangeException(nameof(max), $"max ({max}) < min ({min})");
        }

        ulong range = (ulong)((long)max - min) + 1;
        return (int)(min + (long)(NextUInt64() % range));
    }
}
