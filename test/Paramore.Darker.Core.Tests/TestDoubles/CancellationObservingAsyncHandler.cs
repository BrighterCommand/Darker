using System;
using System.Threading;
using System.Threading.Tasks;

namespace Paramore.Darker.Core.Tests.TestDoubles
{
    /// <summary>An async handler that observes the token it is given, so a cancelled caller token throws OperationCanceledException.</summary>
    internal sealed class CancellationObservingAsyncHandler : QueryHandlerAsync<CancellationObservingAsyncQuery, Guid>
    {
        public override Task<Guid> ExecuteAsync(CancellationObservingAsyncQuery query, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(Guid.NewGuid());
        }
    }
}
