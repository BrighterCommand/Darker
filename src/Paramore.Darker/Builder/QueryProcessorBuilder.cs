using System;
using Paramore.Darker.Policies.Handlers;
using Polly.Registry;

namespace Paramore.Darker.Builder
{
    public sealed class QueryProcessorBuilder : INeedHandlers, INeedAQueryContext, IBuildTheQueryProcessor, IQueryProcessorExtensionBuilder
    {
        // Set by the fluent Handlers and QueryContextFactory steps before Build.
        private IHandlerConfiguration _handlerConfiguration = null!;
        private IQueryContextFactory _queryContextFactory = null!;

        public IPolicyRegistry<string>? PolicyRegistry { get; set; }
        public ResiliencePipelineRegistry<string>? ResiliencePipelineRegistry { get; set; }

        private QueryProcessorBuilder()
        {
        }
        
        public static INeedHandlers With()
        {
            return new QueryProcessorBuilder();
        }

        public INeedAQueryContext Handlers(IHandlerConfiguration handlerConfiguration)
        {
            _handlerConfiguration = handlerConfiguration ?? throw new ArgumentNullException(nameof(handlerConfiguration));
            return this;
        }

        public INeedAQueryContext Handlers(IQueryHandlerRegistry handlerRegistry, IQueryHandlerFactory handlerFactory,
            IQueryHandlerDecoratorRegistry decoratorRegistry, IQueryHandlerDecoratorFactory decoratorFactory)
        {
            if (handlerRegistry == null)
                throw new ArgumentNullException(nameof(handlerRegistry));
            if (handlerFactory == null)
                throw new ArgumentNullException(nameof(handlerFactory));
            if (decoratorRegistry == null)
                throw new ArgumentNullException(nameof(decoratorRegistry));
            if (decoratorFactory == null)
                throw new ArgumentNullException(nameof(decoratorFactory));

            _handlerConfiguration = new HandlerConfiguration(
                handlerRegistry,
                handlerFactory,
                decoratorRegistry,
                decoratorFactory);

            return this;
        }

        public INeedAQueryContext Handlers(IQueryHandlerRegistry handlerRegistry, Func<Type, IQueryHandler> handlerFactory,
            Action<Type> decoratorRegistry, Func<Type, IQueryHandlerDecorator> decoratorFactory)
        {
            if (handlerRegistry == null)
                throw new ArgumentNullException(nameof(handlerRegistry));
            if (handlerFactory == null)
                throw new ArgumentNullException(nameof(handlerFactory));
            if (decoratorRegistry == null)
                throw new ArgumentNullException(nameof(decoratorRegistry));
            if (decoratorFactory == null)
                throw new ArgumentNullException(nameof(decoratorFactory));

            _handlerConfiguration = new HandlerConfiguration(
                handlerRegistry,
                new FactoryFuncWrapper(handlerFactory),
                new RegistryActionWrapper(decoratorRegistry),
                new FactoryFuncWrapper(decoratorFactory));
            
            return this;
        }

        public IBuildTheQueryProcessor QueryContextFactory(IQueryContextFactory queryContextFactory)
        {
            _queryContextFactory = queryContextFactory ?? throw new ArgumentNullException(nameof(queryContextFactory));
            return this;
        }

        public IBuildTheQueryProcessor InMemoryQueryContextFactory()
        {
            _queryContextFactory = new InMemoryQueryContextFactory();
            return this;
        }

        public IQueryProcessorExtensionBuilder RegisterDecorator(Type decoratorType)
        {
            _handlerConfiguration.DecoratorRegistry.Register(decoratorType);
            _handlerConfiguration.DecoratorRegistryAsync?.Register(decoratorType);
            return this;
        }

        public IQueryProcessor Build()
        {
            RegisterDefaultDecorators();
            return new QueryProcessor(_handlerConfiguration, _queryContextFactory, policyRegistry: PolicyRegistry, resiliencePipelineProvider: ResiliencePipelineRegistry);
        }

        private void RegisterDefaultDecorators()
        {
            _handlerConfiguration.DecoratorRegistry.Register(typeof(FallbackPolicyDecorator<,>));
            _handlerConfiguration.DecoratorRegistryAsync?.Register(typeof(FallbackPolicyDecoratorAsync<,>));
        }
    }
}