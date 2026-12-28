using System;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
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
    public class StreamLoggingCallerCancellationTests
    {
        private readonly LoggerCaptureFixture _logs;

        public StreamLoggingCallerCancellationTests(LoggerCaptureFixture logs)
        {
            _logs = logs;
        }

        [Test]
        public async Task When_a_logged_stream_is_cancelled_by_the_caller_should_log_that_it_was_cancelled_not_completed_or_faulted()
        {
            // Arrange — throwaway options so the serialize-lock never touches the shared default
            var original = QueryLoggingJsonOptions.Options;
            try
            {
                QueryLoggingJsonOptions.Options = new JsonSerializerOptions { ReferenceHandler = ReferenceHandler.IgnoreCycles };
                var streamRegistry = new StreamQueryHandlerRegistry();
                streamRegistry.Register<LoggedCancellationObservingStreamQuery, string, LoggedCancellationObservingStreamHandler>();
                var handlerFactory = new SimpleHandlerFactory(_ => new LoggedCancellationObservingStreamHandler());
                var decoratorFactory = new SimpleHandlerDecoratorFactory(
                    _ => new StreamQueryLoggingDecorator<IStreamQuery<string>, string>());
                var decoratorRegistry = new InMemoryDecoratorRegistry();
                var config = new HandlerConfiguration(
                    new QueryHandlerRegistry(), handlerFactory, decoratorRegistry, decoratorFactory,
                    new QueryHandlerRegistryAsync(), handlerFactory, decoratorRegistry, decoratorFactory,
                    streamRegistry);
                var processor = new QueryProcessor(config, new InMemoryQueryContextFactory());
                using var callerCancellation = new CancellationTokenSource();

                // Act — cancel after the first item, so the handler throws on the next MoveNextAsync
                OperationCanceledException? thrown = null;
                try
                {
                    await foreach (var _ in processor.ExecuteStream(new LoggedCancellationObservingStreamQuery(), cancellationToken: callerCancellation.Token))
                        callerCancellation.Cancel();
                }
                catch (OperationCanceledException ex)
                {
                    thrown = ex;
                }

                // Assert — a cancellation the caller asked for is not a fault (ADR 0019): the decorator logs that the
                // stream was cancelled, with its item count, at Information, and neither "completed" nor an error
                thrown.ShouldNotBeNull();
                var logs = _logs.CapturedLogs
                    .Where(e => e.StructuredArguments.Any(a => a.Key == "QueryName" && Equals(a.Value, nameof(LoggedCancellationObservingStreamQuery))))
                    .ToList();
                var cancelled = logs
                    .Where(e => e.MessageTemplate == "Stream execution of query {QueryName} cancelled after {ItemCount} items in {Elapsed}ms")
                    .ShouldHaveSingleItem();
                cancelled.LogLevel.ShouldBe(LogLevel.Information);
                cancelled.StructuredArguments.Single(a => a.Key == "ItemCount").Value.ShouldBe(1);
                // Every Darker log call passes a message template, so MessageTemplate is set.
                logs.ShouldNotContain(e => e.MessageTemplate!.Contains("completed"));
                logs.ShouldNotContain(e => e.LogLevel == LogLevel.Error);
            }
            finally
            {
                QueryLoggingJsonOptions.Options = original;
            }
        }
    }
}
