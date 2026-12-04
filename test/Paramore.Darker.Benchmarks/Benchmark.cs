using System;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using Paramore.Darker.Builder;

namespace Paramore.Darker.Benchmarks
{
    public class Benchmark
    {
        private readonly IQueryProcessor _queryProcessor;

        public Benchmark()
        {
            var handlerRegistry = new QueryHandlerRegistry();
            handlerRegistry.Register<BasicSyncQuery, bool, BasicSyncQueryHandler>();
            handlerRegistry.Register(typeof(BasicAsyncQuery), typeof(bool), typeof(BasicAsyncQueryHandler));

            // Activator.CreateInstance(Type) returns null only for Nullable<T>; handlers and decorators are classes.
            _queryProcessor = QueryProcessorBuilder.With()
                .Handlers(handlerRegistry, t => (IQueryHandler)Activator.CreateInstance(t)!, t => {}, t => (IQueryHandlerDecorator)Activator.CreateInstance(t)!)
                .InMemoryQueryContextFactory()
                .Build();
        }

        [Benchmark]
        public void BasicSyncQuery()
        {
            _queryProcessor.Execute(new BasicSyncQuery());
        }

        [Benchmark]
        public async Task BasicAsyncQuery()
        {
            await _queryProcessor.ExecuteAsync(new BasicAsyncQuery());
        }
    }
}