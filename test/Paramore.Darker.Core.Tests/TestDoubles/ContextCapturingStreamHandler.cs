using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace Paramore.Darker.Core.Tests.TestDoubles
{
    /// <summary>A stream handler that captures the context it runs with and yields one item.</summary>
    internal sealed class ContextCapturingStreamHandler : StreamQueryHandler<ContextCapturingStreamQuery, string>
    {
        public IQueryContext CapturedContext { get; private set; } = null!;

        public override async IAsyncEnumerable<string> ExecuteAsync(
            ContextCapturingStreamQuery query,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            CapturedContext = Context;
            await Task.CompletedTask;
            yield return "only";
        }
    }
}
