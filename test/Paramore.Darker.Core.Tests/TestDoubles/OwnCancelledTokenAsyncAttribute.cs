using System;

namespace Paramore.Darker.Core.Tests.TestDoubles
{
    [AttributeUsage(AttributeTargets.Method)]
    internal sealed class OwnCancelledTokenAsyncAttribute : QueryHandlerAttributeAsync
    {
        public OwnCancelledTokenAsyncAttribute(int step) : base(step) { }

        public override object[] GetAttributeParams() => [];

        public override Type GetDecoratorType() => typeof(OwnCancelledTokenAsyncDecorator<,>);
    }
}
