using System;
using System.Collections.Concurrent;
using System.Linq;
using Microsoft.Extensions.Logging;

namespace Serilog.Ui.Web.Tests.RazorUi;

/// <summary>
/// Records the errors of the fragments.
/// </summary>
internal sealed class CapturingLoggerProvider : ILoggerProvider
{
    private readonly ConcurrentQueue<(string Category, LogLevel Level, Exception? Exception)> _entries = new();

    public Exception?[] FragmentErrors => _entries
        .Where(e => e.Level >= LogLevel.Error && e.Category.EndsWith(".SerilogUiFragments", StringComparison.Ordinal))
        .Select(e => e.Exception)
        .ToArray();

    public Microsoft.Extensions.Logging.ILogger CreateLogger(string categoryName) => new Logger(categoryName, _entries);

    public void Dispose()
    {
    }

    private sealed class Logger(string category, ConcurrentQueue<(string, LogLevel, Exception?)> entries) : Microsoft.Extensions.Logging.ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => entries.Enqueue((category, logLevel, exception));
    }
}
