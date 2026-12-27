using System;
using Paramore.Darker.Logging.Attributes;
using Paramore.Darker.Logging.Handlers;
using Shouldly;

namespace Paramore.Darker.Core.Tests.Decorators
{
    public class QueryLoggingDecoratorTests
    {
        [Test]
        public void When_sync_logging_attribute_should_return_sync_decorator_type()
        {
            // Arrange
            var attribute = new QueryLoggingAttribute(1);

            // Act
            var decoratorType = attribute.GetDecoratorType();

            // Assert
            decoratorType.ShouldBe(typeof(QueryLoggingDecorator<,>));
        }

        [Test]
        public void When_async_logging_attribute_should_return_async_decorator_type()
        {
            // Arrange
            var attribute = new QueryLoggingAttributeAsync(1);

            // Act
            var decoratorType = attribute.GetDecoratorType();

            // Assert
            decoratorType.ShouldBe(typeof(QueryLoggingDecoratorAsync<,>));
        }
    }
}
