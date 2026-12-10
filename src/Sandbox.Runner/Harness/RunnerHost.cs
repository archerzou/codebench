using System.Text;
using System.Text.Json;
using CodeBench.Contracts;
using CodeBench.Sandbox.Runner.Graders.Algorithms;

namespace CodeBench.Sandbox.Runner.Harness;

/// <summary>
/// The runner's whole life (2.7.1, 2.7.7, SB-04/SB-05):
/// <list type="number">
/// <item>Create a nonce — a local of this method only — and print <c>CODEBENCH-NONCE {nonce}</c> before reading or
/// compiling anything the learner wrote.</item>
/// <item>Silence <see cref="Console"/> (user output is ignored anyway; this stops it crowding out the result within the
/// worker's 1 MB read) — the result goes to the <b>raw</b> stdout stream captured up front, which
/// <c>Console.SetOut</c> in user code can't redirect.</item>
/// <item>Read one <see cref="SandboxRunRequest"/> from stdin (capped), dispatch on the grader kind, write exactly one
/// result block. Anything that isn't the learner's fault becomes <c>InternalError</c>, with the reason on stderr.</item>
/// </list>
/// </summary>
internal static class RunnerHost
{
    /// <summary>Bundle + code; generators keep large inputs out of the bundle, so this is generous.</summary>
    internal const int MaxInputBytes = 16 * 1024 * 1024;

    private static readonly JsonSerializerOptions WireJson = new(JsonSerializerDefaults.Web);

    /// <param name="imageGrader">
    /// The grader kind this image was built for (<c>--grader</c> in its ENTRYPOINT). A bundle of another kind is refused:
    /// a job routed to the wrong image fails loudly as <c>InternalError</c> instead of being graded by the wrong rules.
    /// Null (tests, local runs) accepts any kind this runner implements.
    /// </param>
    public static int Run(Stream stdin, Stream stdout, TextWriter diagnostics, string? imageGrader = null)
    {
        ArgumentNullException.ThrowIfNull(stdin);
        ArgumentNullException.ThrowIfNull(stdout);
        ArgumentNullException.ThrowIfNull(diagnostics);

        string nonce = Guid.NewGuid().ToString("N");
        WriteLine(stdout, RunnerProtocol.NoncePrefix + nonce);

        TextWriter originalOut = Console.Out, originalError = Console.Error;
        Console.SetOut(TextWriter.Null);
        Console.SetError(TextWriter.Null);

        SandboxRunResult result;
        try
        {
            result = Grade(stdin, imageGrader);
        }
        catch (Exception exception) when (exception is InvalidDataException or JsonException or NotSupportedException)
        {
            diagnostics.WriteLine("Bundle or request invalid: " + exception.Message);
            result = InternalError();
        }
        catch (OutOfMemoryException)
        {
            // The GC's heap hard limit (75 % of the container's memory limit) can fire before the cgroup OOM killer does —
            // which one wins depends on the host. Either way the learner's program used up its memory budget; the user's
            // frames are gone by now, so their allocations are collectable and the block below can still be written.
            diagnostics.WriteLine("Out of memory (managed heap limit reached)");
            result = MemoryExceeded();
        }
#pragma warning disable CA1031 // Last line of defence: whatever happened, the worker must get exactly one result block.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            diagnostics.WriteLine("Runner failure: " + exception);
            result = InternalError();
        }
        finally
        {
            Console.SetOut(originalOut);
            Console.SetError(originalError);
        }

        WriteResult(stdout, nonce, result);
        return 0;
    }

    internal static SandboxRunResult InternalError() => new(Verdicts.InternalError, null, []);

    /// <summary>Same verdict the worker reports for a cgroup OOM kill (it adds the limit in MB, which only it knows).</summary>
    internal static SandboxRunResult MemoryExceeded() =>
        new(Verdicts.BudgetExceeded, "Out of memory: the program exceeded its memory limit.", []);

    /// <summary>The value after <c>--grader</c>, if present (the image's ENTRYPOINT sets it).</summary>
    public static string? GraderArgument(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        for (int i = 0; i < args.Count - 1; i++)
        {
            if (args[i] == "--grader")
            {
                return args[i + 1];
            }
        }

        return null;
    }

    private static SandboxRunResult Grade(Stream stdin, string? imageGrader)
    {
        SandboxRunRequest request = Read(stdin);
        if (imageGrader is not null && !string.Equals(request.Bundle.GraderKind, imageGrader, StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                $"This image grades '{imageGrader}' but the bundle is for '{request.Bundle.GraderKind}'.");
        }

        return request.Bundle.GraderKind switch
        {
            "algorithms" => AlgorithmsGrader.Grade(request),
            _ => throw new InvalidDataException($"This runner has no grader for '{request.Bundle.GraderKind}'.")
        };
    }

    private static SandboxRunRequest Read(Stream stdin)
    {
        using var buffer = new MemoryStream();
        byte[] chunk = new byte[81_920];
        int read;
        while ((read = stdin.Read(chunk, 0, chunk.Length)) > 0)
        {
            if (buffer.Length + read > MaxInputBytes)
            {
                throw new InvalidDataException($"Input is larger than {MaxInputBytes / (1024 * 1024)} MB.");
            }

            buffer.Write(chunk, 0, read);
        }

        SandboxRunRequest? request = JsonSerializer.Deserialize<SandboxRunRequest>(buffer.GetBuffer().AsSpan(0, (int)buffer.Length), WireJson);
        return request is { Bundle: not null, Code: not null }
            ? request
            : throw new InvalidDataException("Input is not a SandboxRunRequest.");
    }

    /// <summary>One write: begin marker, the JSON on a single line, end marker.</summary>
    private static void WriteResult(Stream stdout, string nonce, SandboxRunResult result)
    {
        string json = JsonSerializer.Serialize(result, WireJson);
        WriteLine(stdout, $"{RunnerProtocol.BeginPrefix}{nonce}\n{json}\n{RunnerProtocol.EndPrefix}{nonce}");
    }

    private static void WriteLine(Stream stdout, string text)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text + "\n");
        stdout.Write(bytes, 0, bytes.Length);
        stdout.Flush();
    }
}
