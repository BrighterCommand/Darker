using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.Logging;
using Paramore.Darker.Logging;

// Assembly-scoped capture. The fixture attaches one CapturingLoggerProvider to Initializer.Factory, the
// factory that Initializer pins as ApplicationLogging.LoggerFactory at module load. The fixture neither
// reads nor writes the global, so it cannot race with a test that re-points it.
// Take it with [ClassDataSource<LoggerCaptureFixture>(Shared = SharedType.PerAssembly)], so that only one
// provider is ever attached.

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
}
