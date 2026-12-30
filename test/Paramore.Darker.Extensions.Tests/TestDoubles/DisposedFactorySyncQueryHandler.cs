namespace Paramore.Darker.Extensions.Tests.TestDoubles
{
    public sealed class DisposedFactorySyncQueryHandler
        : QueryHandler<DisposedFactoryQuery<DisposedFactorySyncTag>, DisposedFactoryResult<DisposedFactorySyncTag>>
    {
        public const string RESULT = "sync-result";

        public override DisposedFactoryResult<DisposedFactorySyncTag> Execute(DisposedFactoryQuery<DisposedFactorySyncTag> query)
            => new(RESULT);
    }
}
