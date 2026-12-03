using System.Threading;
using System.Threading.Tasks;
using Paramore.Darker.Observability;
using Paramore.Darker.Observability.Attributes;

namespace Paramore.Darker.Core.Tests.TestDoubles
{
    /// <summary>
    /// An async handler whose <c>[QueryDbSpanAttributeAsync]</c>-wrapped work observes its token, with an outer step that
    /// passes in its own cancelled token, as a policy timeout would.
    /// </summary>
    internal sealed class CancellationObservingAsyncHandlerWithDbSpanBehindOwnToken : QueryHandlerAsync<AsyncTestQuery, AsyncTestQuery.Result>
    {
        [OwnCancelledTokenAsync(step: 1)]
        [QueryDbSpanAttributeAsync(step: 2, DbSystem.PostgreSql, "orders", "order", "select")]
        public override Task<AsyncTestQuery.Result> ExecuteAsync(AsyncTestQuery query,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(new AsyncTestQuery.Result { Value = query.Id });
        }
    }
}
