using System;
using System.Threading.Tasks;
using Paramore.Darker.Core.Tests.TestDoubles;
using Shouldly;
using Xunit;

namespace Paramore.Darker.Core.Tests
{
    public class StreamEagerFaultUnwrappingTests
    {
        [Fact]
        public async Task When_a_stream_handler_throws_before_returning_the_stream_should_surface_the_original_exception()
        {
            // Arrange — EagerlyFaultingStreamHandler is not an iterator: ExecuteAsync throws ArgumentException before returning
            var streamRegistry = new StreamQueryHandlerRegistry();
            streamRegistry.Register<EagerlyFaultingStreamQuery, string, EagerlyFaultingStreamHandler>();
            var handlerFactory = new SimpleHandlerFactory(_ => new EagerlyFaultingStreamHandler());
            var decoratorFactory = new SimpleHandlerDecoratorFactory(_ => throw new InvalidOperationException("should not be called"));
            var config = new HandlerConfiguration(
                new QueryHandlerRegistry(), handlerFactory, new InMemoryDecoratorRegistry(), decoratorFactory,
                new QueryHandlerRegistryAsync(), handlerFactory, new InMemoryDecoratorRegistry(), decoratorFactory,
                streamRegistry);
            var processor = new QueryProcessor(config, new InMemoryQueryContextFactory());

            // Act
            Exception? thrown = null;
            try
            {
                await foreach (var _ in processor.ExecuteStream(new EagerlyFaultingStreamQuery(), cancellationToken: TestContext.Current.CancellationToken)) { }
            }
            catch (Exception ex)
            {
                thrown = ex;
            }

            // Assert — the consumer receives the handler's own exception, not the reflective TargetInvocationException, as sync and async do
            thrown.ShouldBeOfType<ArgumentException>();
            thrown.Message.ShouldBe(EagerlyFaultingStreamHandler.ExceptionMessage);

            // Assert — the original stack trace is preserved, so it still points at the handler
            // A thrown exception always carries a stack trace.
            thrown.StackTrace!.ShouldContain(nameof(EagerlyFaultingStreamHandler));
        }
    }
}
