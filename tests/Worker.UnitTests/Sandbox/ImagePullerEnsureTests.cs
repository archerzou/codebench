using System.Net;
using CodeBench.Worker.Sandbox;
using Docker.DotNet;
using Docker.DotNet.Models;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Worker.UnitTests.Sandbox;

/// <summary>2.9.10: a pull only counts when the image is on the daemon afterwards; a local copy is fine when pulling fails.</summary>
public sealed class ImagePullerEnsureTests
{
    private readonly IDockerClient _docker = Substitute.For<IDockerClient>();
    private readonly IImageOperations _images = Substitute.For<IImageOperations>();

    public ImagePullerEnsureTests() => _docker.Images.Returns(_images);

    private ImagePuller Puller() =>
        new(_docker, Options.Create(new SandboxOptions()), new SandboxImages(), NullLogger<ImagePuller>.Instance);

    [Fact]
    public async Task EnsureAsync_Should_Fail_When_ThePullReportedAnErrorInItsProgressStream()
    {
        // HTTP 200, but a layer failed mid-stream — and the image isn't there.
        _images.CreateImageAsync(Arg.Any<ImagesCreateParameters>(), Arg.Any<AuthConfig?>(), Arg.Any<IProgress<JSONMessage>>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                call.ArgAt<IProgress<JSONMessage>>(2).Report(new JSONMessage { Error = new JSONError { Message = "failed to register layer" } });
                return Task.CompletedTask;
            });
        _images.InspectImageAsync("img:1", Arg.Any<CancellationToken>())
            .Returns<Task<ImageInspectResponse>>(_ => throw new DockerImageNotFoundException(HttpStatusCode.NotFound, "no such image"));
        using ImagePuller puller = Puller();

        InvalidOperationException error = await Should.ThrowAsync<InvalidOperationException>(
            () => puller.EnsureAsync("img:1", new RegistryOptions(), CancellationToken.None));

        error.Message.ShouldContain("failed to register layer");   // so StartupRetry keeps trying, with the real reason
    }

    [Fact]
    public async Task EnsureAsync_Should_UseTheLocalCopy_When_PullingFailsButTheImageIsPresent()
    {
        _images.CreateImageAsync(Arg.Any<ImagesCreateParameters>(), Arg.Any<AuthConfig?>(), Arg.Any<IProgress<JSONMessage>>(), Arg.Any<CancellationToken>())
            .Returns<Task>(_ => throw new DockerApiException(HttpStatusCode.NotFound, "pull access denied"));
        _images.InspectImageAsync("codebench-sandbox-algorithms:dev", Arg.Any<CancellationToken>()).Returns(new ImageInspectResponse());
        using ImagePuller puller = Puller();

        await Should.NotThrowAsync(() => puller.EnsureAsync("codebench-sandbox-algorithms:dev", new RegistryOptions(), CancellationToken.None));
    }
}
