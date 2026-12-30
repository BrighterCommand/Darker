using System.Threading;
using System.Threading.Tasks;

namespace Paramore.Darker.Extensions.Tests.TestDoubles
{
    public sealed class DisposedFactoryAsyncQueryHandler
        : QueryHandlerAsync<DisposedFactoryQuery<DisposedFactoryAsyncTag>, DisposedFactoryResult<DisposedFactoryAsyncTag>>
    {
        public const string RESULT = "async-result";

        public override Task<DisposedFactoryResult<DisposedFactoryAsyncTag>> ExecuteAsync(
            DisposedFactoryQuery<DisposedFactoryAsyncTag> query, CancellationToken cancellationToken = default)
            => Task.FromResult(new DisposedFactoryResult<DisposedFactoryAsyncTag>(RESULT));
    }
}
