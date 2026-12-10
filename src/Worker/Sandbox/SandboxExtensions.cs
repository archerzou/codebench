using CodeBench.Worker.Common;
using CodeBench.Worker.Messaging;
using Docker.DotNet;
using Microsoft.Extensions.Options;

namespace CodeBench.Worker.Sandbox;

internal static class SandboxExtensions
{
    internal const string DockerHostKey = "DOCKER_HOST";

    /// <summary>
    /// The grading pipeline of the worker (2.9): a <see cref="DockerClient"/> on <c>DOCKER_HOST</c> — required, never
    /// defaulted, so the worker can't silently fall back to a host socket (SB-02; compose: <c>tcp://sandbox-daemon:2375</c>)
    /// — plus <see cref="SandboxOptions"/> (validated at start), the bundle cache, the sandbox runner, the job consumer,
    /// the janitor and the image puller.
    /// </summary>
    internal static IServiceCollection AddSandbox(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<SandboxOptions>()
            .Bind(configuration.GetSection(SandboxOptions.SectionName))
            .Validate(o => o.MaxParallel is >= 1 and <= 64, "Sandbox:MaxParallel must be 1-64")
            .Validate(o => o.PidsLimit is >= 16 and <= 4096, "Sandbox:PidsLimit must be 16-4096")
            // ≥ 0.01: Linux's smallest usable CFS quota (1 ms per 100 ms). Smaller rounds to NanoCPUs = 0 = NO limit (SB-01).
            .Validate(o => o.Cpus is >= SandboxOptions.MinCpus and <= 16, "Sandbox:Cpus must be between 0.01 and 16")
            .Validate(o => o.TmpfsMb is >= 8 and <= 1024, "Sandbox:TmpfsMb must be 8-1024")
            .Validate(o => o.StartupTimeoutSeconds is >= 1 and <= 300, "Sandbox:StartupTimeoutSeconds must be 1-300")
            .Validate(o => !string.IsNullOrWhiteSpace(o.Runtime), "Sandbox:Runtime must be set (runc or runsc)")
            .ValidateOnStart();

        services.AddSingleton<IDockerClient>(_ =>
        {
            return new DockerClientBuilder().WithEndpoint(SandboxDaemonEndpoint(configuration[DockerHostKey])).Build();
        });

        services.AddSingleton<IDateTimeProvider, DateTimeProvider>();
        services.AddSingleton<BundleCache>();
        services.AddSingleton<SandboxRunner>();
        services.AddSingleton<SandboxImages>();

        services.AddHostedService<ImagePuller>();
        services.AddHostedService<SubmissionConsumer>();
        services.AddHostedService<SandboxJanitor>();

        return services;
    }

    /// <summary>
    /// <c>DOCKER_HOST</c> as the sandbox daemon's endpoint: required, and <b>tcp://</b> only. A <c>unix://</c> or
    /// <c>npipe://</c> socket is the local (host) daemon — user code must never run there (SB-02), so it's refused even
    /// when set explicitly on a host-run worker.
    /// </summary>
    internal static Uri SandboxDaemonEndpoint(string? dockerHost)
    {
        if (string.IsNullOrWhiteSpace(dockerHost) || !Uri.TryCreate(dockerHost.Trim(), UriKind.Absolute, out Uri? uri))
        {
            throw new InvalidOperationException(
                "DOCKER_HOST is not set to the sandbox daemon (compose: tcp://sandbox-daemon:2375; dev: tcp://127.0.0.1:2375). " +
                "The worker never falls back to a default (host) Docker socket.");
        }

        if (uri.Scheme != "tcp")
        {
            throw new InvalidOperationException(
                $"DOCKER_HOST '{uri.Scheme}://…' is a local Docker socket; the worker only talks to the sandbox daemon over tcp:// (SB-02).");
        }

        return uri;
    }

    /// <summary>For tests and diagnostics: the validated options as the worker sees them.</summary>
    internal static SandboxOptions Sandbox(this IServiceProvider services) => services.GetRequiredService<IOptions<SandboxOptions>>().Value;
}
