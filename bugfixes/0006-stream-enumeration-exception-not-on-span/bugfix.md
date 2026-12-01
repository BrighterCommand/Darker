# Bugfix: ExecuteStream does not record enumeration-time exceptions on the query span

**Linked Issue**: #420
**Status**: Verified

## Symptom
On `QueryProcessor.ExecuteStream`, an exception thrown **while the stream is being enumerated** is not recorded on the query
span. It can come from the stream handler's iterator body or from a stream decorator's `MoveNextAsync`. The span is still
stopped, but `DarkerTracer.EndSpan` promotes its `Unset` status to `Ok`. So the exported span looks successful: status `Ok`, no
`exception` event, no `error.type` tag. The exception itself still reaches the consumer unwrapped.

`Execute` and `ExecuteAsync` call `AddExceptionToSpan` in their invocation catch blocks. Since #415 / PR #418, `ExecuteStream`
also does this when the pipeline fails to **build**. Only the enumeration phase is missed.

This was found by code trace while confirming #415. It has not been reproduced at runtime, so it is a hypothesis.

## Suspected Location
Verified on master `56bcb74`. `QueryProcessor.cs` has not changed since `6e9a163`, so the issue's line numbers for it still hold.
The `DarkerTracer` line numbers have moved.

- `src/Paramore.Darker/QueryProcessor.cs`
  - `:163-200`: `ExecuteStream`, an `async IAsyncEnumerable<TResult>` iterator.
  - `:177`: creates the span. `:182-191`: the build try/catch from #415 (`AddExceptionToSpan` + `EndSpan` + `throw` at `:186-190`).
  - **`:192-197`: the enumeration block has no catch:**
    ```csharp
    try
    {
        await foreach (var item in entryPoint(query, cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return item;
    }
    finally { _tracer?.EndSpan(span); }
    ```
  - `:172` / `:199`: the outer `try { … } finally { await pipelineBuilder.DisposeAsync() }`.
  - For comparison, these catch blocks record the failure with `AddExceptionToSpan`, then log it at Information:
    - sync `:89-108`: the `TargetInvocationException` catch at `:93-98`, and a general `catch (Exception ex)` at `:99-104`;
    - async `:139-159`: catches at `:144-149` and `:150-155`.
- `src/Paramore.Darker/Observability/DarkerTracer.cs`
  - `EndSpan` `:161`: the `Unset`→`Ok` promotion is at **`:166-167`**, `span.Stop()` at `:173`, `Activity.Current = previous` at `:176`.
  - `AddExceptionToSpan` `:136-158`: `SetStatus(Error)` at `:140`, the exception event at `:142-155`, `error.type` at `:157`.
- Prior art: `src/Paramore.Darker/Logging/Handlers/StreamQueryLoggingDecorator.cs:56-91` already uses a manual loop. It works like this:
  - `GetAsyncEnumerator` at `:58` and an `ExceptionDispatchInfo fault` at `:59`.
  - Only `MoveNextAsync` sits inside the `try` (`:65-68`).
  - The catch is `catch (Exception ex) when (ex is not OperationCanceledException)` (`:69`). It logs at Error, captures the
    exception (`:74`) and `break`s.
  - `yield return` is outside the inner `try` (`:80`).
  - The `finally` disposes the enumerator (`:83-89`), then `fault?.Throw()` (`:91`).
  - Unlike `ExecuteStream`, it does not use `ConfigureAwait(false)`.

## Root-Cause Hypothesis
**Primary (falsifiable):**
- An exception raised from the inner enumerator's `MoveNextAsync`, inside the `await foreach` at `QueryProcessor.cs:194`, leaves
  the `try` at `:192` only through its `finally`.
- `AddExceptionToSpan` is never called, so the span's status is still `Unset` when `EndSpan` runs (`:197`).
- `EndSpan` promotes it to `Ok` (`DarkerTracer.cs:166-167`) and stops it.

The gap is structural. C# forbids `yield return` inside a `try` that has a `catch` (CS1626), so the sync/async catch shape cannot
simply be copied here.

