using CodeBench.Worker.Sandbox;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Worker.UnitTests.Sandbox;

/// <summary>SB-01/SB-02 at configuration time: only the sandbox daemon over tcp://, and always a real CPU limit.</summary>
public sealed class SandboxExtensionsTests
{
    [Theory]
    [InlineData("tcp://sandbox-daemon:2375")]
    [InlineData("tcp://127.0.0.1:2375")]
    public void SandboxDaemonEndpoint_Should_AcceptTheDocumentedTcpEndpoints_When_Configured(string dockerHost)
    {
        SandboxExtensions.SandboxDaemonEndpoint(dockerHost).Scheme.ShouldBe("tcp");
    }

    [Theory]
    [InlineData("unix:///var/run/docker.sock")]   // the host daemon on Linux
    [InlineData("npipe://./pipe/docker_engine")]   // the host daemon on Windows
    [InlineData("")]
    [InlineData(null)]
    [InlineData("not a uri")]
    public void SandboxDaemonEndpoint_Should_Refuse_When_ItIsNotTheSandboxDaemon(string? dockerHost)
    {
        Should.Throw<InvalidOperationException>(() => SandboxExtensions.SandboxDaemonEndpoint(dockerHost));
    }

    [Theory]
    [InlineData("0.0000000005", false)]   // would round to NanoCPUs = 0 → no limit
    [InlineData("0.009", false)]
    [InlineData("0.01", true)]
    [InlineData("1.0", true)]
    [InlineData("17", false)]
    public void Options_Should_RequireAUsableCpuLimit_When_Validated(string cpus, bool valid)
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Sandbox:Cpus"] = cpus, ["DOCKER_HOST"] = "tcp://127.0.0.1:2375" })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSandbox(configuration);
        using ServiceProvider provider = services.BuildServiceProvider();

        if (valid)
        {
            provider.GetRequiredService<IOptions<SandboxOptions>>().Value.Cpus.ShouldBe(double.Parse(cpus, System.Globalization.CultureInfo.InvariantCulture));
        }
        else
        {
            Should.Throw<OptionsValidationException>(() => provider.GetRequiredService<IOptions<SandboxOptions>>().Value);
        }
    }
}
