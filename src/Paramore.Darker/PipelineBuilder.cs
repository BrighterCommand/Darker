using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Paramore.Darker.Exceptions;
using Paramore.Darker.Logging;
using Paramore.Darker.Observability;
using System.Runtime.ExceptionServices;
using System.Runtime.CompilerServices;

namespace Paramore.Darker
{
    internal sealed class PipelineBuilder<TResult> : IDisposable, IAsyncDisposable
    {
        private static readonly ILogger _logger = ApplicationLogging.CreateLogger<PipelineBuilder<TResult>>();

        private readonly IQueryHandlerRegistry _handlerRegistry;
        private readonly IQueryHandlerFactory _handlerFactory;
        private readonly IQueryHandlerDecoratorFactory _decoratorFactory;

        private readonly IQueryHandlerRegistryAsync? _handlerRegistryAsync;
        private readonly IQueryHandlerFactoryAsync? _handlerFactoryAsync;
        private readonly IQueryHandlerDecoratorFactoryAsync? _decoratorFactoryAsync;

        private readonly IStreamQueryHandlerRegistry? _streamHandlerRegistry;

        // Each is null until the build reaches it; Dispose releases whatever a partial build created.
        private IQueryHandler? _handler;
        private IQueryHandlerFactoryAsync? _handlerCreatedByAsyncFactory; // null when the sync factory created the handler
        private IReadOnlyList<IQueryHandlerDecorator<IQuery<TResult>, TResult>>? _decorators;
        private IReadOnlyList<IQueryHandlerDecoratorAsync<IQuery<TResult>, TResult>>? _asyncDecorators;
        private IReadOnlyList<IStreamQueryHandlerDecorator<IStreamQuery<TResult>, TResult>>? _streamDecorators;
        private IAmALifetime? _lifetime;
        private IQueryHandlerFactoryAsync? _chosenAsyncFactory; // the async factory chosen for this build; null when the sync factory is used

        public PipelineBuilder(
            IQueryHandlerRegistry handlerRegistry,
            IQueryHandlerFactory handlerFactory,
            IQueryHandlerDecoratorFactory decoratorFactory,
            IQueryHandlerRegistryAsync? handlerRegistryAsync = null,
            IQueryHandlerFactoryAsync? handlerFactoryAsync = null,
            IQueryHandlerDecoratorFactoryAsync? decoratorFactoryAsync = null,
            IStreamQueryHandlerRegistry? streamHandlerRegistry = null)
        {
            _handlerRegistry = handlerRegistry;
            _handlerFactory = handlerFactory;
            _decoratorFactory = decoratorFactory;
            _handlerRegistryAsync = handlerRegistryAsync;
            _handlerFactoryAsync = handlerFactoryAsync;
            _decoratorFactoryAsync = decoratorFactoryAsync;
            _streamHandlerRegistry = streamHandlerRegistry;
        }

        // Every build sets _lifetime before it creates or releases anything, so creation and release can rely on it.
        private IAmALifetime Lifetime => _lifetime!;

        // Asks the factory chosen for this build, and only that factory, for the pipeline scope.
        private IAmAScope? CreatePipelineScope()
            => _chosenAsyncFactory != null ? _chosenAsyncFactory.CreatePipelineScope() : _handlerFactory?.CreatePipelineScope();

