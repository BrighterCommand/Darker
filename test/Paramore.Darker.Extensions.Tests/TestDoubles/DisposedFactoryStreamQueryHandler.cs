using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace Paramore.Darker.Extensions.Tests.TestDoubles
{
    public sealed class DisposedFactoryStreamQueryHandler
        : StreamQueryHandler<DisposedFactoryStreamQuery<DisposedFactoryStreamTag>, DisposedFactoryResult<DisposedFactoryStreamTag>>
    {
        public const string ITEM = "stream-item";

        public override async IAsyncEnumerable<DisposedFactoryResult<DisposedFactoryStreamTag>> ExecuteAsync(
            DisposedFactoryStreamQuery<DisposedFactoryStreamTag> query, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.Yield();
            yield return new DisposedFactoryResult<DisposedFactoryStreamTag>(ITEM);
        }
    }
}
