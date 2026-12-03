using System;
using System.Threading;
using System.Threading.Tasks;
using Paramore.Darker.Core.Tests.TestDoubles;
using Shouldly;
using Xunit;

namespace Paramore.Darker.Core.Tests
{
    public class StreamCallerCancellationTokenContextTests
    {
        [Fact]
        public async Task When_executing_a_stream_should_put_the_callers_token_on_the_context()
        {
            // Arrange — the handler captures the context it runs with
            var handler = new ContextCapturingStreamHandler();
            var streamRegistry = new StreamQueryHandlerRegistry();
            streamRegistry.Register<ContextCapturingStreamQuery, string, ContextCapturingStreamHandler>();
            var handlerFactory = new SimpleHandlerFactory(_ => handler);
            var decoratorFactory = new SimpleHandlerDecoratorFactory(_ => throw new InvalidOperationException("should not be called"));
            var config = new HandlerConfiguration(
                new QueryHandlerRegistry(), handlerFactory, new InMemoryDecoratorRegistry(), decoratorFactory,
                new QueryHandlerRegistryAsync(), handlerFactory, new InMemoryDecoratorRegistry(), decoratorFactory,
                streamRegistry);
            var processor = new QueryProcessor(config, new InMemoryQueryContextFactory());
            using var callerCancellation = new CancellationTokenSource();

            // Act
            await foreach (var _ in processor.ExecuteStream(new ContextCapturingStreamQuery(), cancellationToken: callerCancellation.Token)) { }

            // Assert — decorators read the caller's token from the context (ADR 0017 §5), not the token passed to them
            handler.CapturedContext.CallerCancellationToken.ShouldBe(callerCancellation.Token);
        }
    }
}