        public Func<IQuery<TResult>, TResult> Build(IQuery<TResult> query, IQueryContext queryContext,
            InstrumentationOptions instrumentationOptions = InstrumentationOptions.None)
        {
            // Create the per-query lifetime before any Create call so a partial build still has an
            // owner for any resources (e.g. a child service scope) attached during resolution.
            _chosenAsyncFactory = null;
            _lifetime = new QueryLifetimeScope(CreatePipelineScope(), _logger);

            var queryType = query.GetType();
            _logger.LogInformation("Building pipeline for {QueryType}", queryType.Name);

            var (handlerType, handler) = ResolveHandler(queryType, query, queryContext);

            _handler = handler;
            _handler.Context = queryContext;

            var executeMethodInfo = ResolveMethod(PipelineAttributeReader.FindExecute(handlerType));
            if (executeMethodInfo == null)
                throw MissingPathMethod(handlerType, typeof(IQueryHandler<,>), queryType, "Execute",
                    $"Handler {handlerType.FullName} does not implement Execute. Ensure it implements IQueryHandler.");

            ValidateNoMismatchedAttributes(executeMethodInfo, HandlerPath.Sync);
            _decorators = GetDecorators(executeMethodInfo, queryContext);

            // Capture the span once; null when no tracer is configured (WriteQueryEvent is null-safe).
            var span = queryContext.Span;

            var pipeline = new List<Func<IQuery<TResult>, TResult>>
            {
                r =>
                    {
                        DarkerTracer.WriteQueryEvent(span, handlerType.Name, isAsync: false, instrumentationOptions, isSink: true);
                        try
                        {
                            return (TResult)executeMethodInfo.Invoke(_handler, new object[] { r })!;
                        }
                        catch (TargetInvocationException ex) when (ex.InnerException != null)
                        {
                            ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                            throw; // never reached
                        }
                    }
            };

            // fallback doesn't have an incoming pipeline
            var fallback = ResolveFallback(handlerType, queryType);

            foreach (var decorator in _decorators)
            {
                _logger.LogDebug("Adding decorator to pipeline: {Decorator}", decorator.GetType().Name);

                var next = pipeline.Last();
                pipeline.Add(r =>
                {
                    DarkerTracer.WriteQueryEvent(span, decorator.GetType().Name, isAsync: false, instrumentationOptions);
                    return decorator.Execute(r, next, fallback);
                });
            }

            return pipeline.Last();
        }

        public Func<IQuery<TResult>, CancellationToken, Task<TResult>> BuildAsync(IQuery<TResult> query, IQueryContext queryContext,
            InstrumentationOptions instrumentationOptions = InstrumentationOptions.None)
        {
            // Create the per-query lifetime before any Create call so a partial build still has an
            // owner for any resources (e.g. a child service scope) attached during resolution.
            _chosenAsyncFactory = _handlerRegistryAsync != null ? _handlerFactoryAsync : null;
            _lifetime = new QueryLifetimeScope(CreatePipelineScope(), _logger);

            var queryType = query.GetType();
            _logger.LogInformation("Building and executing async pipeline for {QueryType}", queryType.Name);

            var (handlerType, handler) = ResolveHandlerAsync(queryType, query, queryContext);

            _handler = handler;
            _handler.Context = queryContext;

            var executeAsyncMethodInfo = ResolveMethod(PipelineAttributeReader.FindExecuteAsync(handlerType));
            if (executeAsyncMethodInfo == null)
                throw MissingPathMethod(handlerType, typeof(IQueryHandlerAsync<,>), queryType, "ExecuteAsync",
                    $"Handler {handlerType.FullName} does not implement ExecuteAsync. Register an async handler or use Execute instead.");

            ValidateNoMismatchedAttributes(executeAsyncMethodInfo, HandlerPath.Async);

            _asyncDecorators = GetDecoratorsAsync(executeAsyncMethodInfo, queryContext);

            // Capture the span once; null when no tracer is configured (WriteQueryEvent is null-safe).
            var span = queryContext.Span;

            var pipeline = new List<Func<IQuery<TResult>, CancellationToken, Task<TResult>>>
            {
                (r, ct) =>
                {
                    DarkerTracer.WriteQueryEvent(span, handlerType.Name, isAsync: true, instrumentationOptions, isSink: true);
                    try
                    {
                        return (Task<TResult>)executeAsyncMethodInfo.Invoke(_handler, new object[] { r, ct })!;
                    }
                    catch (TargetInvocationException ex) when (ex.InnerException != null)
                    {
                        ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                        throw; // never reached for complier
                    }
                }
            };

            // fallback doesn't have an incoming pipeline
            var fallback = ResolveFallbackAsync(handlerType, queryType);

            foreach (var decorator in _asyncDecorators)
            {
                _logger.LogDebug("Adding decorator to async pipeline: {Decorator}", decorator.GetType().Name);

                var next = pipeline.Last();
                var decoratorName = decorator.GetType().Name;
                pipeline.Add((r, ct) =>
                {
                    DarkerTracer.WriteQueryEvent(span, decoratorName, isAsync: true, instrumentationOptions);
                    return decorator.ExecuteAsync(r, next, fallback, ct);
                });
            }

            return pipeline.Last();
        }

