using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Paramore.Darker.Logging;
using Paramore.Darker.Observability;
using Polly.Registry;

namespace Paramore.Darker
{
    public sealed class QueryProcessor : IQueryProcessor
    {
        private static readonly ILogger _logger = ApplicationLogging.CreateLogger<QueryProcessor>();

        private readonly IQueryHandlerRegistry _handlerRegistry;
        private readonly IQueryContextFactory _queryContextFactory;
        private readonly IQueryHandlerFactory _handlerFactory;
        private readonly IQueryHandlerDecoratorFactory _decoratorFactory;

        private readonly IQueryHandlerRegistryAsync? _handlerRegistryAsync;
        private readonly IQueryHandlerFactoryAsync? _handlerFactoryAsync;
        private readonly IQueryHandlerDecoratorFactoryAsync? _decoratorFactoryAsync;

        private readonly IStreamQueryHandlerRegistry? _streamHandlerRegistry;

        private readonly IPolicyRegistry<string>? _policyRegistry;
        private readonly ResiliencePipelineProvider<string>? _resiliencePipelineProvider;

        private readonly IAmADarkerTracer? _tracer;
        private readonly InstrumentationOptions _instrumentationOptions;

        public QueryProcessor(
            IHandlerConfiguration handlerConfiguration,
            IQueryContextFactory queryContextFactory,
            IPolicyRegistry<string>? policyRegistry = null,
            ResiliencePipelineProvider<string>? resiliencePipelineProvider = null,
            IAmADarkerTracer? tracer = null,
            InstrumentationOptions instrumentationOptions = InstrumentationOptions.All)
        {
            if (handlerConfiguration == null)
                throw new ArgumentNullException(nameof(handlerConfiguration));

            _handlerRegistry = handlerConfiguration.HandlerRegistry ?? throw new ArgumentException($"{nameof(handlerConfiguration.HandlerRegistry)} must not be null", nameof(handlerConfiguration));
            _handlerFactory = handlerConfiguration.HandlerFactory ?? throw new ArgumentException($"{nameof(handlerConfiguration.HandlerFactory)} must not be null", nameof(handlerConfiguration));
            _decoratorFactory = handlerConfiguration.DecoratorFactory ?? throw new ArgumentException($"{nameof(handlerConfiguration.DecoratorFactory)} must not be null", nameof(handlerConfiguration));

            _handlerRegistryAsync = handlerConfiguration.HandlerRegistryAsync;
            _handlerFactoryAsync = handlerConfiguration.HandlerFactoryAsync;
            _decoratorFactoryAsync = handlerConfiguration.DecoratorFactoryAsync;

            _streamHandlerRegistry = handlerConfiguration.StreamHandlerRegistry;

            _queryContextFactory = queryContextFactory ?? throw new ArgumentNullException(nameof(queryContextFactory));
            _policyRegistry = policyRegistry;
            _resiliencePipelineProvider = resiliencePipelineProvider;
            _tracer = tracer;
            _instrumentationOptions = instrumentationOptions;
        }

        public TResult Execute<TResult>(IQuery<TResult> query, IQueryContext? queryContext = null)
        {
            using (var pipelineBuilder = new PipelineBuilder<TResult>(_handlerRegistry, _handlerFactory, _decoratorFactory))
            {
                if (queryContext == null)
                    queryContext = _queryContextFactory.Create();
                InitQueryContext(queryContext);

                var span = _tracer?.CreateQuerySpan(query, queryContext.Span, queryContext, _instrumentationOptions);
                queryContext.Span = span;
                queryContext.Tracer = _tracer;

                Func<IQuery<TResult>, TResult> entryPoint;
                try
                {
                    entryPoint = pipelineBuilder.Build(query, queryContext, _instrumentationOptions);
                }
                catch (Exception ex)
                {
                    _tracer?.AddExceptionToSpan(span, ex);
                    _tracer?.EndSpan(span);
                    throw;
                }

                try
                {
                    return entryPoint.Invoke(query);
                }
                catch (TargetInvocationException ex) when (ex.InnerException != null)
                {
                    _tracer?.AddExceptionToSpan(span, ex.InnerException);
                    ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                    throw; // never reached, but required by compiler
                }
                catch (Exception ex)
                {
                    _tracer?.AddExceptionToSpan(span, ex);
                    _logger.LogInformation(ex,"An exception was thrown during pipeline execution");
                    throw;
                }
                finally
                {
                    _tracer?.EndSpan(span);
                }
            }
        }

