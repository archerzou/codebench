using System.Text.Json;
using CodeBench.Contracts;

namespace CodeBench.Worker.Sandbox;

/// <summary>
/// Reads a sandbox's stdout (2.9.6, SB-04): the nonce is taken from the first line (printed before any user code ran),
/// and exactly one <c>BEGIN</c>/JSON/<c>END</c> block carrying it is accepted. No nonce line, no block, two blocks,
/// truncated output, invalid JSON or a result that fails validation are all rejected with a reason — the caller turns
/// that into <c>InternalError</c>. Anything the user's code printed is ignored.
/// </summary>
internal static class RunnerOutput
{
    private static readonly JsonSerializerOptions WireJson = new(JsonSerializerDefaults.Web);

    private static readonly HashSet<string> KnownVerdicts = new(StringComparer.Ordinal)
    {
        Verdicts.Accepted, Verdicts.WrongAnswer, Verdicts.CompileError, Verdicts.Timeout, Verdicts.BudgetExceeded, Verdicts.InternalError
    };

    public static bool TryParse(string stdout, bool truncated, out SandboxRunResult? result, out string? reason)
    {
        ArgumentNullException.ThrowIfNull(stdout);
        result = null;

        if (truncated)
        {
            reason = $"stdout exceeded {RunnerProtocol.MaxOutputBytes} bytes";
            return false;
        }

        string[] lines = stdout.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        if (lines.Length == 0 || !lines[0].StartsWith(RunnerProtocol.NoncePrefix, StringComparison.Ordinal))
        {
            reason = "no nonce line";
            return false;
        }

        string nonce = lines[0][RunnerProtocol.NoncePrefix.Length..].Trim();
        if (nonce.Length < 16)
        {
            reason = "nonce too short";
            return false;
        }

        string begin = RunnerProtocol.BeginPrefix + nonce;
        int[] starts = [.. Enumerable.Range(0, lines.Length).Where(i => lines[i] == begin)];
        if (starts.Length != 1)
        {
            reason = starts.Length == 0 ? "no result block" : "more than one result block";
            return false;
        }

        int at = starts[0];
        if (at + 2 >= lines.Length || lines[at + 2] != RunnerProtocol.EndPrefix + nonce)
        {
            reason = "result block not terminated";
            return false;
        }

        try
        {
            result = JsonSerializer.Deserialize<SandboxRunResult>(lines[at + 1], WireJson);
        }
        catch (JsonException exception)
        {
            reason = "invalid result JSON: " + exception.Message;
            return false;
        }

        reason = Validate(result);
        if (reason is not null)
        {
            result = null;
            return false;
        }

        return true;
    }

    private static string? Validate(SandboxRunResult? result)
    {
        if (result is null)
        {
            return "empty result";
        }

        if (result.Verdict is null || !KnownVerdicts.Contains(result.Verdict))
        {
            return $"unknown verdict '{result.Verdict}'";
        }

        if (result.Tests is null)
        {
            return "no tests array";
        }

        if (result.Tests.Any(t => t is null || string.IsNullOrWhiteSpace(t.Name) || t.ElapsedMicros < 0 || t.AllocatedBytes < 0))
        {
            return "a test outcome is malformed";
        }

        return null;
    }
}