        // A QueryHandler<,> runs its fallback without reflection, so a trimmed or Native AOT app keeps it.
        // Any other handler is reached through its IQueryHandler<,> interface, so an explicit Fallback is found too.
        private Func<IQuery<TResult>, TResult> ResolveFallback(Type handlerType, Type queryType)
        {
            if (_handler is IAmAFallbackTarget<TResult> target)
                return target.Fallback;

            var fallback = typeof(IQueryHandler<,>).GetMethod("Fallback")!;
            return r =>
            {
                var fallbackMethodInfo = ResolveFallbackMethod(handlerType, queryType, fallback);
                try
                {
                    return (TResult)fallbackMethodInfo.Invoke(_handler, new object[] { r })!;
                }
                catch (TargetInvocationException ex) when (ex.InnerException != null)
                {
                    ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                    throw; // never reached
                }
            };
        }

        // A QueryHandlerAsync<,> runs its fallback without reflection, so a trimmed or Native AOT app keeps it.
        // Any other handler is reached through its IQueryHandlerAsync<,> interface, so an explicit FallbackAsync is found too.
        private Func<IQuery<TResult>, CancellationToken, Task<TResult>> ResolveFallbackAsync(Type handlerType, Type queryType)
        {
            if (_handler is IAmAFallbackTargetAsync<TResult> target)
                return target.FallbackAsync;

            var fallback = typeof(IQueryHandlerAsync<,>).GetMethod("FallbackAsync")!;
            return (r, ct) =>
            {
                var fallbackMethodInfo = ResolveFallbackMethod(handlerType, queryType, fallback);
                try
                {
                    return (Task<TResult>)fallbackMethodInfo.Invoke(_handler, new object[] { r, ct })!;
                }
                catch (TargetInvocationException ex) when (ex.InnerException != null)
                {
                    ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                    throw; // never reached
                }
            };
        }

        // Looking up the named method on the known open interface roots it for trimming.
        // Bind that same method to the closed interface so explicit implementations dispatch normally.
        private MethodInfo ResolveFallbackMethod(Type handlerType, Type queryType, MethodInfo fallback)
        {
            var handlerInterface = FindHandlerInterface(handlerType, fallback.DeclaringType!, queryType);
            if (handlerInterface == null)
                throw new ConfigurationException($"Handler {handlerType.FullName} has no {fallback.Name} for query {queryType.FullName}.");

            return (MethodInfo)MethodBase.GetMethodFromHandle(fallback.MethodHandle, handlerInterface.TypeHandle)!;
        }

        // A handler that implements its path interface but has no public method for the path has an explicit
        // (or trimmed) method, not a missing one; the advice matches the validator's HandlerMatchesPath finding.
        private ConfigurationException MissingPathMethod(Type handlerType, Type handlerInterfaceDefinition, Type queryType,
            string methodName, string notImplementedMessage)
            => FindHandlerInterface(handlerType, handlerInterfaceDefinition, queryType) is null
                ? new ConfigurationException(notImplementedMessage)
                : new ConfigurationException(
                    $"Handler {handlerType.FullName} implements '{PipelineValidation.TypeNames.Open(handlerInterfaceDefinition)}' only explicitly, " +
                    $"or its public {methodName} was trimmed, so it has no public {methodName}. Implement {methodName} publicly. " +
                    "Validate pipelines at startup (ValidatePipelines) to report this before the first query.");

        // Read the preserved interfaces from the instance. A factory proxy can implement interfaces
        // of its own, so only match a contract also implemented by the registered handler type.
        private Type? FindHandlerInterface(Type handlerType, Type handlerInterfaceDefinition, Type queryType)
            => _handler!.GetType().GetInterfaces()
                .FirstOrDefault(i => i.IsGenericType
                    && i.GetGenericTypeDefinition() == handlerInterfaceDefinition
                    && i.GenericTypeArguments[0] == queryType
                    && i.GenericTypeArguments[1] == typeof(TResult)
                    && i.IsAssignableFrom(handlerType));

