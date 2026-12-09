using CodeBench.Worker.Messaging;
using CodeBench.Worker.Sandbox;

// The grading worker (2.9, guide 03): NATS jobs in → sandbox containers on the sandbox daemon → results out.
// Holds no database, Clerk or payment configuration (AR-02).
HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);

builder.Services.AddNats(builder.Configuration);      // one NatsClient + JetStream / object store contexts (2.3.1)
builder.Services.AddSandbox(builder.Configuration);   // Docker on DOCKER_HOST, SandboxRunner, consumer, janitor, image pull

IHost host = builder.Build();
await host.RunAsync();
