using Microsoft.Extensions.Configuration;
using Serilog.Sinks.OpenTelemetry;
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

    [Theory]
    [InlineData("   ")]
    [InlineData("\t")]
    public void OtlpEndpoint_Should_StayOff_When_OnlyWhitespace(string configured)
    {
        OpenTelemetryExtensions.OtlpEndpoint(Config(("OTEL_EXPORTER_OTLP_ENDPOINT", configured))).ShouldBeNull();
    }

    [Theory]
    [InlineData(null, OtlpProtocol.Grpc)]
    [InlineData("grpc", OtlpProtocol.Grpc)]
    [InlineData("http/protobuf", OtlpProtocol.HttpProtobuf)]
    [InlineData(" HTTP/Protobuf ", OtlpProtocol.HttpProtobuf)]
    [InlineData("carrier-pigeon", OtlpProtocol.Grpc)]
    public void Protocol_Should_FollowOtelExporterOtlpProtocol_When_Configured(string? configured, OtlpProtocol expected)
    {
        OpenTelemetryExtensions.Protocol(Config(("OTEL_EXPORTER_OTLP_PROTOCOL", configured))).ShouldBe(expected);
    }

    [Theory]
    [InlineData("http://observability:4317", OtlpProtocol.Grpc, "http://observability:4317")]
    [InlineData("http://observability:4318", OtlpProtocol.HttpProtobuf, "http://observability:4318/v1/logs")]
    [InlineData("http://observability:4318/", OtlpProtocol.HttpProtobuf, "http://observability:4318/v1/logs")]
    [InlineData("http://observability:4318/v1/logs", OtlpProtocol.HttpProtobuf, "http://observability:4318/v1/logs")]
    public void LogsEndpoint_Should_AddTheLogsPathOnlyForHttp_When_Built(string endpoint, OtlpProtocol protocol, string expected)
    {
        OpenTelemetryExtensions.LogsEndpoint(endpoint, protocol).ShouldBe(expected);
    }
}
