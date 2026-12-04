using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Paramore.Darker.Logging;

namespace Paramore.Darker
{
    public abstract class QueryHandlerAsync<TQuery, TResult> : IQueryHandlerAsync<TQuery, TResult>, IAmAFallbackTargetAsync<TResult>
        where TQuery : IQuery<TResult>
    {
        private static readonly ILogger _logger = ApplicationLogging.CreateLogger<QueryHandlerAsync<TQuery, TResult>>();

        public IQueryContext Context { get; set; } = null!;

        public abstract Task<TResult> ExecuteAsync(TQuery query, CancellationToken cancellationToken = default(CancellationToken));

        public virtual Task<TResult> FallbackAsync(TQuery query, CancellationToken cancellationToken = default(CancellationToken))
        {
            _logger.LogInformation("Executing the default fallback implementation, returning default(TResult)");
            return Task.FromResult(default(TResult)!);
        }

        Task<TResult> IAmAFallbackTargetAsync<TResult>.FallbackAsync(IQuery<TResult> query, CancellationToken cancellationToken)
            => FallbackAsync((TQuery)query, cancellationToken);
    }
}