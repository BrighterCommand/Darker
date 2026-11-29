# Bugfix: Record stream enumeration failures on the query span

**Linked Issue**: [#420](https://github.com/BrighterCommand/Darker/issues/420)
**Status**: Verified
**Baseline**: Upstream `master` at `56bcb74`.

## Symptom

When a stream handler or decorator yields items and then throws, the exception reaches the
consumer, but the query span ends with `Ok`, without an exception event or `error.type`.
Expected: the query span records the producer failure and ends with `Error`.

## Suspected Location

- `src/Paramore.Darker/QueryProcessor.cs`: `ExecuteStream` enumeration and cleanup.
- `src/Paramore.Darker/PipelineBuilder.cs`: `BuildStream` returns deferred handler/decorator delegates.
- `src/Paramore.Darker/Observability/DarkerTracer.cs`: `AddExceptionToSpan` and `EndSpan`.

## Root-Cause Hypothesis

The pipeline-build catch handles `BuildStream`, while deferred execution fails during later
enumeration. The enumeration block has a span-ending `finally` but no exception recording,
so `EndSpan` promotes the span's unchanged `Unset` status to `Ok`.

## Confirmed Root Cause

Confirmed by code trace and executable regressions. On the baseline:

1. `QueryProcessor.cs:177-179` creates the query span and attaches it to the context.
2. `:184-191` builds the stream pipeline and records build failures only.
3. `PipelineBuilder.cs:384-406` returns the deferred handler/decorator pipeline.
4. `QueryProcessor.cs:192-197` enumerates and yields without calling `AddExceptionToSpan` on failure.
5. `DarkerTracer.cs:166-167` changes the still-unset span status to `Ok`.

`yield return` cannot appear inside a try block that has a catch, so recording the failure
requires separate exception boundaries around the stream operations.

## Evidence

The handler, decorator and cancellation regressions initially failed at the expected span-status
assertion: actual `Ok`, expected `Error`. Propagation, partial results, handler release and caller
activity restoration assertions passed before that failure.

Production-readiness review also reproduced missing error recording for enumerator acquisition,
`Current`, asynchronous disposal on normal completion, and asynchronous disposal on early exit.
A MoveNext-only catch was therefore insufficient for the complete enumeration lifecycle.

Named mutation: **remove stream exception recording while preserving rethrows and cleanup**.
All eight focused regressions fail at the expected status assertion under this mutation.
The reviewed implementation was restored before final validation.

## Scope Notes

- Record producer failures during invocation/acquisition, advancement/current-item access, and disposal.
- Record cancellation errors consistently with existing `Execute` and `ExecuteAsync` catch-all handlers.
  Cancellation still propagates with its token; its query span now reports `Error` rather than `Ok`.
- Preserve partial results, exception identity, lazy enumeration, cancellation forwarding and
  `ConfigureAwait(false)` on asynchronous producer operations.
- Dispose the enumerator before ending the query span, then dispose the pipeline. Preserve the
  existing pipeline-release policy, which isolates release failures from query execution.
- Successful early consumer exit still releases the pipeline and ends its span once.
- Consumer-body exceptions remain outside the producer's execution boundary.
- No sync/async, public API, dependency, tracer implementation or target-framework changes.

## Regression Test

`test/Paramore.Darker.Core.Tests/When_stream_handler_throws_during_enumeration_should_record_the_failure_on_the_query_span.cs`
contains `StreamEnumerationFailureTracingTests`, sharing the real tracer/listener setup.

Eight cases cover handler failure after partial results, decorator failure after asynchronous
suspension, cancellation, acquisition failure, failure before the first item, `Current` failure,
normal disposal failure and disposal failure on early exit. They assert `Error`, exactly one
exception event with matching type/message, `error.type`, original exceptions, caller activity
restoration, handler release once and enumerator disposal counts where applicable.

New doubles live in `TestDoubles/`. Tracing cases use the `DarkerActivitySource` collection.
Existing successful, early-break, repeated-enumeration, no-tracer, logging, resilience,
pipeline-build and lifetime/disposal tests remain green.

## Fix

`QueryProcessor.ExecuteStream` manually enumerates the stream. Acquisition, advancement/`Current`
and disposal each have an exception-recording catch followed by a bare rethrow. `yield return`
stays outside those catch-bearing try blocks. Enumerator disposal is awaited in a `finally`;
the existing enclosing finally blocks end the span and release the pipeline.

## Validation

- Full solution-filter suite on .NET 10: **689 passed, 0 failed, 0 skipped**, across nine projects.
- Core suite on .NET 9: **408 passed, 0 failed, 0 skipped**.
- Library builds for `netstandard2.0` and .NET 8: passed with zero errors.
- All eight focused cases detect the exception-recording mutation; the mutation is reverted.
- `git diff --check`: clean.

The full .NET 10 command is:

```sh
dotnet test Darker.Filter.slnf -c Release \
  -p:TargetFrameworks=net10.0 -p:TargetFramework=net10.0
```

The core .NET 9 command selects `test/Paramore.Darker.Core.Tests/Paramore.Darker.Core.Tests.csproj`
and `-p:TargetFrameworks=net9.0`. Compatibility builds select the core library project with
`-p:TargetFrameworks=netstandard2.0` or `-p:TargetFrameworks=net8.0`.

Validation limit: the .NET 8 runtime and .NET 11 SDK/runtime are unavailable locally. The .NET 8
target was compiled but not executed; .NET 11 was not compiled or executed. Framework overrides
are command-line options only; project targets are unchanged.
