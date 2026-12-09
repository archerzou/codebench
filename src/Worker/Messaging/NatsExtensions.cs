using NATS.Client.Core;
using NATS.Client.JetStream;
using NATS.Client.ObjectStore;
using NATS.Net;

namespace CodeBench.Worker.Messaging;

internal static class NatsExtensions
{
    /// <summary>
    /// One <see cref="NatsClient"/> for the worker process (2.3.1), from <c>ConnectionStrings:Nats</c> — the worker's only
    /// backend connection (AR-02: no database). JetStream (jobs in, results out) and the object store (problem bundles)
    /// share it. The API owns the topology (<c>JetStreamSetup</c>); the worker only binds its durable consumer (<see cref="SubmissionConsumer"/>).
    /// </summary>
    internal static IServiceCollection AddNats(this IServiceCollection services, IConfiguration configuration)
    {
        string? url = configuration.GetConnectionString("Nats");

        services.AddSingleton(sp =>
        {
            if (string.IsNullOrWhiteSpace(url))
            {
                throw new InvalidOperationException(
                    "ConnectionStrings:Nats is not configured (compose sets ConnectionStrings__Nats; dev: dotnet user-secrets).");
            }

            return new NatsClient(NatsOpts.Default with
            {
                Url = url,
                Name = "codebench-worker",
                LoggerFactory = sp.GetRequiredService<ILoggerFactory>()
            });
        });
        services.AddSingleton<INatsConnection>(sp => sp.GetRequiredService<NatsClient>().Connection);
        services.AddSingleton<INatsJSContext>(sp => sp.GetRequiredService<NatsClient>().CreateJetStreamContext());
        services.AddSingleton<INatsObjContext>(sp => sp.GetRequiredService<NatsClient>().CreateObjectStoreContext());

        return services;
    }
}
