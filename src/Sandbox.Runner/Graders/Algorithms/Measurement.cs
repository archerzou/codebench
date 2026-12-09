using System.Diagnostics;
using System.Reflection;
using CodeBench.Sandbox.Runner.Compilation;
using CodeBench.Sandbox.Runner.Tests;

namespace CodeBench.Sandbox.Runner.Graders.Algorithms;

/// <summary>
/// One test's run (2.7.6, guide 03): a warm-up invocation (JIT, tiered compilation) whose return value is the one
/// checked, then <see cref="Runs"/> measured invocations — GC settled before each, a fresh target and fresh arguments
/// built <b>outside</b> the measured window — reporting the median time and the median bytes allocated on this thread.
/// Everything runs on the calling thread, so <see cref="GC.GetAllocatedBytesForCurrentThread"/> is meaningful.
/// </summary>
internal sealed record Measurement(object? ReturnValue, Exception? Exception, long ElapsedMicros, long AllocatedBytes)
{
    internal const int Runs = 7;

    public static Measurement Of(SolutionMethod method, ArgumentBinder binder)
    {
        ArgumentNullException.ThrowIfNull(method);
        ArgumentNullException.ThrowIfNull(binder);

        object? result;
        try
        {
            result = Invoke(method, method.NewTarget(), binder.Bind());   // warm-up, and the value that's checked
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return new Measurement(null, Unwrap(exception), 0, 0);
        }

        long[] ticks = new long[Runs];
        long[] bytes = new long[Runs];
        for (int run = 0; run < Runs; run++)
        {
            object? target = method.NewTarget();
            object?[] arguments = binder.Bind();

#pragma warning disable S1215 // Deliberate (guide 03): settle the GC so a run isn't charged for earlier garbage.
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
#pragma warning restore S1215

            long before = GC.GetAllocatedBytesForCurrentThread();
            long started = Stopwatch.GetTimestamp();
            try
            {
                Invoke(method, target, arguments);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                return new Measurement(null, Unwrap(exception), 0, 0);   // flaky: threw on a later run
            }

            ticks[run] = Stopwatch.GetElapsedTime(started).Ticks;
            bytes[run] = GC.GetAllocatedBytesForCurrentThread() - before;
        }

        Array.Sort(ticks);
        Array.Sort(bytes);
        return new Measurement(result, null, ticks[Runs / 2] / TimeSpan.TicksPerMicrosecond, bytes[Runs / 2]);
    }

    /// <summary>Just the return value (the reference solution computing an expectation; nothing measured).</summary>
    public static object? Once(SolutionMethod method, ArgumentBinder binder)
    {
        ArgumentNullException.ThrowIfNull(method);
        ArgumentNullException.ThrowIfNull(binder);

        try
        {
            return Invoke(method, method.NewTarget(), binder.Bind());
        }
        catch (TargetInvocationException exception) when (exception.InnerException is not null)
        {
            throw exception.InnerException;
        }
    }

    private static object? Invoke(SolutionMethod method, object? target, object?[] arguments) =>
        method.Invoker.Invoke(target, arguments.AsSpan());

    private static Exception Unwrap(Exception exception) =>
        exception is TargetInvocationException { InnerException: { } inner } ? inner : exception;
}
