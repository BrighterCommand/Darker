using System;
using Microsoft.Extensions.DependencyInjection;
using Paramore.Darker.Extensions.DependencyInjection;
using Paramore.Darker.Extensions.Tests.TestDoubles;
using Shouldly;

namespace Paramore.Darker.Extensions.Tests
{
    public class ScopeProviderRegisteredOnNullServicesTests
    {
        [Test]
        public void When_the_service_collection_is_null_should_throw_naming_the_services_parameter()
        {
            // Arrange
            // Deliberately null: the guard under test must reject it.
            IServiceCollection services = null!;

            // Act
            var exception = Should.Throw<ArgumentNullException>(() => services.AddDarkerScopeProvider<AsyncLocalScopeProvider>());

            // Assert
            exception.ParamName.ShouldBe("services");
        }
    }
}
