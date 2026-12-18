using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace Worker.IntegrationTests;

/// <summary>
/// Keeps what the code under test logged, so an assertion can print it: a failed sandbox run then shows the worker's own
/// explanation (exit code, stderr, "output rejected (…)") instead of just the verdict.
/// </summary>
internal sealed class CapturingLogger<T> : ILogger<T>
{
    private readonly ConcurrentQueue<string> _lines = new();

    public string Text => string.Join(Environment.NewLine, _lines);

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        ArgumentNullException.ThrowIfNull(formatter);
        _lines.Enqueue($"{logLevel}: {formatter(state, exception)}{(exception is null ? string.Empty : $" ({exception.GetType().Name}: {exception.Message})")}");
    }
}
