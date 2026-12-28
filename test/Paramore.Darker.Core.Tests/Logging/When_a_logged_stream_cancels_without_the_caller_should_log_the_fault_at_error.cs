using System;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Paramore.Darker.Core.Tests.TestDoubles;
using Paramore.Darker.Logging;
using Paramore.Darker.Logging.Handlers;
using Shouldly;

namespace Paramore.Darker.Core.Tests.Logging
{
    [ClassDataSource<LoggerCaptureFixture>(Shared = SharedType.PerAssembly)]
    [NotInParallel]
    public class StreamLoggingNonCallerCancellationTests
    {
        private readonly LoggerCaptureFixture _logs;

        public StreamLoggingNonCallerCancellationTests(LoggerCaptureFixture logs)
        {
            _logs = logs;
        }

        [Test]
        public async Task When_a_logged_stream_cancels_without_the_caller_should_log_the_fault_at_error()
        {
            // Arrange — throwaway options so the serialize-lock never touches the shared default
            var original = QueryLoggingJsonOptions.Options;
            try
            {
                QueryLoggingJsonOptions.Options = new JsonSerializerOptions { ReferenceHandler = ReferenceHandler.IgnoreCycles };
                var streamRegistry = new StreamQueryHandlerRegistry();
                streamRegistry.Register<LoggedSelfCancellingStreamQuery, string, LoggedSelfCancellingStreamHandler>();
                var handlerFactory = new SimpleHandlerFactory(_ => new LoggedSelfCancellingStreamHandler());
                var decoratorFactory = new SimpleHandlerDecoratorFactory(
                    _ => new StreamQueryLoggingDecorator<IStreamQuery<string>, string>());
                var decoratorRegistry = new InMemoryDecoratorRegistry();
                var config = new HandlerConfiguration(
                    new QueryHandlerRegistry(), handlerFactory, decoratorRegistry, decoratorFactory,
                    new QueryHandlerRegistryAsync(), handlerFactory, decoratorRegistry, decoratorFactory,
                    streamRegistry);
                var processor = new QueryProcessor(config, new InMemoryQueryContextFactory());

                // Act — the handler throws OperationCanceledException itself; the caller's token is not cancelled
                OperationCanceledException? thrown = null;
                try
                {
                    await foreach (var _ in processor.ExecuteStream(new LoggedSelfCancellingStreamQuery(), cancellationToken: TestContext.Current!.Execution.CancellationToken)) { }
                }
                catch (OperationCanceledException ex)
                {
                    thrown = ex;
                }

                // Assert — only a cancellation the caller asked for is exempt (ADR 0019); any other is a fault, logged at Error
                thrown.ShouldNotBeNull();
                var fault = _logs.CapturedLogs
                    .Where(e => e.StructuredArguments.Any(a => a.Key == "QueryName" && Equals(a.Value, nameof(LoggedSelfCancellingStreamQuery))))
                    .Where(e => e.LogLevel == LogLevel.Error)
                    .ShouldHaveSingleItem();
                fault.Exception.ShouldBeOfType<OperationCanceledException>();
                fault.Exception.Message.ShouldBe(LoggedSelfCancellingStreamHandler.ExceptionMessage);
            }
            finally
            {
                QueryLoggingJsonOptions.Options = original;
            }
        }
    }
}