**Expected observable** (real `DarkerTracer`, `AllData` `ActivityListener`, and `FaultingStreamHandler`, which yields 2 items and
then throws `InvalidOperationException`):
- exactly one completed span, with `Status == Ok`;
- no `exception` event and no `error.type` tag;
- the consumer still receives `InvalidOperationException` after 2 items. That part is already asserted, without a tracer, by
  `When_stream_handler_throws_during_enumeration_should_surface_original_exception`.

**Suggested fix shape (from the issue): UNVERIFIED, to be proven or refuted in /bugfix:confirm.**
- Replace the `await foreach` with a manual `GetAsyncEnumerator` / `MoveNextAsync` loop modelled on
  `StreamQueryLoggingDecorator.cs:56-91`.
- Put only `MoveNextAsync` inside a try/catch that calls `AddExceptionToSpan`, capturing the exception with `ExceptionDispatchInfo`.
- Dispose the enumerator in a `finally`, then rethrow. Keep `EndSpan` in the existing `finally`.

**Related facts for confirm:**
- **Pipeline disposal on throw looks correct today.**
  - The inner `finally` (`:197`) ends the span. The outer `finally` (`:199`) then awaits `pipelineBuilder.DisposeAsync()`.
  - A fault during release is logged, never thrown, so it does not mask the handler's exception. This is covered by
    `When_the_handler_throws_mid_stream_and_its_release_also_faults_on_execute_stream_should_surface_the_handlers_exception`.
  - A fix must keep this order: dispose the enumerator, then end the span, then dispose the pipeline.
