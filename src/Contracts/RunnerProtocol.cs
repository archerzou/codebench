namespace CodeBench.Contracts;

/// <summary>
/// The runner's stdout protocol (SB-04). Before any user code is compiled, the runner prints
/// <c>CODEBENCH-NONCE {nonce}</c> as its first line; at the end it prints exactly one block
/// <c>CODEBENCH-RESULT-BEGIN {nonce}</c> · one line of <see cref="SandboxRunResult"/> JSON · <c>CODEBENCH-RESULT-END {nonce}</c>.
/// The worker takes the nonce from the first line and accepts only a single block carrying it; anything else
/// (no block, two blocks, oversize, invalid JSON) is <see cref="Verdicts.InternalError"/>. The nonce is a fresh GUID
/// held only in a local of the runner's entry point, so user code can't print a matching block.
/// </summary>
public static class RunnerProtocol
{
    public const string NoncePrefix = "CODEBENCH-NONCE ";
    public const string BeginPrefix = "CODEBENCH-RESULT-BEGIN ";
    public const string EndPrefix = "CODEBENCH-RESULT-END ";

    /// <summary>Stdout beyond this is not parsed (SB-04).</summary>
    public const int MaxOutputBytes = 1024 * 1024;

    /// <summary>Submitted code beyond this is rejected by the runner (SB-05; the API's own cap is 64 000 characters).</summary>
    public const int MaxCodeLength = 64 * 1024;
}
