using CodeBench.Sandbox.Runner.Harness;

// The sandbox runner (2.7, guide 03): stdin = one SandboxRunRequest (bundle + code), stdout = a nonce line, then one
// nonce-delimited SandboxRunResult block (RunnerProtocol). The raw streams are opened here, before any user code exists.
// `--grader <kind>` (set by each sandbox image's ENTRYPOINT) pins the grader kind the image accepts.
using Stream stdin = Console.OpenStandardInput();
using Stream stdout = Console.OpenStandardOutput();
return RunnerHost.Run(stdin, stdout, Console.Error, RunnerHost.GraderArgument(args));
