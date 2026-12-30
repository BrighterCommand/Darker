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
    public class DisposedFactorySyncTests
    {
        [Test]
        public async Task When_another_container_is_disposed_should_still_execute_a_query_first_used_afterwards()
        {
            // Arrange — two live hosts; B resolves its processor last, so the global holds B's logger factory
            var hostA = BuildHost();
            var queryProcessorA = hostA.GetRequiredService<IQueryProcessor>();
            var hostB = BuildHost();
            hostB.GetRequiredService<IQueryProcessor>();

            try
            {
                // Act — dispose B, then run a query whose closed types have never been initialised
                hostB.Dispose();
                var result = queryProcessorA.Execute(new DisposedFactoryQuery<DisposedFactorySyncTag>());

                // Assert — host A is alive, so its query still runs
                result.Value.ShouldBe(DisposedFactorySyncQueryHandler.RESULT);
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
                services.AddTransient<DisposedFactorySyncQueryHandler>();
                services.AddDarker()
                    .AddHandlers(r => r.Register<DisposedFactoryQuery<DisposedFactorySyncTag>, DisposedFactoryResult<DisposedFactorySyncTag>, DisposedFactorySyncQueryHandler>());
                return services.BuildServiceProvider();
            }
        }
    }
}
