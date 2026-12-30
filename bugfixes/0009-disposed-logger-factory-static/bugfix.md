# Bugfix: Disposing one host breaks queries in other hosts (static loggers use a disposed LoggerFactory)

**Linked Issue**: #441
**Status**: Verified

## Symptom
With two containers in one process both calling `AddDarker`, disposing one (the one whose
`IQueryProcessor` was resolved last) makes the first use of any not-yet-initialised closed generic
type in the *other* (live) container, throw:

```
TypeInitializationException: The type initializer for 'Paramore.Darker.PipelineBuilder`1' threw an exception.
 ---> ObjectDisposedException: Cannot access a disposed object. Object name: 'LoggerFactory'.
```

The runtime caches a failed type initializer, so every later `Execute` for that result type fails too.
Expected: host A keeps working after host B is disposed.

Repro (from the issue): build host A and resolve `IQueryProcessor`; build host B and resolve its
`IQueryProcessor`; dispose host B; `a.Execute(new GetName())` throws.

## Suspected Location
- `src/Paramore.Darker.Extensions.DependencyInjection/ServiceCollectionExtensions.cs:76-77`
  (`BuildQueryProcessor` assigns the container's `ILoggerFactory` to the process-wide static).
- `src/Paramore.Darker/Logging/ApplicationLogging.cs:5-9` (static `LoggerFactory` property;
  `CreateLogger<T>()` has no protection against a disposed factory).
- Static-field logger initialisers that call `ApplicationLogging.CreateLogger<T>()`:
  `PipelineBuilder.cs:18`, `QueryHandler.cs:9`, `QueryHandlerAsync.cs:11`, `QueryProcessor.cs:18`,
  `Policies/Handlers/{Fallback,Retryable}QueryDecorator[Async].cs`,
  `Logging/Handlers/{Query,StreamQuery}LoggingDecorator*.cs`; plus lazy
  `AdoptionDiagnostics.cs:46`.

## Root-Cause Hypothesis
`BuildQueryProcessor` publishes a container-owned `ILoggerFactory` into the global
`ApplicationLogging.LoggerFactory`. When that container is disposed, the global still references the
disposed factory. Any closed generic type first touched afterwards runs its static initialiser,
which calls `CreateLogger` on the disposed factory and throws `ObjectDisposedException`, wrapped in a
cached `TypeInitializationException`. Types initialised before disposal are unaffected, which explains
the intermittent behaviour under parallel hosts.

Falsifiable: a test that builds two hosts, disposes the second, then executes a query on the first
(using a result type not previously initialised) throws; with the global left pointing at the live
factory, or with disposal tolerated, it does not.

Suggested fixes in the issue (both **UNVERIFIED — to be proven or refuted in /bugfix:confirm**):
1. `ApplicationLogging.CreateLogger<T>()` catches `ObjectDisposedException` and returns `NullLogger`
   (small; affected types then never log, and a failure is still cached only if not caught).
2. Stop using the global for container-built processors; pass the container's `ILoggerFactory`
   through `QueryProcessor` and the pipeline (larger, also fixes cross-host log routing).

## Confirmed Root Cause
Hypothesis CONFIRMED (code-trace; see Evidence). `BuildQueryProcessor` overwrites the process-wide
`ApplicationLogging.LoggerFactory` with the container-owned `ILoggerFactory` on every `IQueryProcessor`
resolution (`ServiceCollectionExtensions.cs:76-77`). The container disposes that factory, but the
global keeps pointing at it. `LoggerFactory.CreateLogger` throws `ObjectDisposedException` once
disposed (Microsoft.Extensions.Logging 10.0.14; from upstream source, DLL not decompiled), so any closed
generic whose static logger initialiser first runs afterwards fails, and the CLR caches that as a
`TypeInitializationException` for the rest of the process.

Corrections to the Symptom:
- "any container built later" is too broad. A later container re-points the global to its own live
  factory when its `IQueryProcessor` is resolved, so only closed types whose initialiser already failed
  stay broken (in every container).
- "resolved last" holds for the default Singleton `QueryProcessorLifetime`; with Transient/Scoped, the most
  recent resolution wins.

## Evidence
- [x] Code-trace
  - Only production writer of the global: `ServiceCollectionExtensions.cs:31` (registration), `:76-77` (assignment).
  - Global is a plain settable static, no guard: `ApplicationLogging.cs:7-8`.
  - `AddLogging()` registers `ILoggerFactory` as a container-owned singleton, disposed with the provider.
  - Static-field initialisers (bind once per closed type): `PipelineBuilder.cs:18`, `QueryHandler.cs:9`,
    `QueryHandlerAsync.cs:11`, `QueryProcessor.cs:18`, `FallbackPolicyDecorator[Async].cs:14/16`,
    `RetryableQueryDecorator[Async].cs:14/16`, `QueryLoggingDecorator[Async].cs:15/17`,
    `StreamQueryLoggingDecorator.cs:37`. Lazy: `AdoptionDiagnostics.cs:46`.
  - Entry points construct `new PipelineBuilder<TResult>` outside any try: `QueryProcessor.cs:67` (sync),
    `:114` (async), `:174` (stream), so the type-initialiser failure reaches the caller.
  - The team already knew: `docs/adr/0026-lifetime-scope-validation.md:352`, ADR 0028, ~20 tests commented "Deliberately not disposed".
- [ ] Red repro: not run (Confirm is read-only). Predicted failure: build host A and resolve; build host B and
  resolve; dispose B; `a.Execute(new UniqueQuery())` throws `TypeInitializationException` wrapping
  `ObjectDisposedException("LoggerFactory")`.

## Scope Notes
- **Suggested fix 1 (catch ODE in `CreateLogger` -> NullLogger): PARTIAL.** Stops the crash at every site,
  but types first touched while disposed bind a NullLogger permanently; types already bound to B's factory
  keep logging to B's disposed providers; cross-host log routing remains; it hides the ownership bug. A
  forwarding `ILogger` that re-resolves the current factory and tolerates disposal would avoid the permanent
  binding at similar cost.
- **Suggested fix 2 (pass the container's factory through `QueryProcessor`/pipeline): PARTIAL.** Right
  direction, more plumbing. Easy: `PipelineBuilder` (internal), `QueryProcessor._logger`, `AdoptionDiagnostics`
  (per-container singleton). Hard: `QueryHandler<,>`/`QueryHandlerAsync<,>` are user-derived and built by user
  DI (cannot take a factory without breaking the public API), and the six decorators come via the decorator
  factory (non-DI/Testing factories need a fallback). The non-DI path relies on the global default
  (`ApplicationLogging.cs:7`), so the global must remain as fallback, and `BuildQueryProcessor:77` must stop
  publishing it, or the handler bases still bind to a disposed factory.
- **Sync/async/stream parity**: all three entry points share the hazard (`QueryProcessor.cs:67/114/174`);
  regression tests need a separate never-initialised `TResult` per path.
- **Additional defect, `AdoptionDiagnostics.cs:43-47`**: `_reported.TryAdd` runs before `CreateLogger`, so the
  ODE escapes once and the warning is lost for good. Callers `ServiceProviderComponentFactory.cs:84` (`Adopt`,
  outside any try) and `:136` (`Decline`). Inside `PassesProbe` (`:102-120`) the ODE is caught (`:122`), which
  calls `Decline("probe-fault:...")`, which throws again outside the try, so the query fails instead of falling
  back to an owned scope. Even without disposal, A's adoption warnings go to whichever host published last.
- **`QueryProcessor._logger` (`:18`)**: low crash risk, but binds to the first host's factory for the process,
  so its error logs (`:102`, `:159`, `:283`) go to disposed providers after that host is disposed.
- No other process-wide static is set by `BuildQueryProcessor`.
- **Test guidance**: put in `Paramore.Darker.Extensions.Tests`, `[NotInParallel]` (pattern in
  `Logging/When_the_container_registers_no_logger_factory_...cs:9-33`), restore
  `ApplicationLogging.LoggerFactory = Initializer.Factory` in `finally`, use new unshared result types (not on
  the `Initializer.cs:73-96` pre-bind list) per path, and don't dispose A before restoring the global. Caveat:
  confirm TUnit's bare `[NotInParallel]` keeps other tests from first-touching a closed generic during the
  window between disposing B and restoring the global (else use a shared constraint key).

## Regression Test
Three tests in `test/Paramore.Darker.Extensions.Tests/Logging/` (`[NotInParallel]`, global restored in `finally`),
one per execution path, each using a never-initialised closed result type (`DisposedFactory{Sync,Async,Stream}Tag`):
- `When_another_container_is_disposed_should_still_execute_a_query_first_used_afterwards.cs`
- `When_another_container_is_disposed_should_still_execute_an_async_query_first_used_afterwards.cs`
- `When_another_container_is_disposed_should_still_execute_a_stream_query_first_used_afterwards.cs`

Doubles: `TestDoubles/DisposedFactory{Tags,Result,Query,StreamQuery,SyncQueryHandler,AsyncQueryHandler,StreamQueryHandler}.cs`.

RED observed (net10.0): all three fail with `TypeInitializationException` wrapping
`ObjectDisposedException('LoggerFactory')` from `PipelineBuilder`1..cctor` (`PipelineBuilder.cs:18`).

Not yet covered (AdoptionDiagnostics defect, `AdoptionDiagnostics.cs:43-47`): add a test if the fix scope includes it.

## Fix
`src/Paramore.Darker/Logging/ApplicationLogging.cs`: `CreateLogger<T>()` catches `ObjectDisposedException` from the
current factory and returns `NullLogger<T>.Instance` (the issue's fix 1). One change covers the sync, async and
stream paths and `AdoptionDiagnostics` (all create loggers through it), so the static initialisers no longer fail.

Result: the three regression tests are green on net8.0, net9.0, net10.0 and net11.0 (12/12).

Known limitations, deliberately not addressed (outside the minimal fix): closed types first touched while the global
is disposed keep a NullLogger for the process; types already bound to the disposed host's factory still log to its
disposed providers; cross-host log routing remains. Fix 2 (pass the factory through the pipeline) would address these.
