using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Paramore.Darker.Core.Tests.TestDoubles;
using Paramore.Darker.Observability;
using Shouldly;
using Xunit;

namespace Paramore.Darker.Core.Tests
{
    [Collection("DarkerActivitySource")]
    public class StreamCurrentFaultTracingTests
    {
        [Fact]
        public async Task When_reading_the_current_stream_item_throws_should_end_the_span_with_error()
        {
            // Arrange — CurrentFaultingStreamHandler's stream advances once, then throws when Current is read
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
            streamRegistry.Register<CurrentFaultingStreamQuery, string, CurrentFaultingStreamHandler>();
            var handler = new CurrentFaultingStreamHandler();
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
            var callerActivity = new Activity("caller").Start();

            try
            {
                // Act
                var thrown = await Should.ThrowAsync<InvalidOperationException>(async () =>
                {
                    await foreach (var _ in processor.ExecuteStream(new CurrentFaultingStreamQuery(), cancellationToken: TestContext.Current.CancellationToken)) { }
                });

                // Assert — the consumer still receives the fault unchanged, and the pipeline is released once
                thrown.Message.ShouldBe(CurrentFaultingAsyncEnumerable.ExceptionMessage);
                handlerFactory.ReleaseCount(handler).ShouldBe(1);

                // Assert — the query span is stopped once, with the fault recorded on it exactly once
                var span = completed.ShouldHaveSingleItem();
                span.Status.ShouldBe(ActivityStatusCode.Error);
                span.Events.Where(e => e.Name == "exception").ShouldHaveSingleItem();
                span.GetTagItem(DarkerSemanticConventions.ErrorType).ShouldBe(nameof(InvalidOperationException));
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
