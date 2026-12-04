using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Paramore.Darker.Logging.Attributes;

namespace Paramore.Darker.Core.Tests.TestDoubles
{
    /// <summary>
    /// A stream handler with <see cref="StreamQueryLoggingAttribute"/> that checks its token before each item, so a
    /// caller cancellation mid-stream throws OperationCanceledException through the logging decorator.
    /// </summary>
    internal sealed class LoggedCancellationObservingStreamHandler : IStreamQueryHandler<LoggedCancellationObservingStreamQuery, string>
    {
        public IQueryContext Context { get; set; } = null!;

        [StreamQueryLogging(1)]
        public async IAsyncEnumerable<string> ExecuteAsync(
            LoggedCancellationObservingStreamQuery query,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            foreach (var item in new[] { "first", "second", "third" })
            {
                cancellationToken.ThrowIfCancellationRequested();
                await Task.CompletedTask;
                yield return item;
            }
        }
    }
}
