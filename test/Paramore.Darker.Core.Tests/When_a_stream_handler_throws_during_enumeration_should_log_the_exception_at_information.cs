using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Paramore.Darker.Core.Tests.Logging;
using Paramore.Darker.Core.Tests.TestDoubles;
using Shouldly;

namespace Paramore.Darker.Core.Tests
{
    [ClassDataSource<LoggerCaptureFixture>(Shared = SharedType.PerAssembly)]
    public class StreamEnumerationFaultLoggingTests
    {
        private readonly LoggerCaptureFixture _logs;

        public StreamEnumerationFaultLoggingTests(LoggerCaptureFixture logs)
        {
            _logs = logs;
        }

        [Test]
        public async Task When_a_stream_handler_throws_during_enumeration_should_log_the_exception_at_information()
        {
            // Arrange — FaultingStreamHandler yields two items, then throws InvalidOperationException
            var streamRegistry = new StreamQueryHandlerRegistry();
            streamRegistry.Register<FaultingStreamQuery, string, FaultingStreamHandler>();
            var handlerFactory = new SimpleHandlerFactory(_ => new FaultingStreamHandler());
            var decoratorFactory = new SimpleHandlerDecoratorFactory(_ => throw new InvalidOperationException("should not be called"));
            var config = new HandlerConfiguration(
                new QueryHandlerRegistry(), handlerFactory, new InMemoryDecoratorRegistry(), decoratorFactory,
                new QueryHandlerRegistryAsync(), handlerFactory, new InMemoryDecoratorRegistry(), decoratorFactory,
                streamRegistry);
            var processor = new QueryProcessor(config, new InMemoryQueryContextFactory());

            // Act
            var thrown = await Should.ThrowAsync<InvalidOperationException>(async () =>
            {
                await foreach (var _ in processor.ExecuteStream(new FaultingStreamQuery(), cancellationToken: TestContext.Current!.Execution.CancellationToken)) { }
            });

            // Assert — the processor logs the exception the consumer received once at Information, as sync and async do
            _logs.CapturedLogs
                .Count(e => e.LogLevel == LogLevel.Information && ReferenceEquals(e.Exception, thrown))
                .ShouldBe(1);
        }
    }
}