        // The reader returns a failed lookup rather than throwing; rethrow it here so the builder's behaviour is unchanged.
        private static MethodInfo? ResolveMethod(ExecuteMethodLookup lookup)
        {
            lookup.ThrowIfFailed();
            return lookup.Method;
        }

        private static void ValidateNoMismatchedAttributes(MemberInfo methodInfo, HandlerPath path)
        {
            var check = PipelineAttributeReader.CheckAttributeKinds(methodInfo, path);
            check.ThrowIfFailed();
            if (check.Message != null)
                throw new ConfigurationException(check.Message);
        }

        private (Type handlerType, IQueryHandler handler) ResolveHandler(Type queryType, IQuery query, IQueryContext context)
        {
            _logger.LogDebug("Looking up handler type in handler registry...");
            var handlerType = _handlerRegistry.Get(queryType, query, context);
            if (handlerType == null)
                throw new ConfigurationException($"No sync handler registered for query: {queryType.FullName}. If you have an async handler, use ExecuteAsync instead.");

            _logger.LogDebug("Found handler type for {QueryType} in handler registry: {HandlerType}", queryType.Name, handlerType.Name);

            _logger.LogDebug("Resolving handler instance...");
            var handler = _handlerFactory.Create(handlerType, Lifetime);
            if (handler == null)
                throw new ConfigurationException($"Handler could not be created for type: {handlerType.FullName}");

            return (handlerType, handler);
        }

        private (Type handlerType, IQueryHandler handler) ResolveHandlerAsync(Type queryType, IQuery query, IQueryContext context)
        {
            if (_chosenAsyncFactory != null)
            {
                _logger.LogDebug("Looking up handler type in async handler registry...");
                var handlerType = _handlerRegistryAsync!.Get(queryType, query, context); // an async factory is chosen only with an async registry
                if (handlerType == null)
                    throw new ConfigurationException($"No async handler registered for query: {queryType.FullName}. If you have a sync handler, use Execute instead.");

                _logger.LogDebug("Found handler type for {QueryType} in async handler registry: {HandlerType}", queryType.Name, handlerType.Name);

                _logger.LogDebug("Resolving async handler instance...");
                var handler = _chosenAsyncFactory.Create(handlerType, Lifetime);
                if (handler == null)
                    throw new ConfigurationException($"Async handler could not be created for type: {handlerType.FullName}");

                _handlerCreatedByAsyncFactory = _chosenAsyncFactory;

                return (handlerType, handler);
            }

            // Fallback to sync registry for backwards compatibility during structural migration
            return ResolveHandler(queryType, query, context);
        }

        private IReadOnlyList<IQueryHandlerDecorator<IQuery<TResult>, TResult>> GetDecorators(MemberInfo executeMethod, IQueryContext queryContext)
        {
            var read = PipelineAttributeReader.ReadDecorators<QueryHandlerAttribute>(
                executeMethod, typeof(IQuery<TResult>), typeof(TResult), attr => attr.Step, attr => attr.GetDecoratorType());
            read.ThrowIfFailed();

            _logger.LogDebug("Found {AttributesCount} query handler attributes", read.Entries.Count);

            var decorators = new List<IQueryHandlerDecorator<IQuery<TResult>, TResult>>();
            _decorators = decorators; // visible to Dispose even if building throws part-way
            foreach (var entry in read.Entries)
            {
                entry.ThrowIfFailed();
                var attribute = entry.Attribute;
                var decoratorType = entry.DecoratorType!; // ThrowIfFailed leaves only entries that have a type

                _logger.LogDebug("Resolving decorator instance of type {DecoratorType}...", decoratorType.Name);
                var decorator = _decoratorFactory.Create<IQueryHandlerDecorator<IQuery<TResult>, TResult>>(decoratorType, Lifetime);
                if (decorator == null)
                    throw new ConfigurationException($"Decorator could not be created for type: {decoratorType.FullName}. Ensure it is registered in the decorator registry.");

                // Track it now, so Dispose releases it even if initialisation throws.
                decorators.Add(decorator);

                decorator.Context = queryContext;

                _logger.LogDebug("Initialising decorator from attribute params...");
                decorator.InitializeFromAttributeParams(attribute.GetAttributeParams());

            }

            _logger.LogDebug("Finished initialising {DecoratorsCount} decorators", decorators.Count);

            return decorators;
        }

