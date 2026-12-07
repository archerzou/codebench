using CodeBench.Worker.Messaging;

HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);

builder.Services.AddNats(builder.Configuration);   // 2.3.1: one NatsClient + JetStream / object store contexts

// Phase 2 (docs/guide/03-worker-and-sandbox.md):
//   - DockerClient pointed at DOCKER_HOST (the sandbox daemon, never the host socket)
//   - SandboxOptions (Sandbox:Images, Sandbox:Runtime, Sandbox:MaxParallel)
//   - SubmissionConsumer, SandboxRunner, SandboxJanitor, problem-bundle cache

IHost host = builder.Build();
await host.RunAsync();
