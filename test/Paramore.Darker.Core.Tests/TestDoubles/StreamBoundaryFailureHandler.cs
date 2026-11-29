#region Licence

/* The MIT License (MIT)
Copyright © 2026 Irakli Gabisonia <irakli.gabisonia94@gmail.com>

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in
all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
THE SOFTWARE. */

#endregion

#nullable enable

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Paramore.Darker.Core.Tests.TestDoubles;

internal sealed class StreamBoundaryFailureHandler(StreamFaultStage faultStage, Exception failure)
    : IStreamQueryHandler<StreamTestQuery, string>
{
    public IQueryContext Context { get; set; } = null!;

    public int EnumeratorDisposeCount { get; private set; }

    public IAsyncEnumerable<string> ExecuteAsync(StreamTestQuery query, CancellationToken cancellationToken = default)
        => new FaultingEnumerable(this, faultStage, failure);

    private sealed class FaultingEnumerable(
        StreamBoundaryFailureHandler handler, StreamFaultStage faultStage, Exception failure)
        : IAsyncEnumerable<string>, IAsyncEnumerator<string>
    {
        private bool yielded;

        public IAsyncEnumerator<string> GetAsyncEnumerator(CancellationToken cancellationToken = default)
        {
            if (faultStage == StreamFaultStage.GetAsyncEnumerator) throw failure;
            return this;
        }

        public string Current => faultStage == StreamFaultStage.Current ? throw failure : "first";

        public async ValueTask<bool> MoveNextAsync()
        {
            await Task.Yield();
            if (faultStage == StreamFaultStage.MoveNextAsync) throw failure;
            if (yielded) return false;
            yielded = true;
            return true;
        }

        public async ValueTask DisposeAsync()
        {
            await Task.Yield();
            handler.EnumeratorDisposeCount++;
            if (faultStage == StreamFaultStage.DisposeAsync) throw failure;
        }
    }
}
