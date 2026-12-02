using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Paramore.Darker.Core.Tests.TestDoubles;
using Paramore.Darker.Observability;
using Paramore.Darker.Observability.Handlers;
using Shouldly;
using Xunit;

namespace Paramore.Darker.Core.Tests
{
    [Collection("DarkerActivitySource")]
    public class QueryDbSpanCallerCancellationAsyncTests
    {
        [Fact]
        public async Task When_an_async_db_span_step_is_cancelled_by_the_caller_should_end_the_db_span_unset_with_a_cancelled_event()
        {
            // Arrange — the work inside [QueryDbSpanAttributeAsync] observes its token, and the caller's token is already cancelled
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
            asyncRegistry.Register<AsyncTestQuery, AsyncTestQuery.Result, CancellationObservingAsyncHandlerWithDbSpanAttribute>();
            var handlerFactory = new SimpleHandlerFactory(_ => new CancellationObservingAsyncHandlerWithDbSpanAttribute());
            var decoratorFactory = new SimpleHandlerDecoratorFactory(_ =>
                new QueryDbSpanDecoratorAsync<IQuery<AsyncTestQuery.Result>, AsyncTestQuery.Result>());
            var decoratorRegistry = new InMemoryDecoratorRegistry();
            var config = new HandlerConfiguration(
                new QueryHandlerRegistry(), handlerFactory, decoratorRegistry, decoratorFactory,
                asyncRegistry, handlerFactory, decoratorRegistry, decoratorFactory);
            var processor = new QueryProcessor(
                config,
                new InMemoryQueryContextFactory(),
                tracer: tracer,
                instrumentationOptions: InstrumentationOptions.QueryInformation | InstrumentationOptions.DatabaseInformation);
            using var callerCancellation = new CancellationTokenSource();
            callerCancellation.Cancel();

            // Act
            await Should.ThrowAsync<OperationCanceledException>(() =>
                processor.ExecuteAsync(new AsyncTestQuery(Guid.NewGuid()), cancellationToken: callerCancellation.Token));

            // Assert — a cancellation the caller asked for is not an error on the DB span either (ADR 0017 §8), so
            // db.client.operation.duration does not count it as failed
            var dbSpan = completed.Single(a => a.Kind == ActivityKind.Client);
            dbSpan.Status.ShouldBe(ActivityStatusCode.Unset);
            dbSpan.Events.ShouldNotContain(e => e.Name == "exception");
            dbSpan.GetTagItem(DarkerSemanticConventions.ErrorType).ShouldBeNull();
            dbSpan.Events.Where(e => e.Name == "paramore.darker.cancelled").ShouldHaveSingleItem();
        }
    }
}
