#region Licence

/* The MIT License (MIT)
Copyright © 2026 Irakli Gabisonia <irakli.gabisonia94@gmail.com>

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in
all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
THE SOFTWARE. */

#endregion

#nullable enable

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

namespace Paramore.Darker.Core.Tests;

[Collection("DarkerActivitySource")]
public sealed class StreamEnumerationFailureTracingTests : IDisposable
{
    private readonly List<Activity> completed = [];
    private readonly ActivityListener listener;
    private readonly DarkerTracer tracer = new();

    public StreamEnumerationFailureTracingTests()
    {
        // Arrange — all cases observe real query spans through the same listener.
        listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == DarkerSemanticConventions.SourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            SampleUsingParentId = (ref ActivityCreationOptions<string> _) => ActivitySamplingResult.AllData,
            ActivityStopped = activity => completed.Add(activity),
        };
        ActivitySource.AddActivityListener(listener);
    }

    [Fact]
    public async Task When_stream_handler_throws_during_enumeration_should_record_the_failure_on_the_query_span()
    {
        // Arrange
        var handler = new FaultingStreamHandler();
        var queryProcessor = CreateProcessor<FaultingStreamQuery, FaultingStreamHandler>(handler, out var handlerFactory);
        var items = new List<string>();
        using var callerActivity = new Activity("caller").Start();

        // Act
        var exception = await Should.ThrowAsync<InvalidOperationException>(async () =>
        {
            await foreach (var item in queryProcessor.ExecuteStream(
                new FaultingStreamQuery(), cancellationToken: TestContext.Current.CancellationToken))
            {
                items.Add(item);
            }
        });

        // Assert
        exception.Message.ShouldBe(FaultingStreamHandler.ExceptionMessage);
        exception.StackTrace.ShouldNotBeNull();
        exception.StackTrace.ShouldContain(nameof(FaultingStreamHandler));
        items.ShouldBe(new[] { "item-1", "item-2" });
        handlerFactory.ReleaseCount(handler).ShouldBe(1);
        Activity.Current.ShouldBeSameAs(callerActivity);
        AssertErrorSpan(exception);
    }

    [Fact]
    public async Task When_stream_decorator_throws_during_enumeration_should_record_the_failure_on_the_query_span()
    {
        // Arrange
        var failure = new InvalidOperationException("Decorator failed after its first item");
        var decorator = new FaultingStreamDecorator<IStreamQuery<string>, string>(failure);
        var handler = new HandlerWithFaultingStreamDecorator();
        var queryProcessor = CreateProcessor<StreamTestQuery, HandlerWithFaultingStreamDecorator>(
            handler, out var handlerFactory, decorator);
        var items = new List<string>();
        using var callerActivity = new Activity("caller").Start();

        // Act
        var exception = await Should.ThrowAsync<InvalidOperationException>(async () =>
        {
            await foreach (var item in queryProcessor.ExecuteStream(
                new StreamTestQuery(), cancellationToken: TestContext.Current.CancellationToken))
            {
                items.Add(item);
            }
        });

        // Assert
        exception.ShouldBeSameAs(failure);
        items.ShouldBe(new[] { "first" });
        handlerFactory.ReleaseCount(handler).ShouldBe(1);
        Activity.Current.ShouldBeSameAs(callerActivity);
        AssertErrorSpan(exception);
    }

    [Fact]
    public async Task When_stream_is_cancelled_during_enumeration_should_record_the_failure_on_the_query_span()
    {
        // Arrange
        var handler = new MultiItemStreamHandler();
        var queryProcessor = CreateProcessor<MultiItemStreamQuery, MultiItemStreamHandler>(handler, out var handlerFactory);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var items = new List<string>();
        using var callerActivity = new Activity("caller").Start();
        OperationCanceledException? exception = null;

        // Act — cancellation is observed by the handler on its next MoveNextAsync.
        try
        {
#pragma warning disable xUnit1051 // The consumer deliberately supplies its token through WithCancellation.
            await foreach (var item in queryProcessor.ExecuteStream(new MultiItemStreamQuery())
                .WithCancellation(cancellation.Token))
            {
                items.Add(item);
                cancellation.Cancel();
            }
#pragma warning restore xUnit1051
        }
        catch (OperationCanceledException caught)
        {
            exception = caught;
        }

        // Assert
        exception.ShouldNotBeNull();
        exception.CancellationToken.ShouldBe(cancellation.Token);
        items.ShouldBe(new[] { MultiItemStreamHandler.Items[0] });
        handlerFactory.ReleaseCount(handler).ShouldBe(1);
        Activity.Current.ShouldBeSameAs(callerActivity);
        AssertErrorSpan(exception);
    }

    [Theory]
    [InlineData(StreamFaultStage.GetAsyncEnumerator)]
    [InlineData(StreamFaultStage.MoveNextAsync)]
    [InlineData(StreamFaultStage.Current)]
    [InlineData(StreamFaultStage.DisposeAsync)]
    public async Task When_stream_enumeration_boundary_throws_should_record_the_original_failure_and_release_the_pipeline(
        StreamFaultStage faultStage)
    {
        // Arrange
        var failure = new InvalidOperationException($"Failure in {faultStage}");
        var handler = new StreamBoundaryFailureHandler(faultStage, failure);
        var queryProcessor = CreateProcessor<StreamTestQuery, StreamBoundaryFailureHandler>(handler, out var handlerFactory);
        using var callerActivity = new Activity("caller").Start();

        // Act
        var exception = await Should.ThrowAsync<InvalidOperationException>(async () =>
        {
            await foreach (var item in queryProcessor.ExecuteStream(
                new StreamTestQuery(), cancellationToken: TestContext.Current.CancellationToken))
            {
                item.ShouldBe("first");
            }
        });

        // Assert
        exception.ShouldBeSameAs(failure);
        handler.EnumeratorDisposeCount.ShouldBe(faultStage == StreamFaultStage.GetAsyncEnumerator ? 0 : 1);
        handlerFactory.ReleaseCount(handler).ShouldBe(1);
        Activity.Current.ShouldBeSameAs(callerActivity);
        AssertErrorSpan(exception);
    }

    [Fact]
    public async Task When_stream_disposal_throws_on_early_consumer_exit_should_record_the_failure_and_release_the_pipeline()
    {
        // Arrange
        var failure = new InvalidOperationException("Disposal failed on early exit");
        var handler = new StreamBoundaryFailureHandler(StreamFaultStage.DisposeAsync, failure);
        var queryProcessor = CreateProcessor<StreamTestQuery, StreamBoundaryFailureHandler>(handler, out var handlerFactory);
        using var callerActivity = new Activity("caller").Start();

        // Act
        var exception = await Should.ThrowAsync<InvalidOperationException>(async () =>
        {
            await foreach (var item in queryProcessor.ExecuteStream(
                new StreamTestQuery(), cancellationToken: TestContext.Current.CancellationToken))
            {
                item.ShouldBe("first");
                break;
            }
        });

        // Assert
        exception.ShouldBeSameAs(failure);
        handler.EnumeratorDisposeCount.ShouldBe(1);
        handlerFactory.ReleaseCount(handler).ShouldBe(1);
        Activity.Current.ShouldBeSameAs(callerActivity);
        AssertErrorSpan(exception);
    }

    private QueryProcessor CreateProcessor<TQuery, THandler>(
        THandler handler, out RecordingHandlerFactory handlerFactory, IQueryHandlerDecorator? decorator = null)
        where TQuery : IStreamQuery<string>
        where THandler : IStreamQueryHandler<TQuery, string>
    {
        var streamRegistry = new StreamQueryHandlerRegistry();
        streamRegistry.Register<TQuery, string, THandler>();
        handlerFactory = new RecordingHandlerFactory(_ => handler);
        var decoratorFactory = new SimpleHandlerDecoratorFactory(_ => decorator
            ?? throw new InvalidOperationException("No decorator expected"));
        var decoratorRegistry = new InMemoryDecoratorRegistry();
        var configuration = new HandlerConfiguration(
            new QueryHandlerRegistry(), handlerFactory, decoratorRegistry, decoratorFactory,
            new QueryHandlerRegistryAsync(), handlerFactory, decoratorRegistry, decoratorFactory,
            streamRegistry);

        return new QueryProcessor(configuration, new InMemoryQueryContextFactory(),
            tracer: tracer, instrumentationOptions: InstrumentationOptions.QueryInformation);
    }

    private void AssertErrorSpan(Exception exception)
    {
        var span = completed.ShouldHaveSingleItem();
        span.Status.ShouldBe(ActivityStatusCode.Error);
        span.GetTagItem(DarkerSemanticConventions.ErrorType).ShouldBe(exception.GetType().Name);
        var exceptionEvent = span.Events.Where(spanEvent => spanEvent.Name == "exception").ShouldHaveSingleItem();
        exceptionEvent.Tags.ShouldContain(tag => tag.Key == "exception.type" && Equals(tag.Value, exception.GetType().FullName));
        exceptionEvent.Tags.ShouldContain(tag => tag.Key == "exception.message" && Equals(tag.Value, exception.Message));
    }

    public void Dispose()
    {
        listener.Dispose();
        tracer.Dispose();
    }
}
