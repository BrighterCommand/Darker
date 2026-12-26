using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace Paramore.Darker.Core.Tests.TestDoubles
{
    internal sealed class StreamReleaseFaultHandler
        : IStreamQueryHandler<StreamReleaseFaultQuery, StreamReleaseFaultItem>, IRecordsAsyncDisposal, IAsyncDisposable
    {
        public const string ITEM = "survived-stream-release-faults";

        private readonly FaultingAsyncDisposal _disposal;

        public StreamReleaseFaultHandler(Exception fault) => _disposal = new FaultingAsyncDisposal(fault);

        public IQueryContext Context { get; set; } = null!;

        public int DisposeAsyncCount => _disposal.Count;

        [FaultOnDisposeStream(step: 1)]
        [FaultOnDisposeStream(step: 2)]
        public async IAsyncEnumerable<StreamReleaseFaultItem> ExecuteAsync(
            StreamReleaseFaultQuery query, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.Yield();
            yield return new StreamReleaseFaultItem(ITEM);
            yield return new StreamReleaseFaultItem(ITEM);
        }

        public ValueTask DisposeAsync() => _disposal.DisposeAsync();
    }
}
