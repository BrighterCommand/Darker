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
    public class StreamEagerFaultTracingTests
    {
        [Fact]
        public async Task When_a_stream_handler_throws_before_returning_the_stream_should_end_the_span_with_error()
        {
            // Arrange — EagerlyFaultingStreamHandler is not an iterator: ExecuteAsync throws ArgumentException before returning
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
            streamRegistry.Register<EagerlyFaultingStreamQuery, string, EagerlyFaultingStreamHandler>();
            var handler = new EagerlyFaultingStreamHandler();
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
                // Act — the exception type the consumer sees is pinned by its own test; here we only need it to surface
                Exception? thrown = null;
                try
                {
                    await foreach (var _ in processor.ExecuteStream(new EagerlyFaultingStreamQuery(), cancellationToken: TestContext.Current.CancellationToken)) { }
                }
                catch (Exception ex)
                {
                    thrown = ex;
                }

                // Assert — the query span is stopped once, the pipeline released once, with the handler's own exception recorded on it exactly once, as sync and async do
                thrown.ShouldNotBeNull();
                handlerFactory.ReleaseCount(handler).ShouldBe(1);
                var span = completed.ShouldHaveSingleItem();
                span.Status.ShouldBe(ActivityStatusCode.Error);
                span.Events.Where(e => e.Name == "exception").ShouldHaveSingleItem();
                span.GetTagItem(DarkerSemanticConventions.ErrorType).ShouldBe(nameof(ArgumentException));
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