        public Func<IStreamQuery<TResult>, CancellationToken, IAsyncEnumerable<TResult>> BuildStream(
            IStreamQuery<TResult> query, IQueryContext queryContext,
            InstrumentationOptions instrumentationOptions = InstrumentationOptions.None)
        {
            _chosenAsyncFactory = _handlerFactoryAsync;
            _lifetime = new QueryLifetimeScope(CreatePipelineScope(), _logger);

            var queryType = query.GetType();
            _logger.LogInformation("Building stream pipeline for {QueryType}", queryType.Name);

            var (handlerType, handler) = ResolveStreamHandler(queryType, query, queryContext);
            _handler = handler;
            _handler.Context = queryContext;

            // Resolve by signature to avoid AmbiguousMatchException when the handler
            // also exposes a Task<TResult> ExecuteAsync with different param types.
            var executeMethodInfo = ResolveMethod(PipelineAttributeReader.FindStreamExecuteAsync(handlerType, queryType));
            if (executeMethodInfo == null)
                throw MissingPathMethod(handlerType, typeof(IStreamQueryHandler<,>), queryType, "ExecuteAsync",
                    $"Handler {handlerType.FullName} does not implement a stream ExecuteAsync(TQuery, CancellationToken). Ensure it implements IStreamQueryHandler.");

            ValidateNoMismatchedAttributes(executeMethodInfo, HandlerPath.Stream);

            _streamDecorators = GetStreamDecorators(executeMethodInfo, queryContext);

            var span = queryContext.Span;

            // Sink: an iterator body runs on MoveNextAsync, not Invoke, so its faults arrive unwrapped. Only a handler
            // that throws before returning its stream faults inside Invoke, and that TargetInvocationException is unwrapped.
            var pipeline = new List<Func<IStreamQuery<TResult>, CancellationToken, IAsyncEnumerable<TResult>>>
            {
                (r, ct) =>
                {
                    DarkerTracer.WriteQueryEvent(span, handlerType.Name, isAsync: true, instrumentationOptions, isSink: true);
                    try
                    {
                        return (IAsyncEnumerable<TResult>)executeMethodInfo.Invoke(_handler, new object[] { r, ct })!;
                    }
                    catch (TargetInvocationException ex) when (ex.InnerException != null)
                    {
                        ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                        throw; // never reached
                    }
                }
            };

            foreach (var decorator in _streamDecorators)
            {
                _logger.LogDebug("Adding stream decorator to pipeline: {Decorator}", decorator.GetType().Name);
                var next = pipeline.Last();
                var dec = decorator;
                pipeline.Add((r, ct) =>
                {
                    DarkerTracer.WriteQueryEvent(span, dec.GetType().Name, isAsync: true, instrumentationOptions);
                    return dec.Execute(r, next, ct);
                });
            }

            return pipeline.Last();
        }

