using CodeBench.Worker.Common;
using Docker.DotNet;
using Docker.DotNet.Models;
using Microsoft.Extensions.Options;

namespace CodeBench.Worker.Sandbox;

/// <summary>
/// At start-up, pulls every configured sandbox image into the sandbox daemon (2.9.10), with the registry credentials when
/// set (private GHCR images). A failed pull is fine when the image is already there (local dev loads images with
/// <c>scripts/load-sandbox-image.ps1</c>); otherwise it retries with backoff until the daemon and registry answer.
/// Jobs that arrive before their image is present fail and are redelivered (the consumer naks).
/// </summary>
internal sealed class ImagePuller(IDockerClient docker, IOptions<SandboxOptions> options, ILogger<ImagePuller> logger) : BackgroundService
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

            await StartupRetry.RunAsync($"Pull sandbox image {image}", ct => EnsureAsync(image, settings.Registry, ct), logger, stoppingToken);
        }
    }

    internal async Task EnsureAsync(string image, RegistryOptions registry, CancellationToken cancellationToken)
    {
        (string name, string tag) = Split(image);
        AuthConfig? auth = registry.HasCredentials
            ? new AuthConfig { Username = registry.Username, Password = registry.Password, ServerAddress = Registry(name) }
            : null;
        try
        {
            await docker.Images.CreateImageAsync(new ImagesCreateParameters { FromImage = name, Tag = tag }, auth, new Progress<JSONMessage>(), cancellationToken);
            logger.LogInformation("Sandbox image {Image} pulled", image);
        }
        catch (DockerApiException pullFailure)
        {
            try
            {
                await docker.Images.InspectImageAsync(image, cancellationToken);
                logger.LogInformation(pullFailure, "Sandbox image {Image} not pullable ({Reason}); using the local copy", image, pullFailure.StatusCode);
            }
            catch (DockerImageNotFoundException)
            {
                throw new InvalidOperationException($"Sandbox image {image} can't be pulled and isn't present.", pullFailure);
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
