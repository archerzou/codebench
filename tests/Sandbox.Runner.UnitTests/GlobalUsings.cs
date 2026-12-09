global using Shouldly;
global using Xunit;

// Timings and per-thread allocation counts are measured here, and RunnerHost swaps Console: no parallel tests.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
