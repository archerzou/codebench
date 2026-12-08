using Npgsql;
using Serilog;
using Serilog.Sinks.OpenTelemetry;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Web.Api.Common.Extensions;

internal static class OpenTelemetryExtensions
{
    /// <summary>The one switch for all three signals: set → traces, metrics and logs go to this OTLP endpoint.</summary>
    internal const string OtlpEndpointKey = "OTEL_EXPORTER_OTLP_ENDPOINT";

    internal const string DefaultServiceName = "codebench-api";

    /// <summary><c>OTEL_SERVICE_NAME</c> if set, else <c>codebench-api</c> (NM-09) — the same name on traces, metrics and logs.</summary>
    internal static string ServiceName(IConfiguration configuration) =>
        configuration["OTEL_SERVICE_NAME"] is { } name && !string.IsNullOrWhiteSpace(name) ? name.Trim() : DefaultServiceName;

    /// <summary>The OTLP endpoint, or null when telemetry export is off (unset, empty or whitespace — e.g. tests).</summary>
    internal static string? OtlpEndpoint(IConfiguration configuration) =>
        configuration[OtlpEndpointKey] is { } endpoint && !string.IsNullOrWhiteSpace(endpoint) ? endpoint.Trim() : null;

    internal const string OtlpProtocolKey = "OTEL_EXPORTER_OTLP_PROTOCOL";

    /// <summary>
    /// <c>OTEL_EXPORTER_OTLP_PROTOCOL</c> as the Serilog sink's enum — the same setting the OpenTelemetry SDK applies to
    /// traces and metrics, so logs never use a different protocol. gRPC when unset or unrecognised (the SDK default).
    /// </summary>
    internal static OtlpProtocol Protocol(IConfiguration configuration) =>
        configuration[OtlpProtocolKey]?.Trim().ToUpperInvariant() switch
        {
            "HTTP/PROTOBUF" => OtlpProtocol.HttpProtobuf,
            _ => OtlpProtocol.Grpc
        };

    /// <summary>
    /// Serilog → console always, plus OTLP (Loki in the <c>observability</c> container) when
    /// <see cref="OtlpEndpointKey"/> is set — in code rather than in appsettings, so the same key that turns on traces
    /// and metrics turns on logs, in every environment.
    /// </summary>
    internal static LoggerConfiguration WithOtlpLogs(this LoggerConfiguration logger, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(logger);

        if (OtlpEndpoint(configuration) is not { } endpoint)
        {
            return logger;
        }

        string serviceName = ServiceName(configuration);
        OtlpProtocol protocol = Protocol(configuration);
        string logsEndpoint = LogsEndpoint(endpoint, protocol);
        return logger.WriteTo.OpenTelemetry(options =>
        {
            options.Endpoint = logsEndpoint;
            options.Protocol = protocol;
            options.ResourceAttributes = new Dictionary<string, object> { ["service.name"] = serviceName };
        });
    }

    /// <summary>
    /// The URL the log sink posts to. gRPC takes the base endpoint; over HTTP the SDK appends <c>/v1/traces</c> and
    /// <c>/v1/metrics</c> to the base itself, but the Serilog sink needs the full logs path, so it's appended here.
    /// </summary>
    internal static string LogsEndpoint(string endpoint, OtlpProtocol protocol)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(endpoint);

        if (protocol != OtlpProtocol.HttpProtobuf || endpoint.EndsWith("/v1/logs", StringComparison.OrdinalIgnoreCase))
        {
            return endpoint;
        }

        return endpoint.TrimEnd('/') + "/v1/logs";
    }

    internal static IServiceCollection AddObservability(this IServiceCollection services, IConfiguration configuration)
    {
        string serviceName = ServiceName(configuration);

        services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(serviceName))
            .WithTracing(tracing => tracing
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddNpgsql())
            .WithMetrics(metrics => metrics
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddRuntimeInstrumentation());

        // Export to any OTLP-compatible backend (Aspire dashboard, Jaeger, Grafana, etc.)
        // when an endpoint is configured via the standard OTEL_EXPORTER_OTLP_ENDPOINT variable.
        if (OtlpEndpoint(configuration) is not null)
        {
            services.AddOpenTelemetry().UseOtlpExporter();
        }

        return services;
    }
}
