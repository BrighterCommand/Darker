using System.Collections.Generic;
using System.Threading.Tasks;
using Paramore.Darker.Core.Tests.TestDoubles;
using Shouldly;

namespace Paramore.Darker.Core.Tests
{
    public class AsyncPathSyncFactoryFallbackTests
    {
        private readonly ScopeSupplyingHandlerFactory _syncFactory = new ScopeSupplyingHandlerFactory();
        private readonly ScopeSupplyingHandlerFactory _asyncFactory = new ScopeSupplyingHandlerFactory();
        private readonly LifetimeRecordingDecoratorFactory _decoratorFactory = new LifetimeRecordingDecoratorFactory();

        [Test]
        public async Task When_there_is_no_async_registry_on_execute_async_should_ask_only_the_sync_factory()
        {
            // Arrange — an async handler factory is configured, but no async registry; the handler is in the sync registry
            var registry = new QueryHandlerRegistry();
            registry.Register<PipelineScopeAsyncQuery, string, DualPipelineScopeQueryHandler>();
            var processor = BuildProcessor(registry: registry, registryAsync: null, streamRegistry: null, withAsyncFactory: true);

            // Act
            var result = await processor.ExecuteAsync(new PipelineScopeAsyncQuery(), cancellationToken: TestContext.Current!.Execution.CancellationToken);

            // Assert
            result.ShouldBe(DualPipelineScopeQueryHandler.RESULT);
            _asyncFactory.ScopesCreated.Count.ShouldBe(0);
            _syncFactory.ScopesCreated.Count.ShouldBe(1);
        }

        [Test]
        public async Task When_there_is_no_async_factory_on_execute_stream_should_ask_the_sync_factory()
        {
            // Arrange — no async factory at all; the stream handler is created by the sync factory
            var streamRegistry = new StreamQueryHandlerRegistry();
            streamRegistry.Register<PipelineScopeStreamQuery, string, PipelineScopeStreamQueryHandler>();
            var processor = BuildProcessor(registry: new QueryHandlerRegistry(), registryAsync: null,
                streamRegistry: streamRegistry, withAsyncFactory: false);

            // Act
            var items = new List<string>();
            await foreach (var item in processor.ExecuteStream(new PipelineScopeStreamQuery(), cancellationToken: TestContext.Current!.Execution.CancellationToken))
                items.Add(item);

            // Assert
            items.ShouldBe(new[] { PipelineScopeStreamQueryHandler.ITEM });
            _syncFactory.ScopesCreated.Count.ShouldBe(1);
        }

        [Test]
        public async Task When_both_async_registry_and_factory_are_configured_on_execute_async_should_ask_only_the_async_factory()
        {
            // Arrange
            var registryAsync = new QueryHandlerRegistryAsync();
            registryAsync.Register<PipelineScopeAsyncQuery, string, PipelineScopeAsyncQueryHandler>();
            var processor = BuildProcessor(registry: new QueryHandlerRegistry(), registryAsync: registryAsync,
                streamRegistry: null, withAsyncFactory: true);

            // Act
            var result = await processor.ExecuteAsync(new PipelineScopeAsyncQuery(), cancellationToken: TestContext.Current!.Execution.CancellationToken);

            // Assert
            result.ShouldBe(PipelineScopeAsyncQueryHandler.RESULT);
            _asyncFactory.ScopesCreated.Count.ShouldBe(1);
            _syncFactory.ScopesCreated.Count.ShouldBe(0);
        }

        private QueryProcessor BuildProcessor(
            QueryHandlerRegistry registry,
            QueryHandlerRegistryAsync? registryAsync,
            StreamQueryHandlerRegistry? streamRegistry,
            bool withAsyncFactory)
        {
            var decoratorRegistry = new InMemoryDecoratorRegistry();
            var config = new HandlerConfiguration(
                registry, _syncFactory, decoratorRegistry, _decoratorFactory,
                registryAsync, withAsyncFactory ? _asyncFactory : null, decoratorRegistry, _decoratorFactory,
                // Tests that pass no stream registry never execute a stream query, so it is never read.
                streamRegistry!);

            return new QueryProcessor(config, new InMemoryQueryContextFactory());
        }
    }
}
