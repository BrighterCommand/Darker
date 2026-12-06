using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Paramore.Darker.Extensions.DependencyInjection;
using Paramore.Darker.Logging;
using Shouldly;
using Xunit;

namespace Paramore.Darker.Extensions.Tests.Logging
{
    [Collection("DarkerHostBootstrap")]
    public class NoLoggerFactoryRegisteredTests
    {
        [Fact]
        public void When_the_container_registers_no_logger_factory_should_fall_back_to_the_null_logger_factory()
        {
            // Arrange — a bare container: no AddLogging(), no ILoggerFactory
            var previousFactory = ApplicationLogging.LoggerFactory;
            var services = new ServiceCollection();
            services.AddDarker();
            using var provider = services.BuildServiceProvider();

            try
            {
                // Act — resolving IQueryProcessor adopts the container's logger factory
                provider.GetRequiredService<IQueryProcessor>();

                // Assert — the global falls back to a no-op factory, so static loggers can still be created
                ApplicationLogging.LoggerFactory.ShouldBeSameAs(NullLoggerFactory.Instance);
            }
            finally
            {
                // The factory is process-global; leave it as the other tests found it
                ApplicationLogging.LoggerFactory = previousFactory;
            }
        }
    }
}
