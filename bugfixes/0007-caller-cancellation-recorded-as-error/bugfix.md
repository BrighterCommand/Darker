# Bugfix: Caller-requested cancellation is recorded as an error on query and DB spans

**Linked Issue**: #425
**Status**: Verified

## Symptom

**Observed.** When the caller cancels a query, `QueryProcessor` treats the `OperationCanceledException` (OCE) as a failure. This happens on the async path and the stream path. The query span gets:
- `Status = Error`
- an `exception` event
- an `error.type` tag set to `OperationCanceledException`

The processor also writes an Information log that includes the stack trace. In ASP.NET Core, a client disconnect cancels `RequestAborted`. So each disconnected request exports an Error span and an exception log, and error-rate dashboards fire on routine cancellations. ADR 0018's query-duration metric also counts the query as failed, because it reads `error.type` from the span.

The async DB span decorator does the same thing to the DB span. `StreamQueryLoggingDecorator` already keeps OCE out of its Error log, so the processor and the decorator disagree.

**Expected** (ADR 0017 as amended on 2026-12-01 for #425, commit `a550314`: `docs/adr/0017-query-tracing-and-database-spans.md:26-27`, section 6 at `:231-239`, section 8 at `:264-270`, interface sketch at `:107-110` and `:146-147`, conventions at `:201`):
- **The rule.** A cancellation counts as caller-requested when both are true: the exception `is OperationCanceledException`, and the caller's `cancellationToken.IsCancellationRequested` is true.
- **What happens on a match:**
  - no `AddExceptionToSpan` call
  - a call to the new `IAmADarkerTracer.AddCancellationToSpan(span)`, which adds a `paramore.darker.cancelled` event (new constant `DarkerSemanticConventions.CancelledEvent`)
  - status stays `Unset`, and `EndSpan` must not promote it to `Ok`
  - no `error.type` tag
  - no processor log
- **Any other OCE** (for example a timeout inside a handler) is still an Error.
- **Sync `Execute`** has no token, so the rule never matches there.
- **`QueryDbSpanDecoratorAsync`** applies the same rule to its DB span. The sync `QueryDbSpanDecorator` does not change.

**Reproduction.** The existing test `test/Paramore.Darker.Core.Tests/When_a_stream_is_cancelled_during_enumeration_should_end_the_span_with_error.cs:18-62` already exercises this:
1. Register `MultiItemStreamHandler`. It calls `ThrowIfCancellationRequested` before each item (`test/Paramore.Darker.Core.Tests/TestDoubles/MultiItemStreamQuery.cs:19-23`).
2. Call `processor.ExecuteStream(query, cancellationToken: cts.Token)` and cancel `cts` after the first item.
3. The span ends with `Status = Error`, one `exception` event, and `error.type = "OperationCanceledException"` (asserted at `:60-62`).

The async path behaves the same way when a handler observes a cancelled token. No async test pins that today.

## Suspected Location

**`src/Paramore.Darker/QueryProcessor.cs`.** These catch sites record or log the exception with no caller-cancellation filter:
- `:82-87`: `Execute` build-failure catch. Sync, no token. The rule never matches, so no change is expected.
- `:93-98`: `Execute` `TargetInvocationException` (TIE) unwrap catch. Records the inner exception and does not log. Sync, so no change.
- `:99-104`: `Execute` general catch. Records the exception, then logs at Information (`:102`). Sync, so no change.
- `:132-137`: `ExecuteAsync` build-failure catch. The token exists, but the build runs before the token is used. A filter here is for consistency only.
- `:144-149`: `ExecuteAsync` TIE unwrap catch. Records `ex.InnerException` with no check on whether the inner exception is an OCE.
- `:150-155`: `ExecuteAsync` general catch. Records the exception, then logs at Information (`:153`).
- `:163-166`: `ExecuteStream` signature. The `cancellationToken` parameter carries `[EnumeratorCancellation]`.
- `:186-191`: `ExecuteStream` build-failure catch.
- `:195`: passes the token to `GetStreamEnumerator`.
- `:208-212`: the inline `MoveNextAsync` / `Current` catch, which calls `RecordStreamFault(span, ex)`.
- `:218`: calls `DisposeStreamAsync(enumerator, span)` without the token.
- `:220`: `_tracer?.EndSpan(span)`, in a `finally`.
- `:225-240`: `GetStreamEnumerator`. Receives the token (`:229`) and passes it on (`:233`). Its catch (`:235-239`) calls `RecordStreamFault`.
- `:242-253`: `DisposeStreamAsync`. Does not receive the token. Its catch (`:248-252`) calls `RecordStreamFault`.
- `:255-259`: `RecordStreamFault`. Does not receive the token. It always calls `AddExceptionToSpan` (`:257`) and `LogInformation` (`:258`).

**`src/Paramore.Darker/Observability/DarkerTracer.cs`:**
- `:136-158`: `AddExceptionToSpan`. Sets Error (`:140`), adds the exception event (`:142-155`) and tags `error.type` (`:157`).
- `:161-167`: `EndSpan`. Promotes `Unset` to `Ok` (`:166-167`). It has no way to tell a cancelled span from a successful one.

**`src/Paramore.Darker/Observability/IAmADarkerTracer.cs`:**
- `:11`: the interface declaration.
- `:34-39`: `AddExceptionToSpan`.
- `:41-46`: `EndSpan`. Its doc comment says "Sets the span status to Ok (if not already set)", which the amendment changes.
- No `AddCancellationToSpan` member exists yet.

**`src/Paramore.Darker/Observability/DarkerSemanticConventions.cs`:**
- `:62-65`: the `ErrorType` constant.
- No event-name constants exist yet, so `CancelledEvent` must be added.
- `ErrorType` appears in both `QueryDurationAllowedTags` (`:136-148`) and `DbClientOperationDurationAllowedTags` (`:155-171`).

**DB span decorators:**
- `src/Paramore.Darker/Observability/Handlers/QueryDbSpanDecoratorAsync.cs:39-58`. Its general catch (`:49-53`) calls `AddExceptionToSpan(dbSpan, ex)` with no filter, though `cancellationToken` is in scope (`:42`).
- `src/Paramore.Darker/Observability/Handlers/QueryDbSpanDecorator.cs:46`: the sync decorator. It stays unchanged, per the ADR.

**Reference behaviour:** `src/Paramore.Darker/Logging/Handlers/StreamQueryLoggingDecorator.cs:69` uses `catch (Exception ex) when (ex is not OperationCanceledException)`. It filters by exception type only, not by token.

**Implementers of `IAmADarkerTracer`**, which break when the interface gains a member:
- `src/Paramore.Darker/Observability/DarkerTracer.cs:24`: the only production implementer.
- `test/Paramore.Darker.Core.Tests/When_creating_query_context_should_default_span_and_tracer_to_null.cs:50`: a private `FakeTracer`.

**Tests that pin the old behaviour:**
- `test/Paramore.Darker.Core.Tests/When_a_stream_is_cancelled_during_enumeration_should_end_the_span_with_error.cs:18,57,60-62`. Its name, comment and assertions all expect Error, the `exception` event and `error.type`.

**Tests that must keep passing:**
- `test/Paramore.Darker.Core.Tests/When_ending_span_should_set_ok_and_restore_previous_current.cs:57`: a span that was not cancelled still goes from `Unset` to `Ok`.
- `When_executing_{sync,async}_query_with_tracer_should_create_and_end_query_span`.
- `When_stream_cancelled_mid_enumeration_should_stop_and_throw_OperationCanceledException`: asserts that the OCE propagates.
- No existing test covers a cancelled `ExecuteAsync` span or a cancelled async DB span.

**Metrics (ADR 0018):**
- `src/Paramore.Darker.Extensions.Diagnostics/Observability/DarkerMetricsFromTracesProcessor.cs:55-75` dispatches on `ActivityKind`.
- `QueryMeter.cs:53-56` filters span tags through `QueryDurationAllowedTags`.
- Neither reads `Activity.Status`, so metrics depend only on whether `error.type` is present.

**Policies:**
- `src/Paramore.Darker/Policies/Handlers/FallbackPolicyDecoratorAsync.cs:37-47` catches every exception. With no exception types configured, or with OCE listed, it swallows a caller OCE and runs the fallback. That is existing fallback behaviour and outside this rule.
- `UseResiliencePipelineHandlerAsync.cs:82-90` and `UseResiliencePipelineStreamHandler.cs:108-111` pass `ctx.CancellationToken` from a supplied `ResilienceContext` instead of the caller's token.

## Root-Cause Hypothesis

**H1. No caller-cancellation filter.** None of these catches checks `ex is OperationCanceledException && cancellationToken.IsCancellationRequested`:
- the processor's catches in `ExecuteAsync` (`QueryProcessor.cs:144-155`);
- the processor's catches in `ExecuteStream` (`:208-212`, `:235-239`, `:248-252`, via `RecordStreamFault` at `:255-259`);
- `QueryDbSpanDecoratorAsync.cs:49-53`.

So every OCE reaches `AddExceptionToSpan`, which sets Error and `error.type`. On the general catches it also reaches `LogInformation`.
*Falsified if* a test that cancels the caller's token on `ExecuteAsync` or `ExecuteStream` finds a span that is not Error, or has no `error.type`.

**H2. `EndSpan` would report success.** Filtering alone is not enough. A cancelled span that is simply left unrecorded is promoted from `Unset` to `Ok` by `DarkerTracer.EndSpan` (`DarkerTracer.cs:166-167`), which contradicts the ADR. `EndSpan` needs a way to recognise a cancelled span.
*Falsified if* skipping `AddExceptionToSpan` for a cancelled query still leaves the ended span `Unset`.

**H3. The stream helpers can see the token, but not all of them receive it.** Because of `[EnumeratorCancellation]` (`:166`), the iterator body's `cancellationToken` combines the argument token with any token passed to `WithCancellation`. `GetStreamEnumerator` (`:229`) and the inline catch (`:208`) can read it. `DisposeStreamAsync` (`:242`) and `RecordStreamFault` (`:255`) cannot read it without a signature change.
**UNVERIFIED:** that reading `IsCancellationRequested` on a combined token whose source has been disposed is safe, and that a cancellation passed only through `WithCancellation` (argument left `default`) is visible at the catch site.
*Falsified if* `ExecuteStream(q).WithCancellation(cts.Token)`, cancelled mid-enumeration, shows `IsCancellationRequested == false` at the catch.

**H4. The TIE unwrap catch needs the filter (low likelihood).** `PipelineBuilder` already unwraps TIE for async sinks and fallbacks, so a TIE wrapping an OCE should rarely reach `QueryProcessor.cs:144`. If one does, it bypasses the general catch, so that catch must apply the test to `ex.InnerException`.
*Falsified if* no reachable path delivers a TIE there, in which case the filter there is for consistency only.

**H5. An OCE from a resilience context's own token stays an Error.** When a `ResilienceContext` is supplied, the handler sees `ctx.CancellationToken`, not the caller's token. An OCE caused only by that token arrives while the caller's `IsCancellationRequested` is false, so it is recorded as an Error. That matches the ADR's "any other OCE".
**UNVERIFIED:** whether Polly v7 or v8 converts a caller OCE into another exception type.

**H6. The interface change is contained.** Adding `AddCancellationToSpan` breaks only `DarkerTracer` and the test `FakeTracer` in this repo. The ADR accepts the break for external implementers. ADR 0018 metrics need no change if cancelled spans carry no `error.type`.

**Fix suggested by the issue and the ADR:**
- Filter caller-requested OCE out of span recording and logging on `ExecuteAsync` and `ExecuteStream`.
- Add `AddCancellationToSpan` and a `CancelledEvent` constant.
- Make `EndSpan` leave cancelled spans `Unset`.
- Apply the same rule in `QueryDbSpanDecoratorAsync`.
- Flip the stream-cancellation test.

**UNVERIFIED — to be proven or refuted in /bugfix:confirm.**

## Confirmed Root Cause

**Verdict: CONFIRMED.** Two defects work together.

1. **No caller-cancellation filter (H1).** On `ExecuteAsync`, on `ExecuteStream` and in `QueryDbSpanDecoratorAsync`, every catch that can see an OCE passes it straight to `AddExceptionToSpan`. That call sets Error, adds the `exception` event and tags `error.type` (`DarkerTracer.cs:140,142-155,157`). Two sites also log: the async general catch (`QueryProcessor.cs:153`) and every stream fault through `RecordStreamFault` (`:258`).
2. **`EndSpan` would report success (H2).** `EndSpan` turns any `Unset` status into `Ok` (`DarkerTracer.cs:166-167`), and nothing marks a span as cancelled. Removing the `AddExceptionToSpan` call alone would make a cancelled span report `Ok`. The same applies to DB spans, because `QueryDbSpanDecoratorAsync.cs:56` ends its span through the same `EndSpan`.

Nothing in Darker converts an OCE into another exception type before it reaches these catches. Polly v8 keeps it an OCE, and re-wraps it with the caller's token when the caller cancelled (`Polly.Core.xml:4207-4224`). A real Polly timeout surfaces as `TimeoutRejectedException`, which is not an OCE, so it stays an Error.

## Evidence

- [x] **Code trace** (sub-agent, adversarial):
  - **`ExecuteAsync`.** The awaited OCE lands in the general catch (`:150-153`). The TIE catch (`:144-146`) records `ex.InnerException` without checking its type. The build catch (`:132-134`) records with no filter. `EndSpan` runs in `finally` (`:158`).
  - **`ExecuteStream`.** A handler OCE comes out of `MoveNextAsync` into the inline catch (`:208-211`), then into `RecordStreamFault` (`:255-259`). `GetStreamEnumerator` (`:235-238`) and `DisposeStreamAsync` (`:248-251`) do the same. `RecordStreamFault` and `DisposeStreamAsync` do not receive the token (`:242`, `:255`).
  - **`QueryDbSpanDecoratorAsync`.** The catch at `:49-52` records with no filter, although the token is in scope (`:42`). It does not log.
  - **Sync `Execute` (`:82-102`).** There is no token, so the rule never matches. No change.
  - **H4.** Darker never delivers a TIE to `:144`. Decorators are called through the interface (`PipelineBuilder.cs:176-179`), and the sink and fallbacks unwrap their own TIE (`:159-162`, `:201-205`, `:224-228`). A TIE can arrive only from user code that lets its own `MethodInfo.Invoke` escape. A filter there would therefore be for consistency only.
  - **H6.** The only implementers of `IAmADarkerTracer` are `DarkerTracer.cs:24` and the test `FakeTracer`.
- [x] **Executable probe for H3** (scratch console app, net10.0, mirroring `ExecuteStream`'s shape). The iterator body's `[EnumeratorCancellation]` token reads `IsCancellationRequested == true` at the `MoveNextAsync` catch and in the dispose `finally` in every case tried:
  - the argument token only;
  - the `WithCancellation` token only (argument left `default`);
  - both tokens, with the argument cancelled;
  - both tokens, with `WithCancellation` cancelled.

  A linked token whose source has been disposed still reads `true` and does not throw.
- [ ] **Red repro.** Written by `/bugfix:test`. These assertions fail today:
  - (a) `ExecuteAsync` with a handler that observes a cancelled caller token. The span should be `Unset`, have no `exception` event, have no `error.type`, have one `paramore.darker.cancelled` event and produce no processor log. Today it is Error, with the event and `error.type`, and a log from `:153`.
  - (b) The stream test that pins Error (`When_a_stream_is_cancelled_during_enumeration_should_end_the_span_with_error.cs:57-62`), flipped to the same assertions as (a). Plus a `WithCancellation`-only variant.
  - (c) The `QueryDbSpanDecoratorAsync` DB span (`ActivityKind.Client`) with a cancelled caller token, with the same assertions.
  - (d) Characterisation: an OCE thrown while the caller token is **not** cancelled stays an Error, with the `exception` event and `error.type`, on the query span and the async DB span. This passes today and must keep passing.
  - A span that was not cancelled still ends `Ok` (`When_ending_span_should_set_ok_and_restore_previous_current.cs:57`).

**Suggested-fix assessment: CONFIRMED.** Points for the implementer:
- `RecordStreamFault` and `DisposeStreamAsync` need the token, or a precomputed flag, in their signatures.
- Filter the TIE catch at `:144` on `ex.InnerException`, and the build catches at `:132` and `:186`, so that the same rule applies everywhere.
- `EndSpan` needs a concrete marker that `AddCancellationToSpan` sets. A custom property, following the existing `darker.previous_current` pattern (`DarkerTracer.cs:111,171`), would do.
- Update the `IAmADarkerTracer.EndSpan` doc comment (`IAmADarkerTracer.cs:41-46`).
- Add the new member to `FakeTracer`.
- Leave sync `Execute` and sync `QueryDbSpanDecorator` unchanged.

## Scope Notes

**In this fix (ADR 0017 §6 and §8):**
- `QueryProcessor.cs:132-137`, `:144-155`, `:186-191`, `:208-212`, `:235-239`, `:248-252`, `:255-259`, and the signatures of the stream helpers.
- `QueryDbSpanDecoratorAsync.cs:49-53`.
- `DarkerTracer` (`AddCancellationToSpan`, `EndSpan`).
- `IAmADarkerTracer` (the new member and the `EndSpan` doc comment).
- `DarkerSemanticConventions.CancelledEvent`.
- The test `FakeTracer`.
- The flipped stream test.

**Parity check:**
- `AddExceptionToSpan` is called only in `QueryProcessor`, `QueryDbSpanDecorator` (sync, by design) and `QueryDbSpanDecoratorAsync`.
- No stream DB-span decorator exists.
- No Extensions package records exceptions on spans.
- No other gaps found.

**Decisions at the Confirm gate (2026-12-01):**
- **The caller's token goes on the context.** `IQueryContext` gains `CancellationToken CallerCancellationToken { get; set; }`. `QueryProcessor` sets it on `ExecuteAsync` and `ExecuteStream`; for a stream it is the combined `[EnumeratorCancellation]` token. `Execute` leaves it `default`. `QueryDbSpanDecoratorAsync` tests this token, not the one passed to it, so a timeout from a policy outside it stays an Error. `QueryContext` is the only implementer in the repo.
- **`StreamQueryLoggingDecorator` is folded into #425.** A cancellation the caller requested (tested against `Context.CallerCancellationToken`) logs "Stream execution of query {QueryName} cancelled after {ItemCount} items in {Elapsed}ms" at Information, in place of "completed", and nothing at Error. Any other OCE is logged at Error as a fault.
- **Fallback-on-cancel** is filed as #427.
- ADR 0017 (§5, §6, §8, Negative, Alternatives) and ADR 0019 (Status, the logging row) are amended to match.

**Findings that led to those decisions:**
- **The DB decorator does not always see the caller's token.** `QueryDbSpanDecoratorAsync` tests whichever token the outer chain passes it. Two cases misclassify:
  - A Polly policy decorator outside it passes its own linked token (`RetryableQueryDecoratorAsync.cs:39`, `ct => next(query, ct)`). A real timeout would then mark the DB span cancelled (`Unset`), while the query span records `TimeoutRejectedException` as an Error.
  - A supplied `ResilienceContext` token causes the same mismatch (`UseResiliencePipelineHandlerAsync.cs:90,103`).

  The ADR §8 wording ("the async decorator, which has the token") allows this. Closing the gap needs the caller's token on `IQueryContext`.
- **`StreamQueryLoggingDecorator`** filters *every* OCE by type (`:69`), including a handler timeout, which disagrees with the ADR's "any other OCE is a failure". Its `finally` (`:83-88`) also logs "completed" when the stream was cancelled. Its async and sync siblings have no catch at all, so they never log an OCE at Error.
- **Fallback decorators** (`FallbackPolicyDecoratorAsync.cs:37-43`, sync `FallbackPolicyDecorator.cs:36`) swallow a caller OCE when no exception types are configured, and run the fallback. This is existing behaviour, outside the rule.

## Regression Test

All tests are in `test/Paramore.Darker.Core.Tests/`. Each was written through `/tdd:test-first` (review-before) and approved before its fix. Each fix landed in the same commit as its test, so `/bugfix:fix` has no separate change left to make.

| # | Behaviour | Test | RED | Commit |
|---|-----------|------|-----|--------|
| a | `ExecuteAsync`, caller cancels | `When_an_async_query_is_cancelled_by_the_caller_should_end_the_span_unset_with_a_cancelled_event_and_no_log.cs` | `span.Status` should be `Unset` but was `Error` | `c6187a8` |
| b | Stream, caller cancels mid-enumeration (old Error test renamed and flipped) | `When_a_stream_is_cancelled_by_the_caller_during_enumeration_should_end_the_span_unset_with_a_cancelled_event_and_no_log.cs` | as (a) | `b224187` |
| b2 | Stream, cancelled only through `WithCancellation` | `When_a_stream_is_cancelled_only_through_WithCancellation_should_end_the_span_unset_with_a_cancelled_event_and_no_log.cs` | passed on arrival; RED with the (b) filter removed | `762dde6` |
| b3 | Stream, handler sees the cancelled token before returning the stream | `When_a_stream_handler_sees_the_caller_cancelled_before_returning_the_stream_should_end_the_span_unset_with_a_cancelled_event_and_no_log.cs` | as (a) | `a16d39f` |
| b4 | Stream, cancellation surfaces at enumerator dispose | `When_a_stream_sees_the_caller_cancelled_while_its_enumerator_is_disposed_should_end_the_span_unset_with_a_cancelled_event_and_no_log.cs` | as (a) | `4fa9e3a` |
| e | `ExecuteAsync` puts the caller's token on the context | `When_executing_an_async_query_should_put_the_callers_token_on_the_context.cs` | token was `default` | `7e2dcae` |
| e2 | `ExecuteStream` puts the caller's token on the context | `When_executing_a_stream_should_put_the_callers_token_on_the_context.cs` | token was `default` | `8424643` |
| c | `QueryDbSpanDecoratorAsync`, caller cancels | `When_an_async_db_span_step_is_cancelled_by_the_caller_should_end_the_db_span_unset_with_a_cancelled_event.cs` | `dbSpan.Status` should be `Unset` but was `Error` | `b336c44` |
| c2 | DB span tests the context token, not its own (policy-timeout stand-in) | `When_an_outer_step_cancels_its_own_token_should_record_the_async_db_span_as_an_error.cs` | passed on arrival; RED when the decorator tests its own token | `7ab1988` |
| d | A cancellation the caller did not ask for stays an Error and is logged | `When_an_async_handler_cancels_without_the_caller_should_record_the_error_on_the_span_and_log_it.cs` | passed on arrival; RED with the `ExecuteAsync` filter removed | `89d39f0` |
| f | Stream logging decorator logs "cancelled", not "completed" or Error | `Logging/When_a_logged_stream_is_cancelled_by_the_caller_should_log_that_it_was_cancelled_not_completed_or_faulted.cs` | no "cancelled" entry | `29e6058` |
| f2 | Stream logging decorator logs a non-caller OCE at Error | `Logging/When_a_logged_stream_cancels_without_the_caller_should_log_the_fault_at_error.cs` | no Error entry | `264e26e` |

**Repair (`9795bb3`).** The "no log" assertions in (a), (b) and (b2) were vacuous at first. An `async` method that throws `OperationCanceledException` completes as Canceled, and `Should.ThrowAsync` then returns a *new* `TaskCanceledException`, so `ReferenceEquals` against the captured logs could never match. These tests, and every later one, now catch the exception directly. A mutation that logs inside the cancellation catches fails each of them.

**Scope decision during the test step:** the stream eager-throw and dispose sites (b3, b4) are covered. The async and stream build catches, and the `TargetInvocationException` catch, are left as they are by user choice. Darker never sends an OCE through them on its own.

Suite after the last commit: 2,804 passed, 0 failed.

## Fix

Each fix landed with its regression test (see the table above). In summary:
- `QueryProcessor`: a `catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)` before the
  general catch on `ExecuteAsync` and at the four stream sites (`MoveNextAsync`/`Current`, `GetStreamEnumerator`,
  `DisposeStreamAsync`, which now takes the token). Each calls `AddCancellationToSpan` and rethrows, without logging.
  `ExecuteAsync` and `ExecuteStream` set `queryContext.CallerCancellationToken` before building the pipeline.
- `IAmADarkerTracer` / `DarkerTracer`: `AddCancellationToSpan` adds the `paramore.darker.cancelled` event
  (`DarkerSemanticConventions.CancelledEvent`) and sets a `darker.cancelled` custom property. `EndSpan` does not
  promote a span carrying it to `Ok`.
- `IQueryContext` / `QueryContext`: `CallerCancellationToken`.
- `QueryDbSpanDecoratorAsync`: the same catch, testing `Context.CallerCancellationToken`.
- `StreamQueryLoggingDecorator`: a caller's cancellation logs "cancelled after {ItemCount} items in {Elapsed}ms" in place
  of "completed". The fault catch no longer filters by type, so any other OCE is logged at Error.

## Verification (2026-12-02)

Clean build (`--no-incremental`) succeeded. All 12 regression tests pass on net8.0, net9.0, net10.0 and net11.0. The full
suite (`Darker.Filter.slnf`) passes: 2,804 passed, 0 failed.
