using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.Logging;

namespace Paramore.Darker.Extensions.Tests.Logging
{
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