- **`Activity.Current` on the stream path.**
  - `CreateQuerySpan` (`DarkerTracer.cs:64`) and `EndSpan` (`:176`) write `Activity.Current` inside the async iterator.
  - `Activity.Current` is AsyncLocal, and the iterator restores the caller's execution context at each `MoveNextAsync` boundary. So
    neither write reaches the consumer, which keeps its own activity because of that restoration (see #415's `bugfix.md`).
  - Not verified: whether the query span is still `Activity.Current` inside the iterator on the second and later `MoveNextAsync`
    calls. That is out of scope for #420.
- **Out of the hypothesis:**
  - An exception thrown in the consumer's own loop body never enters the iterator, so it should stay unrecorded. Catching only
    around `MoveNextAsync` keeps that.
  - An exception from the inner enumerator's `DisposeAsync` is not recorded today either. Whether that is in scope is open.

### Open questions for confirm
1. **Should `OperationCanceledException` be recorded as `Error` on the stream span?**
   - Sync and async record it: their general catches at `:99` and `:150` have no filter.
   - `StreamQueryLoggingDecorator.cs:69` excludes it.
   - Today a cancelled stream ends `Ok`. `When_stream_cancelled_mid_enumeration_should_stop_and_throw_OperationCanceledException`
     uses no tracer, so it does not pin the span status.
2. **Logging:** should the stream path also call `LogInformation(ex, …)` as sync (`:102`) and async (`:153`) do, or only record
   the exception on the span?
3. **`TargetInvocationException`:** stream exceptions already come out of `MoveNextAsync` unwrapped. Confirm that no unwrapping
   branch is needed.
4. **Dispose-time faults:** should an exception from the inner enumerator's `DisposeAsync` be recorded on the span?
5. **Runtime repro:** none yet. Probe or write a red test with a real `DarkerTracer` and `FaultingStreamHandler`.

**Must keep working:**
- `When_stream_consumer_breaks_early_should_release_pipeline_and_end_span_once` (ends the span exactly once)
- `When_the_stream_pipeline_fails_to_build_should_end_the_span_with_error_and_restore_activity_current`
- `When_no_stream_handler_registered_should_throw_ConfigurationException_on_first_move_next`
- `When_stream_handler_throws_during_enumeration_should_surface_original_exception`
- `When_stream_cancelled_mid_enumeration_should_stop_and_throw_OperationCanceledException`
- `When_the_handler_throws_mid_stream_and_its_release_also_faults_on_execute_stream_should_surface_the_handlers_exception`
- `Decorators/When_stream_faults_after_first_item_should_not_retry`
- `Logging/When_stream_faults_during_enumeration_should_record_exception_in_logging_decorator`

**Doubles and patterns for the regression test:**
- `test/Paramore.Darker.Core.Tests/TestDoubles/FaultingStreamHandler.cs` already exists. It yields `item-1` and `item-2`, then
  throws `InvalidOperationException(ExceptionMessage)`.
- `LoggedFaultingStreamHandler.cs` is the same handler with `[StreamQueryLogging(1)]`, for a variant with a decorator in the path.
- No stream decorator double throws during enumeration.
- The closest template is `When_the_stream_pipeline_fails_to_build_should_end_the_span_with_error_and_restore_activity_current.cs`.
  `When_stream_consumer_breaks_early_should_release_pipeline_and_end_span_once.cs` has the `CreateListener` helper.

## Confirmed Root Cause
**Verdict: CONFIRMED** (by a runtime probe and a code trace).

In `ExecuteStream`, the enumeration block (`src/Paramore.Darker/QueryProcessor.cs:192-197`) is
`try { await foreach … yield return item; } finally { _tracer?.EndSpan(span); }`. It has no catch, and it cannot have one
(CS1626). An exception from the inner enumerator's `MoveNextAsync` therefore leaves through the `finally` only.
- `EndSpan` sees `Status == Unset`, promotes it to `Ok` (`DarkerTracer.cs:166-167`) and stops the span (`:173`).
- No `exception` event and no `error.type` tag are written. Only `AddExceptionToSpan` writes them (`DarkerTracer.cs:140-157`).
- Nothing else in the stream path records the exception on the query span:
  - The pipeline sink and decorator lambdas (`PipelineBuilder.cs:387-403`) only write step events.
  - `StreamQueryLoggingDecorator` only logs.
  - `UseResiliencePipelineStreamHandler` has no tracer calls.
  - The DB-span decorators are sync and async only, and they record on their own DB span.

## Evidence
- [x] **Red repro (runtime probe).** This was a scratch console app, not committed. It used a real `DarkerTracer`, an `AllData`
  listener and a caller `Activity`, and ran against `56bcb74`:
  ```
  FAULT  (iterator yields 1 item then throws InvalidOperationException)
    caught InvalidOperationException; stopped=1; status=Ok events=[FaultH] error.type=<null>; Activity.Current is caller
  CANCEL (token cancelled mid-enumeration)
    caught TaskCanceledException;     stopped=1; status=Ok events=[CancelH] error.type=<null>; Activity.Current is caller
  EAGER  (non-iterator ExecuteAsync throws ArgumentException before returning)
    caught TargetInvocationException (inner ArgumentException); stopped=1; status=Ok error.type=<null>
  ```
  The assertions that fail today are `span.Status.ShouldBe(Error)`, `Events.Any(e => e.Name == "exception")` and
  `GetTagItem(ErrorType)`.
- [x] **Code trace:**
  1. The `ExecuteStream` iterator body runs on the consumer's first `MoveNextAsync` (`:163`).
  2. The span is created with status `Unset` (`:177` → `DarkerTracer.cs:47-90`).
  3. `BuildStream` runs inside the #415 build catch (`:182-191`), which covers build only.
  4. The sink (`PipelineBuilder.cs:387-391`) calls `executeMethodInfo.Invoke`. For an iterator handler this only creates the
     iterator, and nothing is caught or unwrapped.
  5. The handler's iterator throws from the inner `MoveNextAsync` at `:194`.
  6. Only `finally { EndSpan }` runs (`:197`), and the status becomes `Ok`.
  7. The outer `finally` disposes the pipeline (`:199`). The exception then reaches the consumer unwrapped.

  Routing the fault through `LoggedFaultingStreamHandler`, so the logging decorator is in the path, gives the same result.

**Suggested-fix assessment: CONFIRMED, with refinements.** The manual `GetAsyncEnumerator` / `MoveNextAsync` loop is the right
shape.
- `try { moved = await enumerator.MoveNextAsync().ConfigureAwait(false); } catch (Exception ex) { AddExceptionToSpan; throw; }`
  is legal inside an iterator, because no `yield` sits in that `try`.
  - `throw;` keeps the original stack, so `ExceptionDispatchInfo`/`break` is not needed. That pattern also works.
- Keep `ConfigureAwait(false)` on both `MoveNextAsync` and `DisposeAsync`. The prior art leaves it out.
- Pass `cancellationToken` to `GetAsyncEnumerator` in place of `.WithCancellation`.
- Nest the blocks so the order stays: dispose the enumerator, then `EndSpan`, then dispose the pipeline. Early `break` still ends
  the span once.
- `ExecuteStream` must stay an iterator, so the missing-handler `ConfigurationException` still appears lazily.
- No `ConfigurationException` is added or changed, so `ValidatePipelines` is unaffected.

## Scope Notes
1. **Cancellation ends `Ok` today.** Sync and async record `OperationCanceledException` as `Error` and log it at Information,
   because their catches at `QueryProcessor.cs:99`/`:150` have no filter. `StreamQueryLoggingDecorator.cs:69` excludes OCE from its
   Error *log*, which is a different concern. Recording OCE on the stream span changes observable output: a cancelled stream's span
   goes from `Ok` to `Error`.
2. **Logging parity.** Sync and async call `_logger.LogInformation(ex, "An exception was thrown during … pipeline execution")`
   (`:102`, `:153`). The stream path never logs at the processor level.
3. **Eager (non-iterator) handler throw, probed.**
   - A handler whose `ExecuteAsync` throws before it returns an enumerable is invoked by reflection at the sink
     (`PipelineBuilder.cs:390`), so the consumer receives a `TargetInvocationException`. The span also ends `Ok`.
   - Calling `entryPoint(...)` / `GetAsyncEnumerator` inside the recorded region would at least record it, as a
     `TargetInvocationException`.
   - Unwrapping it to match sync/async (`PipelineBuilder.cs:96,159,201,224`) changes the exception type the consumer sees. That is
     a separate defect.
4. **Faults from the enumerator's `DisposeAsync`** do reach the consumer after normal completion or an early break. Examples are a
   handler `finally` that throws, or the resilience decorator's `await using` (`UseResiliencePipelineStreamHandler.cs:113`). The span
   says `Ok` in those cases. This is the same class of defect.
   - Wrapping the dispose in a catch that calls `AddExceptionToSpan` and rethrows is legal and cheap.
   - After a `MoveNextAsync` fault, a compiler-generated iterator's dispose does nothing, so the exception is not recorded twice.
   - **This holds only for compiler-generated iterators** (correction from the #423 review). If a hand-written enumerator faults
     in `MoveNextAsync` and then also throws from `DisposeAsync`, both exceptions are recorded on the span. The dispose exception
     replaces the original for the caller, which is ordinary C# `finally` behaviour and was also true of the old `await foreach`.
     This is accepted as an edge case and not changed.
5. No stream DB-span decorator exists, and no other stream site ends a span. `FakeQueryProcessor.ExecuteStream` has no tracer.

### Scope decisions (user, at the Confirm gate, 2026-11-26)
The diagnosis was approved, and the fix scope was **widened** to cover all of the following on `ExecuteStream`:
1. **Mid-stream fault.** The query span ends with `Error`, an `exception` event and `error.type`. This is the core #420 defect.
2. **`OperationCanceledException` is recorded as `Error`.** The catch has no filter, matching sync and async. A cancelled stream's
   span changes from `Ok` to `Error`.
3. **`LogInformation(ex, …)`** is called in the new catch, matching sync (`:102`) and async (`:153`).
4. **Eager (non-iterator) handler throw.** `entryPoint(...)` and `GetAsyncEnumerator` move into the recorded region, so the span ends
   `Error`.
5. **Enumerator `DisposeAsync` fault.** It is recorded on the span and rethrown.
6. **`TargetInvocationException` from an eager handler throw is unwrapped**, so the consumer sees the original exception (via
   `ExceptionDispatchInfo`), as on sync and async. This changes the exception type the consumer sees for this case.

Each of these needs a regression test.

## Regression Test
Six tests, all in `test/Paramore.Darker.Core.Tests/`. Each was approved at the gate and observed RED on net8.0–net11.0 against `56bcb74`:

| # | Scope | Test file (class) | RED failure |
|---|-------|-------------------|-------------|
| 1 | mid-stream fault | `When_a_stream_handler_throws_during_enumeration_should_end_the_span_with_error.cs` (`StreamEnumerationFaultTracingTests`) | `span.Status` should be `Error` but was `Ok` |
| 2 | cancellation | `When_a_stream_is_cancelled_during_enumeration_should_end_the_span_with_error.cs` (`StreamCancellationTracingTests`) | `span.Status` should be `Error` but was `Ok` |
| 3 | logging | `When_a_stream_handler_throws_during_enumeration_should_log_the_exception_at_information.cs` (`StreamEnumerationFaultLoggingTests`) | Information entries carrying the thrown exception: should be 1 but was 0 |
| 4 | eager throw → span | `When_a_stream_handler_throws_before_returning_the_stream_should_end_the_span_with_error.cs` (`StreamEagerFaultTracingTests`) | `span.Status` should be `Error` but was `Ok` |
| 5 | dispose fault | `When_a_stream_faults_while_its_enumerator_is_disposed_should_end_the_span_with_error.cs` (`StreamDisposeFaultTracingTests`) | `span.Status` should be `Error` but was `Ok` |
| 6 | eager throw → unwrap | `When_a_stream_handler_throws_before_returning_the_stream_should_surface_the_original_exception.cs` (`StreamEagerFaultUnwrappingTests`) | should be of type `ArgumentException` but was `TargetInvocationException` |

What the tests assert:
- Tests 1, 2 and 5 also check that the consumer still receives the exception unchanged and that exactly one span is stopped.
- Test 4 expects `error.type == ArgumentException`, the inner exception. That matches sync, which records `ex.InnerException`
  (`QueryProcessor.cs:95`).
- Test 6 also checks that the stack trace names the handler, which pins `ExceptionDispatchInfo`-style rethrow.

New doubles in `TestDoubles/`, one type per file:
- `EagerlyFaultingStreamQuery`, `EagerlyFaultingStreamHandler`: the handler is not an iterator. `ExecuteAsync` throws `ArgumentException`.
- `DisposeFaultingStreamQuery`, `DisposeFaultingStreamHandler`, `DisposeFaultingAsyncEnumerable`: the stream yields one item,
  completes, then `DisposeAsync` throws.

Tests 1 and 3 reuse the existing `FaultingStreamHandler`, and test 2 reuses `MultiItemStreamHandler`.

## Fix
**Summary:** `ExecuteStream` now records every stream fault on the query span and logs it at Information. A handler that throws
before returning its stream now has its `TargetInvocationException` unwrapped at the stream sink.

- `src/Paramore.Darker/QueryProcessor.cs`, `ExecuteStream`:
  - The `await foreach` is replaced by a manual loop. `yield return` stays inside `try`/`finally` blocks that have no catch.
  - Each step that can fault goes through a private helper that calls `RecordStreamFault` (`AddExceptionToSpan` +
    `LogInformation`) and then `throw;`:
    - `GetStreamEnumerator` covers `entryPoint(...)` and `GetAsyncEnumerator(cancellationToken)`;
    - the read step (`MoveNextAsync` and the read of `Current`). It sits inline in the loop, not in a helper (see *Review of #423*);
    - `DisposeStreamAsync`.
  - The ordering is unchanged: dispose the enumerator, then `EndSpan`, then dispose the pipeline. `ConfigureAwait(false)` is kept.
  - None of the catches has a filter, so `OperationCanceledException` is recorded too, as on sync and async.
- `src/Paramore.Darker/PipelineBuilder.cs`, the `BuildStream` sink: `executeMethodInfo.Invoke` now unwraps
  `TargetInvocationException` with `ExceptionDispatchInfo.Capture(inner).Throw()`, as the sync and async sinks do
  (`PipelineBuilder.cs:96`).
  - Unwrapping at the sink rather than in `QueryProcessor` means stream decorators (logging, resilience) also see the original
    exception, as they do on sync and async.
  - The sink comment is updated.

**Behaviour changes, called out:**
- A cancelled stream's span ends `Error`, not `Ok`.
- A handler that throws before returning its stream now surfaces the original exception, not `TargetInvocationException`.
- Every stream fault is now logged at Information.

No `ConfigurationException` was added or changed, so `ValidatePipelines` is unaffected.

**Targeted result:** all six regression tests pass on net8.0, net9.0, net10.0 and net11.0. `src/Paramore.Darker` also builds for
`netstandard2.0`.

### Follow-up from #422
#422 was a parallel PR for #420 by an outside contributor (Irakli Gabisonia). We kept our PR, #423, and took four things from
#422. Each commit credits them with `Co-authored-by`.

1. **A fault from `Current` (fix, `24ca3c7`).** Our loop read `enumerator.Current` at the `yield`, outside every recorded step. A
   hand-written enumerator whose `Current` threw therefore still ended the span `Ok`.
   - `MoveNextStreamAsync` became `ReadNextStreamItemAsync`, which returns `(Moved, Item)` and reads `Current` inside the catch. It was later inlined by `8dbc9b0`.
   - New test: `When_reading_the_current_stream_item_throws_should_end_the_span_with_error`. It was RED (`Ok`) before the change.
   - New doubles: `CurrentFaultingStreamQuery`, `CurrentFaultingStreamHandler`, `CurrentFaultingAsyncEnumerable`.
2. **A dispose fault on early consumer exit (test, `4fe7bf5`).** Test:
   `When_a_stream_faults_while_its_enumerator_is_disposed_on_early_exit_should_end_the_span_with_error`. It passed on arrival, and
   removing the recording from `DisposeStreamAsync` turned it RED.
3. **Stricter assertions (test, `947ca8e`).** Tests 1, 2, 4 and 5 now require exactly one `exception` event, and that the handler
   is released once (`RecordingHandlerFactory`). Each check turned RED under a mutation:
   - recording each fault twice gave "should have single item but had 2";
   - skipping the pipeline's `DisposeAsync` gave "ReleaseCount should be 1".
4. **A stream decorator faulting mid-stream (test, `736c109`).** Test:
   `When_a_stream_decorator_throws_during_enumeration_should_end_the_span_with_error`. It passed on arrival, and removing the
   recording from `ReadNextStreamItemAsync` turned it RED.
   - New doubles: `FaultingStreamAttribute`, `FaultingStreamDecorator<,>`, `HandlerWithFaultingStreamDecorator`.

We did not take #422's `StreamFaultStage` theory, because the repo keeps one behaviour per test file. We also did not take its
`OperationCanceledException.CancellationToken` assertion, which tests token flow and is outside this fix.

**Final result:** full suite 2,760 passed, 0 failed (36 runs across net8.0–net11.0).

### Review of #423
A high-effort code review of #423 found no blocking bug. What we did with its findings:
- **Refactor (`8dbc9b0`).** `ReadNextStreamItemAsync` allocated a state machine for every item whose `MoveNextAsync` completed
  asynchronously. The read step now sits inline in the `ExecuteStream` loop: a `try`/`catch` around only the `await` and the `Current`
  read, with the `yield` outside it. `GetStreamEnumerator` and `DisposeStreamAsync` run once per stream, so they stay as helpers.
- **PR text.** The description now says two more things:
  - unwrapping at the stream sink means a resilience pipeline now retries a matching exception from a handler that throws before
    returning its stream, where it used to fail fast on `TargetInvocationException`;
  - build failures are recorded on the span but not logged, as on sync and async (#415).
- **Double recording.** Corrected above under Scope Notes item 4.
- **Cancellation.** Recording a cancelled stream as `Error` stays as decided at the Confirm gate. Revisiting `OperationCanceledException`
  across all three paths is filed as #425.
- **Not acted on:**
  - Stream faults are logged twice when `[StreamQueryLogging]` is present: at Error by the decorator and at Information by
    `QueryProcessor`.
  - The licence-header finding was wrong. The rule covers src files, and Core.Tests has no `#region Licence` headers.
  - Merging the faulting-enumerator doubles goes against the repo's one-scenario-per-double style.
