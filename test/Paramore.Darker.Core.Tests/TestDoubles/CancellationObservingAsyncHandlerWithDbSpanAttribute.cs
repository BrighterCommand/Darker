using System.Threading;
using System.Threading.Tasks;
using Paramore.Darker.Observability;
using Paramore.Darker.Observability.Attributes;

namespace Paramore.Darker.Core.Tests.TestDoubles
{
    /// <summary>An async handler whose <c>[QueryDbSpanAttributeAsync]</c>-wrapped work observes its token, standing in for a database call the caller cancels.</summary>
    internal sealed class CancellationObservingAsyncHandlerWithDbSpanAttribute : QueryHandlerAsync<AsyncTestQuery, AsyncTestQuery.Result>
    {
        [QueryDbSpanAttributeAsync(step: 1, DbSystem.PostgreSql, "orders", "order", "select")]
        public override Task<AsyncTestQuery.Result> ExecuteAsync(AsyncTestQuery query,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(new AsyncTestQuery.Result { Value = query.Id });
        }
    }
}
