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
            .Validate(o => o.Cpus is > 0 and <= 16, "Sandbox:Cpus must be > 0 and <= 16")
            .Validate(o => o.TmpfsMb is >= 8 and <= 1024, "Sandbox:TmpfsMb must be 8-1024")
            .Validate(o => !string.IsNullOrWhiteSpace(o.Runtime), "Sandbox:Runtime must be set (runc or runsc)")
            .ValidateOnStart();

        services.AddSingleton<IDockerClient>(_ =>
        {
            string? endpoint = configuration[DockerHostKey];
            if (string.IsNullOrWhiteSpace(endpoint) || !Uri.TryCreate(endpoint, UriKind.Absolute, out Uri? uri))
            {
                throw new InvalidOperationException(
                    "DOCKER_HOST is not set to the sandbox daemon (compose: tcp://sandbox-daemon:2375; dev: tcp://127.0.0.1:2375). " +
                    "The worker never falls back to a default (host) Docker socket.");
            }

            return new DockerClientBuilder().WithEndpoint(uri).Build();
        });

        services.AddSingleton<IDateTimeProvider, DateTimeProvider>();
        services.AddSingleton<BundleCache>();
        services.AddSingleton<SandboxRunner>();

        services.AddHostedService<ImagePuller>();
        services.AddHostedService<SubmissionConsumer>();
        services.AddHostedService<SandboxJanitor>();

        return services;
    }

    /// <summary>For tests and diagnostics: the validated options as the worker sees them.</summary>
    internal static SandboxOptions Sandbox(this IServiceProvider services) => services.GetRequiredService<IOptions<SandboxOptions>>().Value;
}
