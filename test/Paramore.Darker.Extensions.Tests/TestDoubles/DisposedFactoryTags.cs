namespace Paramore.Darker.Extensions.Tests.TestDoubles
{
    // The tags stay: each test needs a closed PipelineBuilder<TResult> that nothing else in the process has
    // initialised, so that its static logger first binds after the factory is disposed. One tag per execution
    // path, because the sync, async and stream paths each close their own types. Do not pre-bind these in
    // Initializer, or the tests pass without checking anything.
    public sealed class DisposedFactorySyncTag { }

    public sealed class DisposedFactoryAsyncTag { }

    public sealed class DisposedFactoryStreamTag { }
}