        private IReadOnlyList<IStreamQueryHandlerDecorator<IStreamQuery<TResult>, TResult>> GetStreamDecorators(MemberInfo executeMethod, IQueryContext queryContext)
        {
            var read = PipelineAttributeReader.ReadDecorators<StreamQueryHandlerAttribute>(
                executeMethod, typeof(IStreamQuery<TResult>), typeof(TResult), attr => attr.Step, attr => attr.GetDecoratorType());
            read.ThrowIfFailed();

            _logger.LogDebug("Found {AttributesCount} stream query handler attributes", read.Entries.Count);

            var decorators = new List<IStreamQueryHandlerDecorator<IStreamQuery<TResult>, TResult>>();
            _streamDecorators = decorators; // visible to Dispose even if building throws part-way

            foreach (var entry in read.Entries)
            {
                entry.ThrowIfFailed();
                var attribute = entry.Attribute;
                var decoratorType = entry.DecoratorType!; // ThrowIfFailed leaves only entries that have a type

                _logger.LogDebug("Resolving stream decorator instance of type {DecoratorType}...", decoratorType.Name);

                IStreamQueryHandlerDecorator<IStreamQuery<TResult>, TResult> decorator;
                if (_decoratorFactoryAsync != null)
                    decorator = _decoratorFactoryAsync.Create<IStreamQueryHandlerDecorator<IStreamQuery<TResult>, TResult>>(decoratorType, Lifetime);
                else if (_decoratorFactory != null)
                    decorator = _decoratorFactory.Create<IStreamQueryHandlerDecorator<IStreamQuery<TResult>, TResult>>(decoratorType, Lifetime);
                else
                    throw new ConfigurationException($"No decorator factory configured. Cannot create stream decorator for type: {decoratorType.FullName}");

                if (decorator == null)
                    throw new ConfigurationException($"Stream decorator could not be created for type: {decoratorType.FullName}. Ensure it is registered in the decorator registry.");

                // Track it now, so Dispose releases it even if initialisation throws.
                decorators.Add(decorator);

                decorator.Context = queryContext;

                _logger.LogDebug("Initialising stream decorator from attribute params...");
                decorator.InitializeFromAttributeParams(attribute.GetAttributeParams());

            }

            _logger.LogDebug("Finished initialising {DecoratorsCount} stream decorators", decorators.Count);

            return decorators;
        }

        private (Type handlerType, IQueryHandler handler) ResolveStreamHandler(Type queryType, IQuery query, IQueryContext context)
        {
            if (_streamHandlerRegistry == null)
                throw new ConfigurationException("No stream handler registry configured. Use a HandlerConfiguration with StreamHandlerRegistry set.");

            var handlerType = _streamHandlerRegistry.Get(queryType, query, context);
            if (handlerType == null)
                throw new ConfigurationException($"No stream handler registered for query: {queryType.FullName}");

            _logger.LogDebug("Found stream handler type for {QueryType}: {HandlerType}", queryType.Name, handlerType.Name);

            var handler = _chosenAsyncFactory != null
                ? _chosenAsyncFactory.Create(handlerType, Lifetime)
                : _handlerFactory?.Create(handlerType, Lifetime);

            if (handler == null)
                throw new ConfigurationException($"Stream handler could not be created for type: {handlerType.FullName}");

            if (_chosenAsyncFactory != null)
                _handlerCreatedByAsyncFactory = _chosenAsyncFactory;

            return (handlerType, handler);
        }

        private IReadOnlyList<IQueryHandlerDecoratorAsync<IQuery<TResult>, TResult>> GetDecoratorsAsync(MemberInfo executeMethod, IQueryContext queryContext)
        {
            var read = PipelineAttributeReader.ReadDecorators<QueryHandlerAttributeAsync>(
                executeMethod, typeof(IQuery<TResult>), typeof(TResult), attr => attr.Step, attr => attr.GetDecoratorType());
            read.ThrowIfFailed();

            _logger.LogDebug("Found {AttributesCount} async query handler attributes", read.Entries.Count);

            var decorators = new List<IQueryHandlerDecoratorAsync<IQuery<TResult>, TResult>>();
            _asyncDecorators = decorators; // visible to Dispose even if building throws part-way

            if (_decoratorFactoryAsync == null)
                return decorators;

            foreach (var entry in read.Entries)
            {
                entry.ThrowIfFailed();
                var attribute = entry.Attribute;
                var decoratorType = entry.DecoratorType!; // ThrowIfFailed leaves only entries that have a type

                _logger.LogDebug("Resolving async decorator instance of type {DecoratorType}...", decoratorType.Name);
                var decorator = _decoratorFactoryAsync.Create<IQueryHandlerDecoratorAsync<IQuery<TResult>, TResult>>(decoratorType, Lifetime);
                if (decorator == null)
                    throw new ConfigurationException($"Decorator could not be created for type: {decoratorType.FullName}. Ensure it is registered in the decorator registry.");

                // Track it now, so Dispose releases it even if initialisation throws.
                decorators.Add(decorator);

                decorator.Context = queryContext;

                _logger.LogDebug("Initialising async decorator from attribute params...");
                decorator.InitializeFromAttributeParams(attribute.GetAttributeParams());

            }

            _logger.LogDebug("Finished initialising {DecoratorsCount} async decorators", decorators.Count);

            return decorators;
        }

