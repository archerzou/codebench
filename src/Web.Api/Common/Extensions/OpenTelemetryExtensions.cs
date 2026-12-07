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
        configuration["OTEL_SERVICE_NAME"] is { Length: > 0 } name ? name : DefaultServiceName;

    /// <summary>The OTLP endpoint (gRPC), or null when telemetry export is off (e.g. tests).</summary>
    internal static string? OtlpEndpoint(IConfiguration configuration) =>
        configuration[OtlpEndpointKey] is { Length: > 0 } endpoint ? endpoint : null;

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
        return logger.WriteTo.OpenTelemetry(options =>
        {
            options.Endpoint = endpoint;
            options.Protocol = OtlpProtocol.Grpc;
            options.ResourceAttributes = new Dictionary<string, object> { ["service.name"] = serviceName };
        });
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
