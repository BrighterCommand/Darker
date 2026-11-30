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
    public class StreamDecoratorFaultTracingTests
    {
        [Fact]
        public async Task When_a_stream_decorator_throws_during_enumeration_should_end_the_span_with_error()
        {
            // Arrange — the handler is healthy; its [FaultingStream] decorator passes on one item, then throws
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
            var failure = new InvalidOperationException("Decorator failed after its first item");
            var streamRegistry = new StreamQueryHandlerRegistry();
            streamRegistry.Register<StreamTestQuery, string, HandlerWithFaultingStreamDecorator>();
            var handler = new HandlerWithFaultingStreamDecorator();
            var handlerFactory = new RecordingHandlerFactory(_ => handler);
            var decoratorFactory = new SimpleHandlerDecoratorFactory(_ => new FaultingStreamDecorator<IStreamQuery<string>, string>(failure));
            var config = new HandlerConfiguration(
                new QueryHandlerRegistry(), handlerFactory, new InMemoryDecoratorRegistry(), decoratorFactory,
                new QueryHandlerRegistryAsync(), handlerFactory, new InMemoryDecoratorRegistry(), decoratorFactory,
                streamRegistry);
            var processor = new QueryProcessor(
                config,
                new InMemoryQueryContextFactory(),
                tracer: tracer,
                instrumentationOptions: InstrumentationOptions.QueryInformation);
            var items = new List<string>();
            var callerActivity = new Activity("caller").Start();

            try
            {
                // Act
                var thrown = await Should.ThrowAsync<InvalidOperationException>(async () =>
                {
                    await foreach (var item in processor.ExecuteStream(new StreamTestQuery(), cancellationToken: TestContext.Current.CancellationToken))
                        items.Add(item);
                });

                // Assert — the consumer receives the item before the fault, then the decorator's own exception, and the pipeline is released once
                items.ShouldBe(new[] { "first" });
                thrown.ShouldBeSameAs(failure);
                handlerFactory.ReleaseCount(handler).ShouldBe(1);

                // Assert — the query span is stopped once, with the decorator's fault recorded on it exactly once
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
