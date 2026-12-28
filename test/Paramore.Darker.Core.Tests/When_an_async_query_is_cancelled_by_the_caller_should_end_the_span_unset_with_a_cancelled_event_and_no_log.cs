using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Paramore.Darker.Core.Tests.Logging;
using Paramore.Darker.Core.Tests.TestDoubles;
using Paramore.Darker.Observability;
using Shouldly;

namespace Paramore.Darker.Core.Tests
{
    [ClassDataSource<LoggerCaptureFixture>(Shared = SharedType.PerAssembly)]
    [NotInParallel]
    public class AsyncCallerCancellationTracingTests
    {
        private readonly LoggerCaptureFixture _logs;

        public AsyncCallerCancellationTracingTests(LoggerCaptureFixture logs)
        {
            _logs = logs;
        }

        [Test]
        public async Task When_an_async_query_is_cancelled_by_the_caller_should_end_the_span_unset_with_a_cancelled_event_and_no_log()
        {
            // Arrange — the handler observes its token, and the caller's token is already cancelled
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
            asyncRegistry.Register<CancellationObservingAsyncQuery, Guid, CancellationObservingAsyncHandler>();
            var handlerFactory = new SimpleHandlerFactory(_ => new CancellationObservingAsyncHandler());
            var decoratorFactory = new SimpleHandlerDecoratorFactory(_ => throw new InvalidOperationException("should not be called"));
            var config = new HandlerConfiguration(
                new QueryHandlerRegistry(), handlerFactory, new InMemoryDecoratorRegistry(), decoratorFactory,
                asyncRegistry, handlerFactory, new InMemoryDecoratorRegistry(), decoratorFactory);
            var processor = new QueryProcessor(
                config, new InMemoryQueryContextFactory(),
                tracer: tracer, instrumentationOptions: InstrumentationOptions.QueryInformation);
            using var callerCancellation = new CancellationTokenSource();
            callerCancellation.Cancel();

            // Act
            // Caught directly: Should.ThrowAsync reports a cancelled task with a new exception, not the one the caller receives
            OperationCanceledException? thrown = null;
            try
            {
                await processor.ExecuteAsync(new CancellationObservingAsyncQuery(), cancellationToken: callerCancellation.Token);
            }
            catch (OperationCanceledException ex)
            {
                thrown = ex;
            }

            // Assert — a cancellation the caller asked for is not an error (ADR 0017 §6): the status stays unset, there is no
            // exception event or error.type, a cancelled event marks it, and the processor does not log it
            thrown.ShouldNotBeNull();
            var span = completed.ShouldHaveSingleItem();
            span.Status.ShouldBe(ActivityStatusCode.Unset);
            span.Events.ShouldNotContain(e => e.Name == "exception");
            span.GetTagItem(DarkerSemanticConventions.ErrorType).ShouldBeNull();
            span.Events.Where(e => e.Name == "paramore.darker.cancelled").ShouldHaveSingleItem();
            _logs.CapturedLogs.ShouldNotContain(e => ReferenceEquals(e.Exception, thrown));
        }
    }
}
