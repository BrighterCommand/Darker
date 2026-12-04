using System.Collections.Generic;
using System.Threading;

namespace Paramore.Darker.Core.Tests.TestDoubles
{
    /// <summary>Returns a stream whose enumerator checks the caller's token when it is disposed.</summary>
    internal sealed class CancellationCheckingOnDisposeStreamHandler : IStreamQueryHandler<CancellationCheckingOnDisposeStreamQuery, string>
    {
        public IQueryContext Context { get; set; } = null!;

        public IAsyncEnumerable<string> ExecuteAsync(CancellationCheckingOnDisposeStreamQuery query, CancellationToken cancellationToken = default)
            => new CancellationCheckingOnDisposeAsyncEnumerable();
    }
}
