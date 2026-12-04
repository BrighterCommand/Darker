using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Paramore.Darker.Core.Tests.TestDoubles
{
    /// <summary>
    /// A stream handler whose ExecuteAsync is not an iterator: it checks its token before returning the stream, so a
    /// cancelled caller token throws OperationCanceledException before the first MoveNextAsync.
    /// </summary>
    internal sealed class EagerlyCancellationCheckingStreamHandler : IStreamQueryHandler<EagerlyCancellationCheckingStreamQuery, string>
    {
        public IQueryContext Context { get; set; } = null!;

        public IAsyncEnumerable<string> ExecuteAsync(EagerlyCancellationCheckingStreamQuery query, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Items();
        }

        private static async IAsyncEnumerable<string> Items()
        {
            await Task.CompletedTask;
            yield return "only";
        }
    }
}