        public void Dispose()
        {
            ReleaseComponents();

            // Dispose the per-query lifetime last, after releasing the handler and decorators, so
            // any resources it owns (e.g. a child service scope) are torn down once per query.
            _lifetime?.Dispose();
        }

        public async ValueTask DisposeAsync()
        {
            TryLogTeardownStart();

            await ReleaseHandlerAsync().ConfigureAwait(false);
            ReleaseDecorators();
            await ReleaseAsyncDecoratorsAsync().ConfigureAwait(false);
            await ReleaseStreamDecoratorsAsync().ConfigureAwait(false);

            // As in Dispose, the lifetime goes last; here its asynchronous disposal is awaited.
            if (_lifetime != null)
                await _lifetime.DisposeAsync().ConfigureAwait(false);
        }

        private void ReleaseComponents()
        {
            TryLogTeardownStart();

            ReleaseHandler();
            ReleaseDecorators();
        }

        // Nothing to release when the build failed before a handler was created.
        private void ReleaseHandler()
        {
            if (_handler == null)
                return;

            TryRelease(_handler, () => _handlerFactory?.Release(_handler, Lifetime));
        }

        // Release through the factory that created the handler: the async factory when one did, else the sync one.
        private async ValueTask ReleaseHandlerAsync()
        {
            if (_handler == null)
                return;

            if (_handlerCreatedByAsyncFactory == null)
            {
                ReleaseHandler();
                return;
            }

            await TryReleaseAsync(_handler, () => _handlerCreatedByAsyncFactory.ReleaseAsync(_handler, Lifetime)).ConfigureAwait(false);
        }

        private async ValueTask ReleaseAsyncDecoratorsAsync()
        {
            if (_asyncDecorators == null)
                return;

            foreach (var decorator in _asyncDecorators)
            {
                await TryReleaseAsync(decorator, () => _decoratorFactoryAsync != null
                    ? _decoratorFactoryAsync.ReleaseAsync(decorator, Lifetime)
                    : ReleaseSync(() => _decoratorFactory?.Release(decorator, Lifetime))).ConfigureAwait(false);
            }
        }

        private async ValueTask ReleaseStreamDecoratorsAsync()
        {
            if (_streamDecorators == null)
                return;

            foreach (var decorator in _streamDecorators)
            {
                await TryReleaseAsync(decorator, () => _decoratorFactoryAsync != null
                    ? _decoratorFactoryAsync.ReleaseAsync(decorator, Lifetime)
                    : ReleaseSync(() => _decoratorFactory?.Release(decorator, Lifetime))).ConfigureAwait(false);
            }
        }

        private static ValueTask ReleaseSync(Action release)
        {
            release();
            return default;
        }

        private static async ValueTask TryReleaseAsync(object component, Func<ValueTask> release)
        {
            try
            {
                await release().ConfigureAwait(false);
            }
            catch (Exception e)
            {
                TryLogTeardownFault(e, component);
            }
        }

        private void TryRelease(object component, Action release)
        {
            try
            {
                release();
            }
            catch (Exception e)
            {
                TryLogTeardownFault(e, component);
            }
        }

        // A faulty logging provider must not break the never-throw teardown guarantee, even before any release runs.
        private static void TryLogTeardownStart()
        {
            try
            {
                _logger.LogDebug("Disposing pipeline; releasing handler and decorators.");
            }
            catch
            {
                // Nothing safe left to do: the message could not be written, and teardown must still run.
            }
        }

        // A faulty logging provider must not break the never-throw teardown guarantee.
        private static void TryLogTeardownFault(Exception fault, object component)
        {
            try
            {
                _logger.LogError(fault, "Error releasing pipeline component of type {ComponentType}", component?.GetType());
            }
            catch
            {
                // Nothing safe left to do: the fault could not be reported.
            }
        }

        private void ReleaseDecorators()
        {
            if (_decorators != null && _decorators.Any())
            {
                foreach (var decorator in _decorators)
                {
                    TryRelease(decorator, () => _decoratorFactory.Release(decorator, Lifetime));
                }
            }
        }
    }
}
