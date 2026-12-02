using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Paramore.Darker.Core.Tests.TestDoubles;
using Paramore.Darker.Observability;
using Paramore.Darker.Observability.Handlers;
using Shouldly;
using Xunit;

namespace Paramore.Darker.Core.Tests
{
    [Collection("DarkerActivitySource")]
    public class QueryDbSpanOwnTokenCancellationAsyncTests
    {
        [Fact]
        public async Task When_an_outer_step_cancels_its_own_token_should_record_the_async_db_span_as_an_error()
        {
            // Arrange — an outer step passes the DB step its own cancelled token, as a policy timeout would;
            // the caller's token is not cancelled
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
            asyncRegistry.Register<AsyncTestQuery, AsyncTestQuery.Result, CancellationObservingAsyncHandlerWithDbSpanBehindOwnToken>();
            var handlerFactory = new SimpleHandlerFactory(_ => new CancellationObservingAsyncHandlerWithDbSpanBehindOwnToken());
            var decoratorFactory = new SimpleHandlerDecoratorFactory(type =>
                type.GetGenericTypeDefinition() == typeof(QueryDbSpanDecoratorAsync<,>)
                    ? new QueryDbSpanDecoratorAsync<IQuery<AsyncTestQuery.Result>, AsyncTestQuery.Result>()
                    : new OwnCancelledTokenAsyncDecorator<IQuery<AsyncTestQuery.Result>, AsyncTestQuery.Result>());
            var decoratorRegistry = new InMemoryDecoratorRegistry();
            var config = new HandlerConfiguration(
                new QueryHandlerRegistry(), handlerFactory, decoratorRegistry, decoratorFactory,
                asyncRegistry, handlerFactory, decoratorRegistry, decoratorFactory);
            var processor = new QueryProcessor(
                config,
                new InMemoryQueryContextFactory(),
                tracer: tracer,
                instrumentationOptions: InstrumentationOptions.QueryInformation | InstrumentationOptions.DatabaseInformation);

            // Act
            await Should.ThrowAsync<OperationCanceledException>(() =>
                processor.ExecuteAsync(new AsyncTestQuery(Guid.NewGuid()), cancellationToken: TestContext.Current.CancellationToken));

            // Assert — the DB step tests the caller's token on the context (ADR 0017 §5), not the token it was passed,
            // so a cancellation the caller did not ask for is a failure on the DB span
            var dbSpan = completed.Single(a => a.Kind == ActivityKind.Client);
            dbSpan.Status.ShouldBe(ActivityStatusCode.Error);
            dbSpan.Events.Where(e => e.Name == "exception").ShouldHaveSingleItem();
            dbSpan.GetTagItem(DarkerSemanticConventions.ErrorType).ShouldBe(nameof(OperationCanceledException));
            dbSpan.Events.ShouldNotContain(e => e.Name == "paramore.darker.cancelled");
        }
    }
}
