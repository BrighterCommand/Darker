using System;
using System.Threading;
using System.Threading.Tasks;
using Paramore.Darker.Core.Tests.TestDoubles;
using Shouldly;
using Xunit;

namespace Paramore.Darker.Core.Tests
{
    public class AsyncCallerCancellationTokenContextTests
    {
        [Fact]
        public async Task When_executing_an_async_query_should_put_the_callers_token_on_the_context()
        {
            // Arrange — the handler captures the context it runs with
            var handler = new AsyncContextCapturingHandler();
            var asyncRegistry = new QueryHandlerRegistryAsync();
            asyncRegistry.Register<AsyncTestQuery, AsyncTestQuery.Result, AsyncContextCapturingHandler>();
            var handlerFactory = new SimpleHandlerFactory(_ => handler);
            var decoratorFactory = new SimpleHandlerDecoratorFactory(_ => throw new InvalidOperationException("should not be called"));
            var config = new HandlerConfiguration(
                new QueryHandlerRegistry(), handlerFactory, new InMemoryDecoratorRegistry(), decoratorFactory,
                asyncRegistry, handlerFactory, new InMemoryDecoratorRegistry(), decoratorFactory);
            var processor = new QueryProcessor(config, new InMemoryQueryContextFactory());
            using var callerCancellation = new CancellationTokenSource();

            // Act
            await processor.ExecuteAsync(new AsyncTestQuery(Guid.NewGuid()), cancellationToken: callerCancellation.Token);

            // Assert — decorators read the caller's token from the context (ADR 0017 §5), not the token passed to them
            handler.CapturedContext.CallerCancellationToken.ShouldBe(callerCancellation.Token);
        }
    }
}
