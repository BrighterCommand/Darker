using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Paramore.Darker.Core.Tests.Logging;
using Paramore.Darker.Core.Tests.TestDoubles;
using Paramore.Darker.Observability;
using Shouldly;

namespace Paramore.Darker.Core.Tests
{
    [ClassDataSource<LoggerCaptureFixture>(Shared = SharedType.PerAssembly)]
    [NotInParallel]
    public class AsyncNonCallerCancellationTracingTests
    {
        private readonly LoggerCaptureFixture _logs;

        public AsyncNonCallerCancellationTracingTests(LoggerCaptureFixture logs)
        {
            _logs = logs;
        }

        [Test]
        public async Task When_an_async_handler_cancels_without_the_caller_should_record_the_error_on_the_span_and_log_it()
        {
            // Arrange — the handler throws OperationCanceledException itself; the caller's token is not cancelled
            var completed = new List<Activity>();
            using var listener = new ActivityListener
            {
                ShouldListenTo = s => s.Name == DarkerSemanticConventions.SourceName,
                Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
                SampleUsingParentId = (ref ActivityCreationOptions<string> _) => ActivitySamplingResult.AllData,
                ActivityStopped = a => completed.Add(a),
            };
            ActivitySource.AddActivityListener(listener);
            using var tracer = new DarkerTracer();
            var asyncRegistry = new QueryHandlerRegistryAsync();
            asyncRegistry.Register<CancellationObservingAsyncQuery, Guid, SelfCancellingAsyncHandler>();
            var handlerFactory = new SimpleHandlerFactory(_ => new SelfCancellingAsyncHandler());
            var decoratorFactory = new SimpleHandlerDecoratorFactory(_ => throw new InvalidOperationException("should not be called"));
            var config = new HandlerConfiguration(
                new QueryHandlerRegistry(), handlerFactory, new InMemoryDecoratorRegistry(), decoratorFactory,
                asyncRegistry, handlerFactory, new InMemoryDecoratorRegistry(), decoratorFactory);
            var processor = new QueryProcessor(
                config, new InMemoryQueryContextFactory(),
                tracer: tracer, instrumentationOptions: InstrumentationOptions.QueryInformation);

            // Act
            // Caught directly: Should.ThrowAsync reports a cancelled task with a new exception, not the one the caller receives
            OperationCanceledException? thrown = null;
            try
            {
                await processor.ExecuteAsync(new CancellationObservingAsyncQuery(), cancellationToken: TestContext.Current!.Execution.CancellationToken);
            }
            catch (OperationCanceledException ex)
            {
                thrown = ex;
            }

            // Assert — only a cancellation the caller asked for is exempt (ADR 0017 §6); any other is a failure, recorded
            // on the span and logged like any other exception
            thrown.ShouldNotBeNull();
            var span = completed.ShouldHaveSingleItem();
            span.Status.ShouldBe(ActivityStatusCode.Error);
            span.Events.Where(e => e.Name == "exception").ShouldHaveSingleItem();
            span.GetTagItem(DarkerSemanticConventions.ErrorType).ShouldBe(nameof(OperationCanceledException));
            span.Events.ShouldNotContain(e => e.Name == "paramore.darker.cancelled");
            _logs.CapturedLogs
                .Count(e => e.LogLevel == LogLevel.Information && ReferenceEquals(e.Exception, thrown))
                .ShouldBe(1);
        }
    }
}
