using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Paramore.Darker.Core.Tests.TestDoubles;
using Paramore.Darker.Observability;
using Shouldly;
using Xunit;

namespace Paramore.Darker.Core.Tests
{
    [Collection("DarkerActivitySource")]
    public class StreamCancellationTracingTests
    {
        [Fact]
        public async Task When_a_stream_is_cancelled_during_enumeration_should_end_the_span_with_error()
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
                // Act — cancel after the first item, so the handler throws on the next MoveNextAsync
                await Should.ThrowAsync<OperationCanceledException>(async () =>
                {
                    await foreach (var _ in processor.ExecuteStream(new MultiItemStreamQuery(), cancellationToken: cts.Token))
                        cts.Cancel();
                });

                // Assert — the query span is stopped once, the pipeline released once, with the cancellation recorded as an error exactly once, as sync and async do
                handlerFactory.ReleaseCount(handler).ShouldBe(1);
                var span = completed.ShouldHaveSingleItem();
                span.Status.ShouldBe(ActivityStatusCode.Error);
                span.Events.Where(e => e.Name == "exception").ShouldHaveSingleItem();
                span.GetTagItem(DarkerSemanticConventions.ErrorType).ShouldBe(nameof(OperationCanceledException));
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
