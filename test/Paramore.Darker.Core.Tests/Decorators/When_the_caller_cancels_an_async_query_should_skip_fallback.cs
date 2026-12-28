using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Paramore.Darker.Core.Tests.Logging;
using Paramore.Darker.Core.Tests.TestDoubles;
using Paramore.Darker.Observability;
using Paramore.Darker.Policies.Handlers;
using Shouldly;

namespace Paramore.Darker.Core.Tests.Decorators
{
    [ClassDataSource<LoggerCaptureFixture>(Shared = SharedType.PerAssembly)]
    [NotInParallel]
    public class AsyncFallbackCancellationTests(LoggerCaptureFixture logs)
    {
        [Test]
        public async Task When_the_caller_cancels_an_async_query_should_skip_fallback()
        {
            // Arrange
            using var listener = new ActivityListener
            {
                ShouldListenTo = source => source.Name == DarkerSemanticConventions.SourceName,
                Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
                SampleUsingParentId = (ref ActivityCreationOptions<string> _) => ActivitySamplingResult.AllData,
            };
            ActivitySource.AddActivityListener(listener);
            using var tracer = new DarkerTracer();
            var handlers = new QueryHandlerRegistryAsync();
            handlers.Register<AsyncTestQuery, AsyncTestQuery.Result, AsyncHandlerWithFallback>();
            var handlerFactory = new SimpleHandlerFactory(_ => new AsyncHandlerWithFallback());
            var decoratorFactory = new SimpleHandlerDecoratorFactory(_ =>
                new FallbackPolicyDecoratorAsync<IQuery<AsyncTestQuery.Result>, AsyncTestQuery.Result>());
            var decorators = new InMemoryDecoratorRegistry();
            var configuration = new HandlerConfiguration(
                new QueryHandlerRegistry(), handlerFactory, decorators, decoratorFactory,
                handlers, handlerFactory, decorators, decoratorFactory);
            var processor = new QueryProcessor(configuration, new InMemoryQueryContextFactory(),
                tracer: tracer, instrumentationOptions: InstrumentationOptions.QueryInformation);
            var context = new QueryContext();
            var callerToken = new CancellationToken(canceled: true);

            // Act
            var exception = await Assert.That(() =>
                processor.ExecuteAsync(new AsyncTestQuery(Guid.NewGuid()), context, callerToken)).Throws<OperationCanceledException>();

            // Assert
            exception!.CancellationToken.ShouldBe(callerToken);
            context.Bag.ShouldContainKeyAndValue("executed", true);
            context.Bag.ShouldNotContainKey("fell-back");
            context.Bag.ShouldNotContainKey("Fallback_Exception_Cause");
            logs.CapturedLogs.ShouldNotContain(entry => ReferenceEquals(entry.Exception, exception));
            var span = context.Span.ShouldNotBeNull();
            span.Status.ShouldBe(ActivityStatusCode.Unset);
            span.Events.ShouldContain(e => e.Name == DarkerSemanticConventions.CancelledEvent);
        }
    }
}
