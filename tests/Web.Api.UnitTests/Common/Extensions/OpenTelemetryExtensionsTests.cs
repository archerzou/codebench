using Microsoft.Extensions.Configuration;
using Web.Api.Common.Extensions;

namespace Web.Api.UnitTests.Common.Extensions;

/// <summary>One switch (<c>OTEL_EXPORTER_OTLP_ENDPOINT</c>) and one name (<c>codebench-api</c>) for traces, metrics and logs.</summary>
public sealed class OpenTelemetryExtensionsTests
{
    private static IConfiguration Config(params (string Key, string? Value)[] values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Key, v.Value))).Build();

    [Fact]
    public void ServiceName_Should_DefaultToCodebenchApi_When_NotConfigured()
    {
        OpenTelemetryExtensions.ServiceName(Config()).ShouldBe("codebench-api");
        OpenTelemetryExtensions.ServiceName(Config(("OTEL_SERVICE_NAME", ""))).ShouldBe("codebench-api");
    }

    [Fact]
    public void ServiceName_Should_UseOtelServiceName_When_Configured()
    {
        OpenTelemetryExtensions.ServiceName(Config(("OTEL_SERVICE_NAME", "codebench-api-blue"))).ShouldBe("codebench-api-blue");
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("http://localhost:4317", "http://localhost:4317")]
    public void OtlpEndpoint_Should_BeNullUnlessConfigured_When_Read(string? configured, string? expected)
    {
        OpenTelemetryExtensions.OtlpEndpoint(Config(("OTEL_EXPORTER_OTLP_ENDPOINT", configured))).ShouldBe(expected);
    }
}
