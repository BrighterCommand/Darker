using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.Logging;
using Paramore.Darker.Core.Tests.Logging;
using Paramore.Darker.Logging;
using Xunit;

// The Initializer pins ApplicationLogging.LoggerFactory to Initializer.Factory at module load. This
// fixture attaches one capturing provider to that shared factory; it no longer reads or writes the
// global. xunit.v3 3.2.2 exposes assembly-wide setup through the AssemblyFixtureAttribute rather than
// the IAssemblyFixture<T> marker the spec assumed.
[assembly: AssemblyFixture(typeof(LoggerCaptureFixture))]

namespace Paramore.Darker.Core.Tests.Logging
{
    /// <summary>
    /// Assembly-scoped fixture that attaches one <see cref="CapturingLoggerProvider"/> to
    /// <see cref="Initializer.Factory"/>, so tests can assert on the query logging decorator's output.
    /// It does not read or write <see cref="ApplicationLogging.LoggerFactory"/>. The buffer holds entries
    /// from every logger bound to the shared factory, so callers filter. The factory passes Trace and
    /// above, so the buffer includes Debug entries.
    /// </summary>
    public sealed class LoggerCaptureFixture
    {
        private readonly CapturingLoggerProvider _provider;

        public LoggerCaptureFixture()
        {
            _provider = new CapturingLoggerProvider();
            Initializer.Factory.AddProvider(_provider);
        }

        /// <summary>A snapshot of the log entries captured so far.</summary>
        public IReadOnlyList<CapturedLogEntry> CapturedLogs => _provider.Snapshot();

        /// <summary>Clears the captured buffer so a single test asserts in isolation.</summary>
        public void Clear() => _provider.Clear();
    }

    /// <summary>An <see cref="ILoggerProvider"/> whose loggers record entries into a shared buffer.</summary>
    public sealed class CapturingLoggerProvider : ILoggerProvider
    {
        private readonly List<CapturedLogEntry> _entries = new List<CapturedLogEntry>();
        private readonly object _gate = new object();

        public ILogger CreateLogger(string categoryName) => new CapturingLogger(this);

        public void Record(CapturedLogEntry entry)
        {
            lock (_gate)
            {
                _entries.Add(entry);
            }
        }

        public IReadOnlyList<CapturedLogEntry> Snapshot()
        {
            lock (_gate)
            {
                return _entries.ToArray();
            }
        }

        public void Clear()
        {
            lock (_gate)
            {
                _entries.Clear();
            }
        }

        public void Dispose()
        {
        }
    }

    /// <summary>An <see cref="ILogger"/> that records each log call as a <see cref="CapturedLogEntry"/>.</summary>
    public sealed class CapturingLogger : ILogger
    {
        private readonly CapturingLoggerProvider _provider;

        public CapturingLogger(CapturingLoggerProvider provider) => _provider = provider;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => NullScope.Instance;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            var arguments = state as IReadOnlyList<KeyValuePair<string, object>>;

            string? messageTemplate = null;
            if (arguments != null)
            {
                foreach (var argument in arguments)
                {
                    if (argument.Key == "{OriginalFormat}")
                    {
                        messageTemplate = argument.Value as string;
                        break;
                    }
                }
            }

            var rendered = formatter != null ? formatter(state, exception) : state?.ToString();
            var copiedArguments = arguments?.ToArray() ?? Array.Empty<KeyValuePair<string, object>>();

            // ILogger's contract makes formatter non-null, so rendered is never null.
            _provider.Record(new CapturedLogEntry(logLevel, messageTemplate, rendered!, copiedArguments, exception));
        }

        private sealed class NullScope : IDisposable
        {
            public static readonly NullScope Instance = new NullScope();

            public void Dispose()
            {
            }
        }
    }

    /// <summary>A single captured log entry, retaining both the message template and the structured arguments.</summary>
    public sealed record CapturedLogEntry(
        LogLevel LogLevel,
        string? MessageTemplate,
        string RenderedMessage,
        IReadOnlyList<KeyValuePair<string, object>> StructuredArguments,
        Exception? Exception);
}
