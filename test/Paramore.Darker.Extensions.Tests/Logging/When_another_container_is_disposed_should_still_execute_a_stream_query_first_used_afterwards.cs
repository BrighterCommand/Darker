using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Paramore.Darker.Extensions.DependencyInjection;
using Paramore.Darker.Extensions.Tests.TestDoubles;
using Paramore.Darker.Logging;
using Shouldly;

namespace Paramore.Darker.Extensions.Tests.Logging
{
    // Re-points the process-global ApplicationLogging.LoggerFactory, so it must not overlap other tests.
    [NotInParallel]
    public class DisposedFactoryStreamTests
    {
        [Test]
        public async Task When_another_container_is_disposed_should_still_execute_a_stream_query_first_used_afterwards()
        {
            // Arrange — two live hosts; B resolves its processor last, so the global holds B's logger factory
            var hostA = BuildHost();
            var queryProcessorA = hostA.GetRequiredService<IQueryProcessor>();
            var hostB = BuildHost();
            hostB.GetRequiredService<IQueryProcessor>();

            try
            {
                // Act — dispose B, then stream a query whose closed types have never been initialised
                hostB.Dispose();
                var items = new System.Collections.Generic.List<DisposedFactoryResult<DisposedFactoryStreamTag>>();
                await foreach (var item in queryProcessorA.ExecuteStream(
                    new DisposedFactoryStreamQuery<DisposedFactoryStreamTag>(), cancellationToken: TestContext.Current!.Execution.CancellationToken))
                    items.Add(item);

                // Assert — host A is alive, so its stream still runs
                items.Single().Value.ShouldBe(DisposedFactoryStreamQueryHandler.ITEM);
            }
            finally
            {
                // The factory is process-global; put back the one Initializer pinned, then release A
                ApplicationLogging.LoggerFactory = Initializer.Factory;
                hostA.Dispose();
            }

            static ServiceProvider BuildHost()
            {
                var services = new ServiceCollection();
                services.AddLogging();
                services.AddTransient<DisposedFactoryStreamQueryHandler>();
                services.AddDarker()
                    .AddStreamHandlers(r => r.Register<DisposedFactoryStreamQuery<DisposedFactoryStreamTag>, DisposedFactoryResult<DisposedFactoryStreamTag>, DisposedFactoryStreamQueryHandler>());
                return services.BuildServiceProvider();
            }
        }
    }
}
