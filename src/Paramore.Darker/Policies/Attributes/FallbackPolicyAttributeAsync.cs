using System;
using System.Linq;
using Paramore.Darker.Policies.Handlers;

namespace Paramore.Darker.Policies.Attributes
{
    /// <summary>
    /// Runs the async fallback for the configured exception types, or for any exception when none are configured.
    /// An <see cref="OperationCanceledException"/> propagates when the caller's token is cancelled,
    /// even if its type is explicitly configured.
    /// </summary>
    [AttributeUsage(AttributeTargets.Method)]
    public sealed class FallbackPolicyAttributeAsync : QueryHandlerAttributeAsync
    {
        private readonly Type[] _exceptions;

        public FallbackPolicyAttributeAsync(int step, params Type[] exceptions) : base(step)
        {
            _exceptions = exceptions;
        }

        public override object[] GetAttributeParams()
        {
            return _exceptions.Cast<object>().ToArray();
        }

        public override Type GetDecoratorType()
        {
            return typeof(FallbackPolicyDecoratorAsync<,>);
        }
    }
}
