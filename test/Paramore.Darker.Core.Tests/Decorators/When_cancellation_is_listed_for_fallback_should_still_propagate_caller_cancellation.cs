using System;
using System.Threading;
using System.Threading.Tasks;
using Paramore.Darker.Core.Tests.TestDoubles;
using Paramore.Darker.Policies.Handlers;
using Shouldly;

namespace Paramore.Darker.Core.Tests.Decorators
{
    public class AsyncFallbackExceptionFilterTests
    {
        [Test]
        public async Task When_cancellation_is_listed_for_fallback_should_still_propagate_caller_cancellation()
        {
            // Arrange
            using var caller = new CancellationTokenSource();
            using var policy = CancellationTokenSource.CreateLinkedTokenSource(caller.Token);
            var context = new QueryContext { CallerCancellationToken = caller.Token };
            var decorator = new FallbackPolicyDecoratorAsync<CancellationObservingAsyncQuery, Guid> { Context = context };
            decorator.InitializeFromAttributeParams([typeof(TaskCanceledException)]);
            var handler = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);

            // Act
            var execution = decorator.ExecuteAsync(new CancellationObservingAsyncQuery(),
                (_, _) => handler.Task, (_, _) => Task.FromResult(Guid.Empty), policy.Token);
            caller.Cancel();
            handler.SetCanceled(policy.Token);

            // Assert
            var exception = await Assert.ThrowsExactlyAsync<TaskCanceledException>(() => execution);
            exception!.CancellationToken.ShouldBe(policy.Token);
            context.Bag.ShouldNotContainKey("Fallback_Exception_Cause");
        }

        [Test]
        public async Task When_only_the_policy_token_is_cancelled_should_execute_fallback()
        {
            // Arrange
            var context = new QueryContext { CallerCancellationToken = TestContext.Current!.Execution.CancellationToken };
            var decorator = new FallbackPolicyDecoratorAsync<CancellationObservingAsyncQuery, Guid> { Context = context };
            decorator.InitializeFromAttributeParams([]);
            using var policy = CancellationTokenSource.CreateLinkedTokenSource(context.CallerCancellationToken);
            policy.Cancel();
            var fallbackResult = Guid.NewGuid();

            // Act
            var result = await decorator.ExecuteAsync(new CancellationObservingAsyncQuery(),
                (_, token) => Task.FromCanceled<Guid>(token), (_, _) => Task.FromResult(fallbackResult), policy.Token);

            // Assert
            result.ShouldBe(fallbackResult);
            var cause = context.Bag["Fallback_Exception_Cause"].ShouldBeOfType<TaskCanceledException>();
            cause.CancellationToken.ShouldBe(policy.Token);
        }
    }
}
