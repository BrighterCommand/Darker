using System;
using System.Threading;
using System.Threading.Tasks;

namespace Paramore.Darker.Core.Tests.TestDoubles
{
    /// <summary>An async handler that throws OperationCanceledException of its own accord, standing in for a timeout inside the handler.</summary>
    internal sealed class SelfCancellingAsyncHandler : QueryHandlerAsync<CancellationObservingAsyncQuery, Guid>
    {
        public override Task<Guid> ExecuteAsync(CancellationObservingAsyncQuery query, CancellationToken cancellationToken = default)
            => Task.FromException<Guid>(new OperationCanceledException("the handler's own operation timed out"));
    }
}
