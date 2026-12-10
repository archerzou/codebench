namespace CodeBench.Worker.Sandbox;

/// <summary>
/// "Every configured sandbox image is present on the daemon" — opened once by <see cref="ImagePuller"/>, awaited by the
/// job consumer before it takes any job. Without it, jobs arriving while a fresh daemon still pulls would burn their
/// deliveries on "image not found" and end as InternalError.
/// </summary>
internal sealed class SandboxImages
{
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public bool IsReady => _ready.Task.IsCompleted;

    public void MarkReady() => _ready.TrySetResult();

    public Task WaitUntilReadyAsync(CancellationToken cancellationToken) => _ready.Task.WaitAsync(cancellationToken);
}
