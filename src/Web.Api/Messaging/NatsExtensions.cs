using NATS.Client.Core;
using NATS.Client.JetStream;
using NATS.Client.ObjectStore;
using NATS.Net;

namespace Web.Api.Messaging;

internal static class NatsExtensions
{
    /// <summary>
    /// One <see cref="NatsClient"/> for the process (2.3.1), from <c>ConnectionStrings:Nats</c>
    /// (<c>nats://user:pass@host:4222</c> — credentials travel in the URL). Everything else is derived from it, so the
    /// whole API shares one connection: <see cref="INatsConnection"/> (health check), <see cref="INatsJSContext"/>
    /// (streams, outbox publisher, results consumer) and <see cref="INatsObjContext"/> (problem bundles).
    /// It connects lazily on first use, so a NATS outage surfaces in <c>/health</c> instead of failing startup;
    /// <see cref="JetStreamSetup"/> creates the streams and the bucket in the background once NATS is reachable.
    /// </summary>
    internal static IServiceCollection AddNats(this IServiceCollection services, IConfiguration configuration)
    {
        string? url = configuration.GetConnectionString("Nats");

        services.AddSingleton(sp =>
        {
            if (string.IsNullOrWhiteSpace(url))
            {
                throw new InvalidOperationException(
                    "ConnectionStrings:Nats is not configured (dev: set it with dotnet user-secrets — see docs/guide/08-config-and-secrets.md).");
            }

            return new NatsClient(NatsOpts.Default with
            {
                Url = url,
                Name = "codebench-api",
                LoggerFactory = sp.GetRequiredService<ILoggerFactory>()
            });
        });
        services.AddSingleton<INatsConnection>(sp => sp.GetRequiredService<NatsClient>().Connection);
        services.AddSingleton<INatsJSContext>(sp => sp.GetRequiredService<NatsClient>().CreateJetStreamContext());
        services.AddSingleton<INatsObjContext>(sp => sp.GetRequiredService<NatsClient>().CreateObjectStoreContext());

        services.AddHostedService<JetStreamSetup>();

        // 2.4: bundles {slug}/v{version} — written by the seeder / PublishProblem, back-filled at start.
        services.AddScoped<ProblemBundlePublisher>();
        services.AddHostedService<ProblemBundleBackfill>();

        // 2.5: outbox → JetStream (MQ-01/02/04).
        services.Configure<OutboxOptions>(configuration.GetSection(OutboxOptions.SectionName));
        services.AddSingleton<OutboxPublisher>();
        services.AddHostedService(sp => sp.GetRequiredService<OutboxPublisher>());

        // 2.6: results.graded → submission verdict, test results, progress (MQ-03).
        services.AddScoped<GradeResultRecorder>();
        services.AddHostedService<GradeResultConsumer>();

        return services;
    }
}
