using System.Diagnostics;
using System.Reflection;
using CodeBench.Sandbox.Runner.Compilation;
using CodeBench.Sandbox.Runner.TestCases;

namespace CodeBench.Sandbox.Runner.Graders.Algorithms;

/// <summary>
/// One test's run (2.7.6, guide 03) — lazy results are materialised inside every invocation (<see cref="Materialize"/>): a warm-up invocation (JIT, tiered compilation) whose return value is the one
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

    /// <summary>Invokes and materialises a lazy result, so deferred work runs (and is timed, and throws) inside the window.</summary>
    private static object? Invoke(SolutionMethod method, object? target, object?[] arguments) =>
        Materialize(method.Invoker.Invoke(target, arguments.AsSpan()), depth: 0);

    /// <summary>
    /// A <c>yield</c>/LINQ result is only an iterator until enumerated: without this its work would run later, during
    /// serialisation — untimed, and with its exceptions blamed on the grader. Lazy sequences (at any nesting depth) become
    /// lists; arrays, lists, strings and scalars are returned as they are (no extra allocation for normal answers).
    /// </summary>
    internal static object? Materialize(object? value, int depth)
    {
        if (depth > 16 || value is null or string)
        {
            return value;
        }

        if (value is System.Collections.ICollection collection)
        {
            bool hasLazyItem = false;
            foreach (object? item in collection)
            {
                if (IsLazy(item))
                {
                    hasLazyItem = true;
                    break;
                }
            }

            return hasLazyItem ? Enumerate(collection, depth) : value;
        }

        return value is System.Collections.IEnumerable lazy ? Enumerate(lazy, depth) : value;
    }

    private static bool IsLazy(object? value) =>
        value is System.Collections.IEnumerable and not string and not System.Collections.ICollection;

    private static List<object?> Enumerate(System.Collections.IEnumerable sequence, int depth)
    {
        var items = new List<object?>();
        foreach (object? item in sequence)
        {
            items.Add(Materialize(item, depth + 1));
        }

        return items;
    }

    private static Exception Unwrap(Exception exception) =>
        exception is TargetInvocationException { InnerException: { } inner } ? inner : exception;
}
