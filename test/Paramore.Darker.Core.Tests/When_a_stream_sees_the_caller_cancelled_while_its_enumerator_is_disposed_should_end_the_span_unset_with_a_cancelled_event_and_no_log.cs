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
    public class StreamDisposeCallerCancellationTracingTests
    {
        private readonly LoggerCaptureFixture _logs;

        public StreamDisposeCallerCancellationTracingTests(LoggerCaptureFixture logs)
        {
            _logs = logs;
        }

        [Test]
        public async Task When_a_stream_sees_the_caller_cancelled_while_its_enumerator_is_disposed_should_end_the_span_unset_with_a_cancelled_event_and_no_log()
        {
            // Arrange — the stream's enumerator checks the caller's token only when it is disposed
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
            var streamRegistry = new StreamQueryHandlerRegistry();
            streamRegistry.Register<CancellationCheckingOnDisposeStreamQuery, string, CancellationCheckingOnDisposeStreamHandler>();
            var handlerFactory = new SimpleHandlerFactory(_ => new CancellationCheckingOnDisposeStreamHandler());
            var decoratorFactory = new SimpleHandlerDecoratorFactory(_ => throw new InvalidOperationException("should not be called"));
            var config = new HandlerConfiguration(
                new QueryHandlerRegistry(), handlerFactory, new InMemoryDecoratorRegistry(), decoratorFactory,
                new QueryHandlerRegistryAsync(), handlerFactory, new InMemoryDecoratorRegistry(), decoratorFactory,
                streamRegistry);
            var processor = new QueryProcessor(
                config,
                new InMemoryQueryContextFactory(),
                tracer: tracer,
                instrumentationOptions: InstrumentationOptions.QueryInformation);
            using var callerCancellation = new CancellationTokenSource();

            // Act — cancel on the first item and stop, so the cancellation surfaces as the enumerator is disposed;
            // caught directly: Should.ThrowAsync reports a cancelled task with a new exception, not the one the caller receives
            OperationCanceledException? thrown = null;
            try
            {
                await foreach (var _ in processor.ExecuteStream(new CancellationCheckingOnDisposeStreamQuery(), cancellationToken: callerCancellation.Token))
                {
                    callerCancellation.Cancel();
                    break;
                }
            }
            catch (OperationCanceledException ex)
            {
                thrown = ex;
            }

            // Assert — a cancellation the caller asked for is not an error (ADR 0017 §6), even while the enumerator is disposed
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
