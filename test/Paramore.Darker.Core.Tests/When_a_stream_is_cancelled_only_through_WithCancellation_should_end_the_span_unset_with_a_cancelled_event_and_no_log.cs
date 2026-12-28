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
    public class StreamWithCancellationTracingTests
    {
        private readonly LoggerCaptureFixture _logs;

        public StreamWithCancellationTracingTests(LoggerCaptureFixture logs)
        {
            _logs = logs;
        }

        [Test]
        public async Task When_a_stream_is_cancelled_only_through_WithCancellation_should_end_the_span_unset_with_a_cancelled_event_and_no_log()
        {
            // Arrange — MultiItemStreamHandler checks ThrowIfCancellationRequested before each item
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
            streamRegistry.Register<MultiItemStreamQuery, string, MultiItemStreamHandler>();
            var handler = new MultiItemStreamHandler();
            var handlerFactory = new RecordingHandlerFactory(_ => handler);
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
            using var cts = new CancellationTokenSource();
            var callerActivity = new Activity("caller").Start();

            try
            {
                // Act — the token reaches the stream only through WithCancellation; the argument token is left default.
                // Cancel after the first item, so the handler throws on the next MoveNextAsync
                // Caught directly: Should.ThrowAsync reports a cancelled task with a new exception, not the one the caller receives
                OperationCanceledException? thrown = null;
                try
                {
                    await foreach (var _ in processor.ExecuteStream(new MultiItemStreamQuery()).WithCancellation(cts.Token))
                        cts.Cancel();
                }
                catch (OperationCanceledException ex)
                {
                    thrown = ex;
                }

                // Assert — the query span is stopped once and the pipeline released once. A cancellation the caller asked for is
                // not an error (ADR 0017 §6): the status stays unset, there is no exception event or error.type, a cancelled
                // event marks it, and the processor does not log it, as when the token is passed as the argument
                thrown.ShouldNotBeNull();
                handlerFactory.ReleaseCount(handler).ShouldBe(1);
                var span = completed.ShouldHaveSingleItem();
                span.Status.ShouldBe(ActivityStatusCode.Unset);
                span.Events.ShouldNotContain(e => e.Name == "exception");
                span.GetTagItem(DarkerSemanticConventions.ErrorType).ShouldBeNull();
                span.Events.Where(e => e.Name == "paramore.darker.cancelled").ShouldHaveSingleItem();
                _logs.CapturedLogs.ShouldNotContain(e => ReferenceEquals(e.Exception, thrown));
            }
            finally
            {
                // A leaked query span would otherwise stay current for later tests in the collection
                callerActivity.Stop();
                Activity.Current = null;
            }
        }
    }
}
