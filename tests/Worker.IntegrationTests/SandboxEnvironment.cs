using CodeBench.Contracts;
using CodeBench.Worker.Sandbox;
using Docker.DotNet;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Worker.IntegrationTests;

/// <summary>
/// The Docker engine and sandbox image the worker tests run against. The deployed worker only ever uses DOCKER_HOST
/// (the sandbox daemon, SB-02); these tests use <c>CODEBENCH_TEST_DOCKER_HOST</c> or the local engine, and the image
/// <c>CODEBENCH_TEST_SANDBOX_IMAGE</c> (default <c>codebench-sandbox-algorithms:dev</c>, built in 2.8).
/// </summary>
internal static class SandboxEnvironment
{
    public static string Image { get; } =
        Environment.GetEnvironmentVariable("CODEBENCH_TEST_SANDBOX_IMAGE") is { Length: > 0 } image ? image : "codebench-sandbox-algorithms:dev";

    public static IDockerClient Docker() => new DockerClientBuilder().WithEndpoint(new Uri(Endpoint())).Build();

    public static SandboxOptions Options() => new() { Images = new() { ["algorithms"] = Image } };

    public static SandboxRunner Runner(IDockerClient docker, ILogger<SandboxRunner>? logger = null) =>
        new(docker, Microsoft.Extensions.Options.Options.Create(Options()), logger ?? NullLogger<SandboxRunner>.Instance);

    /// <summary>Fails with instructions rather than a cryptic pull error when the image hasn't been built.</summary>
    public static async Task EnsureImageAsync(IDockerClient docker)
    {
        ArgumentNullException.ThrowIfNull(docker);
        try
        {
            await docker.Images.InspectImageAsync(Image);
        }
        catch (DockerImageNotFoundException exception)
        {
            throw new InvalidOperationException(
                $"Sandbox image {Image} not found. Build it first: docker build -f sandbox-images/algorithms.Dockerfile -t {Image} .",
                exception);
        }
    }

    /// <summary>sum-of-evens with a visible test and a hidden generated one whose expectation comes from the reference.</summary>
    public static ProblemBundle SumOfEvens()
    {
        const string Reference = "public class Solution { public long SumOfEvens(int[] nums) { long s = 0; foreach (var n in nums) if ((n & 1) == 0) s += n; return s; } }";
        static System.Text.Json.JsonElement Json(string json) => System.Text.Json.JsonElement.Parse(json);
        return new ProblemBundle(
            "sum-of-evens", 1, "algorithms", "public long SumOfEvens(int[] nums)", new BundleLimits(10, 256),
            [
                new BundleTest("Example", false, Json("[[1,2,3,4]]"), Json("6"), null, "exact", null, null),
                new BundleTest("200k elements", true, Json("""[{"$gen":"randomInts","count":200000,"min":-1000,"max":1000,"seed":42}]"""),
                    Json("""{"$ref":"reference"}"""), null, "exact", 30, 1024)
            ],
            null, null, null, null, null, Reference);
    }

    public static GradeRequested Job(string code, int timeoutSeconds = 10, int memoryMb = 256) =>
        new(Guid.NewGuid(), "sum-of-evens", 1, "algorithms", IncludeHidden: true, code, timeoutSeconds, memoryMb);

    private static string Endpoint()
    {
        if (Environment.GetEnvironmentVariable("CODEBENCH_TEST_DOCKER_HOST") is { Length: > 0 } host)
        {
            return host;
        }

        return OperatingSystem.IsWindows() ? "npipe://./pipe/docker_engine" : "unix:///var/run/docker.sock";
    }
}
