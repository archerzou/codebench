using CodeBench.Worker.Sandbox;

namespace Worker.UnitTests.Sandbox;

/// <summary>2.9.10: image references split into name/tag, and the registry credentials go to the right host.</summary>
public sealed class ImagePullerTests
{
    [Theory]
    [InlineData("ghcr.io/me/codebench-sandbox-algorithms:abc123", "ghcr.io/me/codebench-sandbox-algorithms", "abc123")]
    [InlineData("codebench-sandbox-algorithms:dev", "codebench-sandbox-algorithms", "dev")]
    [InlineData("codebench-sandbox-algorithms", "codebench-sandbox-algorithms", "latest")]
    [InlineData("localhost:5000/sandbox", "localhost:5000/sandbox", "latest")]   // a port isn't a tag
    [InlineData("localhost:5000/sandbox:v2", "localhost:5000/sandbox", "v2")]
    public void Split_Should_SeparateNameAndTag_When_Parsed(string image, string name, string tag)
    {
        ImagePuller.Split(image).ShouldBe((name, tag));
    }

    [Theory]
    [InlineData("ghcr.io/me/img", "ghcr.io")]
    [InlineData("localhost:5000/img", "localhost:5000")]
    [InlineData("me/img", "https://index.docker.io/v1/")]
    [InlineData("img", "https://index.docker.io/v1/")]
    public void Registry_Should_FindTheRegistryHost_When_Parsed(string name, string registry)
    {
        ImagePuller.Registry(name).ShouldBe(registry);
    }
}