        public async Task<TResult> ExecuteAsync<TResult>(IQuery<TResult> query, IQueryContext? queryContext = null, CancellationToken cancellationToken = default(CancellationToken))
        {
            var pipelineBuilder = new PipelineBuilder<TResult>(
                _handlerRegistry, _handlerFactory, _decoratorFactory,
                _handlerRegistryAsync, _handlerFactoryAsync, _decoratorFactoryAsync);
            await using (pipelineBuilder.ConfigureAwait(false))
            {
                if (queryContext == null)
                    queryContext = _queryContextFactory.Create();
                InitQueryContext(queryContext);

                var span = _tracer?.CreateQuerySpan(query, queryContext.Span, queryContext, _instrumentationOptions);
                queryContext.Span = span;
                queryContext.Tracer = _tracer;
                queryContext.CallerCancellationToken = cancellationToken;

                Func<IQuery<TResult>, CancellationToken, Task<TResult>> entryPoint;
                try
                {
                    entryPoint = pipelineBuilder.BuildAsync(query, queryContext, _instrumentationOptions);
                }
                catch (Exception ex)
                {
                    _tracer?.AddExceptionToSpan(span, ex);
                    _tracer?.EndSpan(span);
                    throw;
                }

                try
                {
                    _logger.LogDebug("Invoking async pipeline...");
                    return await entryPoint.Invoke(query, cancellationToken).ConfigureAwait(false);
                }
                catch (TargetInvocationException ex) when (ex.InnerException != null)
                {
                    _tracer?.AddExceptionToSpan(span, ex.InnerException);
                    ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                    throw; // never reached, but required by compiler
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    _tracer?.AddCancellationToSpan(span);
                    throw;
                }
                catch (Exception ex)
                {
                    _tracer?.AddExceptionToSpan(span, ex);
                    _logger.LogInformation(ex,"An exception was thrown during async pipeline execution");
                    throw;
                }
                finally
                {
                    _tracer?.EndSpan(span);
                }
            }
        }

        public async IAsyncEnumerable<TResult> ExecuteStream<TResult>(
            IStreamQuery<TResult> query,
            IQueryContext? queryContext = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var pipelineBuilder = new PipelineBuilder<TResult>(
                _handlerRegistry, _handlerFactory, _decoratorFactory,
                _handlerRegistryAsync, _handlerFactoryAsync, _decoratorFactoryAsync,
                _streamHandlerRegistry);
            try
            {
                queryContext ??= _queryContextFactory.Create();
                InitQueryContext(queryContext);

                var span = _tracer?.CreateQuerySpan(query, queryContext.Span, queryContext, _instrumentationOptions);
                queryContext.Span = span;
                queryContext.Tracer = _tracer;
                queryContext.CallerCancellationToken = cancellationToken;

                Func<IStreamQuery<TResult>, CancellationToken, IAsyncEnumerable<TResult>> entryPoint;
                try
                {
                    entryPoint = pipelineBuilder.BuildStream(query, queryContext, _instrumentationOptions);
                }
                catch (Exception ex)
                {
                    _tracer?.AddExceptionToSpan(span, ex);
                    _tracer?.EndSpan(span);
                    throw;
                }
                // A yield cannot sit in a try that has a catch, so each step that can fault records itself on the span
                try
                {
                    var enumerator = GetStreamEnumerator(entryPoint, query, span, cancellationToken);
                    try
                    {
                        while (true)
                        {
                            // Inline rather than a helper: an async helper would allocate a state machine per item
                            bool moved;
                            TResult item = default!; // assigned before it is yielded
                            try
                            {
                                moved = await enumerator.MoveNextAsync().ConfigureAwait(false);
                                if (moved) item = enumerator.Current;
                            }
                            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                            {
                                _tracer?.AddCancellationToSpan(span);
                                throw;
                            }
                            catch (Exception ex)
                            {
                                RecordStreamFault(span, ex);
                                throw;
                            }

                            if (!moved) break;
                            yield return item;
                        }
                    }
                    finally { await DisposeStreamAsync(enumerator, span, cancellationToken).ConfigureAwait(false); }
                }
                finally { _tracer?.EndSpan(span); }
            }
            finally { await pipelineBuilder.DisposeAsync().ConfigureAwait(false); }
        }

        private IAsyncEnumerator<TResult> GetStreamEnumerator<TResult>(
            Func<IStreamQuery<TResult>, CancellationToken, IAsyncEnumerable<TResult>> entryPoint,
            IStreamQuery<TResult> query,
            Activity? span,
            CancellationToken cancellationToken)
        {
            try
            {
                return entryPoint(query, cancellationToken).GetAsyncEnumerator(cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                _tracer?.AddCancellationToSpan(span);
                throw;
            }
            catch (Exception ex)
            {
                RecordStreamFault(span, ex);
                throw;
            }
        }

        private async ValueTask DisposeStreamAsync<TResult>(
            IAsyncEnumerator<TResult> enumerator,
            Activity? span,
            CancellationToken cancellationToken)
        {
            try
            {
                await enumerator.DisposeAsync().ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                _tracer?.AddCancellationToSpan(span);
                throw;
            }
            catch (Exception ex)
            {
                RecordStreamFault(span, ex);
                throw;
            }
        }

        private void RecordStreamFault(Activity? span, Exception ex)
        {
            _tracer?.AddExceptionToSpan(span, ex);
            _logger.LogInformation(ex, "An exception was thrown during stream pipeline execution");
        }

        private void InitQueryContext(IQueryContext queryContext)
        {
            if (queryContext.Policies == null)
                queryContext.Policies = _policyRegistry;
            if (queryContext.ResiliencePipeline == null)
                queryContext.ResiliencePipeline = _resiliencePipelineProvider;
        }
    }
}
