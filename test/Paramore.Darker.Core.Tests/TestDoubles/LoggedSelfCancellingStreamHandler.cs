using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Paramore.Darker.Logging.Attributes;

namespace Paramore.Darker.Core.Tests.TestDoubles
{
    /// <summary>
    /// A stream handler with <see cref="StreamQueryLoggingAttribute"/> that yields one item, then throws
    /// OperationCanceledException of its own accord, standing in for a timeout inside the handler.
    /// </summary>
    internal sealed class LoggedSelfCancellingStreamHandler : IStreamQueryHandler<LoggedSelfCancellingStreamQuery, string>
    {
        public const string ExceptionMessage = "the handler's own operation timed out";

        public IQueryContext Context { get; set; } = null!;

        [StreamQueryLogging(1)]
        public async IAsyncEnumerable<string> ExecuteAsync(
            LoggedSelfCancellingStreamQuery query,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask;
            yield return "first";
            throw new OperationCanceledException(ExceptionMessage);
        }
    }
}
