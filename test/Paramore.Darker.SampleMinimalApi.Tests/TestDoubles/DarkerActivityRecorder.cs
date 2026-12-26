#region Licence
/* The MIT License (MIT)
Copyright © 2026 Ian Cooper <ian_hammond_cooper@yahoo.co.uk>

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
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

using Paramore.Darker.Observability;

namespace Paramore.Darker.SampleMinimalApi.Tests.TestDoubles;

/// <summary>
/// Records the spans the Darker <see cref="ActivitySource"/> (<c>paramore.darker</c>) finishes while it
/// is alive and that the sample host's OpenTelemetry tracer provider chose to record — the spans its
/// exporter writes to the console.
/// <para>
/// The listener never makes a sampling decision of its own: it asks only for propagation data, so
/// whether a span is recorded is still decided by the host's sampler, and it keeps only spans with
/// <see cref="Activity.Recorded"/> set. A listener that asked for <c>AllDataAndRecorded</c> would
/// force every span to be recorded and exported, and so would pass even when the sample exports nothing.
/// Darker only creates spans when the host has called <c>AddDarkerInstrumentation()</c>; this listener
/// does not register a tracer, so without that call it records nothing.
/// </para>
/// </summary>
public sealed class DarkerActivityRecorder : IDisposable
{
    private readonly ConcurrentQueue<Activity> _stopped = new();
    private readonly ActivityListener _listener;

    public DarkerActivityRecorder()
    {
        _listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == DarkerSemanticConventions.SourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.PropagationData,
            ActivityStopped = activity =>
            {
                if (activity.Recorded)
                    _stopped.Enqueue(activity);
            }
        };
        ActivitySource.AddActivityListener(_listener);
    }

    /// <summary>The Darker spans recorded and finished since this recorder was created.</summary>
    public IReadOnlyList<Activity> Stopped => _stopped.ToList();

    /// <summary>The query span Darker finished for a query of type <typeparamref name="TQuery"/>, if any.</summary>
    public Activity? QuerySpanFor<TQuery>() =>
        Stopped.SingleOrDefault(a => (string?)a.GetTagItem(DarkerSemanticConventions.QueryType) == typeof(TQuery).FullName);

    /// <summary>The database spans finished as children of <paramref name="querySpan"/>.</summary>
    public IReadOnlyList<Activity> DbSpansUnder(Activity querySpan) =>
        Stopped.Where(a => a.Kind == ActivityKind.Client && a.ParentSpanId == querySpan.SpanId).ToList();

    public void Dispose() => _listener.Dispose();
}
