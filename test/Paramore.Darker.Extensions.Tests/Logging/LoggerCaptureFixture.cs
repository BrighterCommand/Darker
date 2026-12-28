using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.Logging;
using Paramore.Darker.Extensions.Tests.Logging;
using Paramore.Darker.Logging;
using Xunit;

// Assembly-scoped capture. The fixture attaches one CapturingLoggerProvider to Initializer.Factory, the
// factory that Initializer pins as ApplicationLogging.LoggerFactory at module load. The fixture neither
// reads nor writes the global, so it cannot race with a test that re-points it.
[assembly: AssemblyFixture(typeof(LoggerCaptureFixture))]

namespace Paramore.Darker.Extensions.Tests.Logging
{
    /// <summary>
    /// Assembly-scoped fixture that attaches one capturing provider to <c>Initializer.Factory</c>, so every
    /// <see cref="ILogger"/> entry from a logger bound to that factory lands in an in-memory buffer. It no
    /// longer reads or writes <see cref="ApplicationLogging.LoggerFactory"/>.
    /// <para>
    /// The buffer holds entries from every logger bound to the shared factory, so callers filter. The
    /// factory passes Trace and above, so the buffer includes Debug entries.
    /// </para>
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
