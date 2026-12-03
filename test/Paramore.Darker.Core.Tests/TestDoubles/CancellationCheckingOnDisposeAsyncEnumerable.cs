using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Paramore.Darker.Core.Tests.TestDoubles
{
    /// <summary>
    /// Yields one item without observing the token, then checks the token in DisposeAsync, so a caller cancellation
    /// surfaces only when the stream's enumerator is disposed.
    /// </summary>
    internal sealed class CancellationCheckingOnDisposeAsyncEnumerable : IAsyncEnumerable<string>, IAsyncEnumerator<string>
    {
        private CancellationToken _cancellationToken;
        private bool _yielded;

        public string Current => "item-1";

        public IAsyncEnumerator<string> GetAsyncEnumerator(CancellationToken cancellationToken = default)
        {
            _cancellationToken = cancellationToken;
            return this;
        }

        public ValueTask<bool> MoveNextAsync()
        {
            var moved = !_yielded;
            _yielded = true;
            return new ValueTask<bool>(moved);
        }

        public ValueTask DisposeAsync()
        {
            _cancellationToken.ThrowIfCancellationRequested();
            return default;
        }
    }
}
