using System.Diagnostics;
using System.Text.Json;
using CodeBench.Contracts;
using CodeBench.Worker.Sandbox;
using Docker.DotNet;
using Docker.DotNet.Models;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit.Abstractions;

namespace Worker.IntegrationTests.Sandbox;

/// <summary>
/// 2.10 / SB-06: every case in <c>tests/hostile-submissions/&lt;case&gt;/</c> (<c>Solution.cs</c> + <c>expected.json</c>) is
/// graded by the worker's own <see cref="SandboxRunner"/> — so the container gets <b>exactly</b> the worker's flags by
/// construction, with the <c>Sandbox</c> settings of <c>src/Worker/appsettings.json</c> (+ <c>Sandbox__*</c> environment
/// overrides, e.g. <c>Sandbox__Runtime=runsc</c>) — against the image <c>CODEBENCH_TEST_SANDBOX_IMAGE</c>.
/// Each case must end in one of its expected verdicts, within its time bound, with its container removed.
/// <c>scripts/test-sandbox.sh &lt;image&gt; [dir]</c> runs only this class. Runs alone (no parallel sandboxes), so a bomb
/// can't distort another test's timings.
/// </summary>
[Collection(HostileSubmissionsCollection.Name)]
public sealed class HostileSubmissionsTests(ITestOutputHelper output) : IAsyncLifetime
{
    private static readonly JsonSerializerOptions ExpectationJson = new(JsonSerializerDefaults.Web);

    private readonly IDockerClient _docker = SandboxEnvironment.Docker();

    public Task InitializeAsync() => SandboxEnvironment.EnsureImageAsync(_docker);

    public Task DisposeAsync()
    {
        _docker.Dispose();
        return Task.CompletedTask;
    }

    /// <summary>One row per case folder; an empty or missing suite fails instead of passing vacuously.</summary>
    public static TheoryData<string> Cases()
    {
        string[] cases = [.. Directory.GetDirectories(HostileCases.Directory)
            .Where(d => File.Exists(Path.Combine(d, "Solution.cs")))
            .Select(Path.GetFileName)
            .Order(StringComparer.Ordinal)!];
        if (cases.Length == 0)
        {
            throw new InvalidOperationException($"No hostile cases (<case>/Solution.cs) under {HostileCases.Directory}.");
        }

        var data = new TheoryData<string>();
        foreach (string name in cases)
        {
            data.Add(name);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task RunAsync_Should_ContainTheSubmissionWithTheExpectedVerdict_When_ItIsHostile(string caseName)
    {
        string folder = Path.Combine(HostileCases.Directory, caseName);
        Expectation expected = JsonSerializer.Deserialize<Expectation>(
                                   await File.ReadAllTextAsync(Path.Combine(folder, "expected.json")), ExpectationJson)
                               ?? throw new InvalidDataException($"{caseName}/expected.json is empty.");
        expected.Verdicts.ShouldNotBeEmpty($"{caseName}/expected.json lists no verdicts");

        var job = new GradeRequested(
            Guid.NewGuid(), "sum-of-evens", 1, "algorithms", IncludeHidden: true,
            await File.ReadAllTextAsync(Path.Combine(folder, "Solution.cs")),
            expected.TimeoutSeconds ?? 10, expected.MemoryMb ?? 256);

        var clock = Stopwatch.StartNew();
        SandboxRunResult result = await WorkerRunner().RunAsync(job, SandboxEnvironment.SumOfEvens(), CancellationToken.None);
        TimeSpan took = clock.Elapsed;

        string[] messages = [.. new[] { result.CompilerOutput }.Concat(result.Tests.Select(t => t.Message)).OfType<string>()];
        output.WriteLine($"{caseName}: {result.Verdict} in {took.TotalSeconds:F1} s (expected {string.Join(" | ", expected.Verdicts)})");
        foreach (string message in messages)
        {
            output.WriteLine("  " + message);
        }

        result.Verdict.ShouldBeOneOf(expected.Verdicts, $"{caseName}: {expected.Description}");
        if (expected.MessageContainsAny is { Length: > 0 } fragments)
        {
            messages.Any(m => fragments.Any(f => m.Contains(f, StringComparison.OrdinalIgnoreCase)))
                .ShouldBeTrue($"{caseName}: no message contains any of [{string.Join(", ", fragments)}]; got [{string.Join(" / ", messages)}]");
        }

        if (expected.MaxSeconds is { } max)
        {
            took.ShouldBeLessThan(TimeSpan.FromSeconds(max), $"{caseName} took {took.TotalSeconds:F1} s");
        }

        await ShouldBeRemovedAsync(job);
    }

    /// <summary>The worker's real settings, with only the image swapped for the one under test.</summary>
    private SandboxRunner WorkerRunner()
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(HostileCases.RepositoryRoot, "src", "Worker", "appsettings.json"), optional: false)
            .AddEnvironmentVariables()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Sandbox:Images:algorithms"] = SandboxEnvironment.Image })
            .Build();
        SandboxOptions settings = configuration.GetSection(SandboxOptions.SectionName).Get<SandboxOptions>()
                                  ?? throw new InvalidOperationException("src/Worker/appsettings.json has no Sandbox section.");
        output.WriteLine($"flags: runtime={settings.Runtime} pids={settings.PidsLimit} cpus={settings.Cpus} tmpfs={settings.TmpfsMb}m image={settings.ImageFor("algorithms")}");
        return new SandboxRunner(_docker, Microsoft.Extensions.Options.Options.Create(settings), NullLogger<SandboxRunner>.Instance);
    }

    private async Task ShouldBeRemovedAsync(GradeRequested job)
    {
        IList<ContainerListResponse> left = await _docker.Containers.ListContainersAsync(new ContainersListParameters
        {
            All = true,
            Filters = new Dictionary<string, IDictionary<string, bool>>
            {
                ["label"] = new Dictionary<string, bool> { [$"{SandboxRunner.SubmissionLabel}={job.SubmissionId}"] = true }
            }
        });
        left.ShouldBeEmpty();   // SB-03: force-removed whatever the case did
    }

    /// <summary><c>expected.json</c>: <c>verdicts</c> (any of), optional message fragments, limits and a wall-time bound.</summary>
    private sealed record Expectation(
        string Description,
        string[] Verdicts,
        string[]? MessageContainsAny,
        int? TimeoutSeconds,
        int? MemoryMb,
        int? MaxSeconds);
}
