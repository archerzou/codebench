using CodeBench.Worker.Common;
using Docker.DotNet;
using Docker.DotNet.Models;
using Microsoft.Extensions.Options;

namespace CodeBench.Worker.Sandbox;

/// <summary>
/// At start-up, pulls every configured sandbox image into the sandbox daemon (2.9.10), with the registry credentials when
/// set (private GHCR images). A failed pull is fine when the image is already there (local dev loads images with
/// <c>scripts/load-sandbox-image.ps1</c>); otherwise it retries with backoff until the daemon and registry answer.
/// Only once every image is verified present does it open <see cref="SandboxImages"/>, which the job consumer waits for.
/// </summary>
internal sealed class ImagePuller(IDockerClient docker, IOptions<SandboxOptions> options, SandboxImages images, ILogger<ImagePuller> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        SandboxOptions settings = options.Value;
        foreach ((string kind, string _) in settings.Images)
        {
            if (settings.ImageFor(kind) is not { } image)
            {
                continue;
            }

            if (!await StartupRetry.RunAsync($"Pull sandbox image {image}", ct => EnsureAsync(image, settings.Registry, ct), logger, stoppingToken))
            {
                return;   // stopping
            }
        }

        images.MarkReady();
        logger.LogInformation("Sandbox images ready; grading jobs can be taken");
    }

    internal async Task EnsureAsync(string image, RegistryOptions registry, CancellationToken cancellationToken)
    {
        (string name, string tag) = Split(image);
        AuthConfig? auth = registry.HasCredentials
            ? new AuthConfig { Username = registry.Username, Password = registry.Password, ServerAddress = Registry(name) }
            : null;
        var progress = new PullProgress();
        Exception? pullFailure = null;
        try
        {
            await docker.Images.CreateImageAsync(new ImagesCreateParameters { FromImage = name, Tag = tag }, auth, progress, cancellationToken);
        }
        catch (DockerApiException exception)
        {
            pullFailure = exception;   // e.g. a local-only image (dev); fine if it's present below
        }

        // The pull call returning isn't proof: the daemon can report a failed layer *inside* a 200 progress stream.
        try
        {
            await docker.Images.InspectImageAsync(image, cancellationToken);
        }
        catch (DockerImageNotFoundException notFound)
        {
            throw new InvalidOperationException(
                $"Sandbox image {image} is not on the daemon after pulling ({progress.Error ?? pullFailure?.Message ?? "no error reported"}).",
                pullFailure ?? notFound);
        }

        if (pullFailure is not null || progress.Error is not null)
        {
            logger.LogInformation(pullFailure, "Sandbox image {Image} not pulled ({Reason}); using the copy already on the daemon",
                image, progress.Error ?? pullFailure?.Message);
        }
        else
        {
            logger.LogInformation("Sandbox image {Image} pulled", image);
        }
    }

    /// <summary>Records the daemon's in-stream error synchronously (<see cref="Progress{T}"/> would report on the thread pool, too late).</summary>
    private sealed class PullProgress : IProgress<JSONMessage>
    {
        public string? Error { get; private set; }

        public void Report(JSONMessage value)
        {
            if (value?.Error?.Message is { Length: > 0 } message)
            {
                Error = message;
            }
        }
    }

    /// <summary><c>ghcr.io/me/img:tag</c> → (<c>ghcr.io/me/img</c>, <c>tag</c>); no tag → <c>latest</c>. A registry port isn't a tag.</summary>
    internal static (string Name, string Tag) Split(string image)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(image);
        int colon = image.LastIndexOf(':');
        return colon > image.LastIndexOf('/') ? (image[..colon], image[(colon + 1)..]) : (image, "latest");
    }

    /// <summary>The registry host of an image name (<c>ghcr.io</c>), or Docker Hub's when there's none.</summary>
    internal static string Registry(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        int slash = name.IndexOf('/');
        string first = slash < 0 ? string.Empty : name[..slash];
        return first.Contains('.', StringComparison.Ordinal) || first.Contains(':', StringComparison.Ordinal) || first == "localhost"
            ? first
            : "https://index.docker.io/v1/";
    }
}
