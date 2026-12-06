# Bugfix: AddDarker without AddLogging nulls ApplicationLogging.LoggerFactory and breaks the first query

**Linked Issue**: #430
**Status**: Verified

## Symptom

If you call `services.AddDarker()` on a bare `ServiceCollection` with no `AddLogging()` and no `ILoggerFactory` registration,
`IQueryProcessor` still resolves. The first query then fails:

```
TypeInitializationException: The type initializer for 'Paramore.Darker.PipelineBuilder`1' threw an exception.
 ---> ArgumentNullException: Value cannot be null. (Parameter 'factory')
```

**Expected:** the query returns `"pong"`. Darker should run with no logging, or fall back to its default logger factory, when the
host registers none.

**Reproduction** (console app, net10.0, referencing Paramore.Darker.Extensions.DependencyInjection):

1. `var services = new ServiceCollection();` with no `AddLogging()`.
2. `services.AddDarker().AddHandlersFromAssemblies(typeof(PingHandler).Assembly);`
3. `provider.GetRequiredService<IQueryProcessor>()` resolves.
4. `await processor.ExecuteAsync(new Ping());` throws.

ASP.NET Core and Generic Host always register logging, so normal hosted apps do not see this.

## Suspected Location

- `src/Paramore.Darker.Extensions.DependencyInjection/ServiceCollectionExtensions.cs:76-77` (`BuildQueryProcessor`):
  `provider.GetService<ILoggerFactory>()` is assigned straight to `ApplicationLogging.LoggerFactory`. The `!` and the
  `// see #430` comment were added by #429.
- `src/Paramore.Darker.Extensions.DependencyInjection/ServiceCollectionExtensions.cs:31`: `BuildQueryProcessor` runs inside the
  `IQueryProcessor` factory lambda. So the assignment happens when `IQueryProcessor` is first resolved, not when `AddDarker` is
  called. This explains why resolution succeeds and the null only shows up later.
- `src/Paramore.Darker/Logging/ApplicationLogging.cs:7`: the default is `new LoggerFactory()`, and the setter has no null guard.
- `src/Paramore.Darker/Logging/ApplicationLogging.cs:8`: `CreateLogger<T>() => LoggerFactory.CreateLogger<T>()`. Microsoft's
  `LoggerFactoryExtensions.CreateLogger<T>(this ILoggerFactory factory)` throws `ArgumentNullException` for parameter `factory`,
  which matches the inner exception.
- `src/Paramore.Darker/PipelineBuilder.cs:18`: static `_logger = ApplicationLogging.CreateLogger<PipelineBuilder<TResult>>()`.
  This type is named in the reported trace.
- `src/Paramore.Darker/QueryProcessor.cs:114`: `ExecuteAsync` builds `new PipelineBuilder<TResult>(...)` before it first uses
  its own static `_logger` (`QueryProcessor.cs:18`). That fits PipelineBuilder failing first.

Other static loggers that would fail the same way the first time they are touched after the null assignment:

- `src/Paramore.Darker/QueryProcessor.cs:18`
- `src/Paramore.Darker/QueryHandler.cs:9`
- `src/Paramore.Darker/QueryHandlerAsync.cs:11`
- `src/Paramore.Darker/Policies/Handlers/RetryableQueryDecorator.cs:14`
- `src/Paramore.Darker/Policies/Handlers/RetryableQueryDecoratorAsync.cs:16`
- `src/Paramore.Darker/Policies/Handlers/FallbackPolicyDecorator.cs:14`
- `src/Paramore.Darker/Policies/Handlers/FallbackPolicyDecoratorAsync.cs:16`
- `src/Paramore.Darker/Logging/Handlers/QueryLoggingDecorator.cs:15`
- `src/Paramore.Darker/Logging/Handlers/QueryLoggingDecoratorAsync.cs:17`
- `src/Paramore.Darker/Logging/Handlers/StreamQueryLoggingDecorator.cs:37`

`src/Paramore.Darker.Extensions.DependencyInjection/AdoptionDiagnostics.cs:46` creates its logger lazily
(`_logger ??= ApplicationLogging.CreateLogger<...>()`). It would throw a plain `ArgumentNullException` rather than a
`TypeInitializationException`, and only on its first warning.

**Other sites with the same pattern:** none found. Under `src/`, `ServiceCollectionExtensions.cs:77` is the only
`ApplicationLogging.LoggerFactory =` assignment and line 76 is the only `GetService<ILoggerFactory>` call. Extensions.AspNetCore,
Caching and Diagnostics have neither.

## Root-Cause Hypothesis

**Hypothesis:** when the container has no `ILoggerFactory`, `provider.GetService<ILoggerFactory>()` at
`ServiceCollectionExtensions.cs:76` returns null, and line 77 writes that null over the default `new LoggerFactory()` in
`ApplicationLogging.cs:7`. This happens when `IQueryProcessor` is first resolved. After that, the static field initializer of
any Darker type that runs `ApplicationLogging.CreateLogger<T>()` throws `ArgumentNullException("factory")`. The CLR wraps this
as a `TypeInitializationException`. `PipelineBuilder<TResult>` is the first such type on the `ExecuteAsync` path.

**Consequences to keep in mind:**

- **The failure is permanent for the process.** The CLR caches a failed type initializer, so that closed generic (for example
  `PipelineBuilder<string>`) stays broken even if `ApplicationLogging.LoggerFactory` is set to a valid value later. Each other
  closed generic or type fails the first time it is touched.
- **The order is reversed too.** If a static logger was already initialised before the null was written (say, by an earlier
  test in the same process), that type keeps its old logger and does not fail. A regression test therefore has to use a
  `TResult` or query type that has never been initialised in the test process. Alternatively it can run in a separate process,
  or check `ApplicationLogging.LoggerFactory` after resolution instead of relying on the `TypeInitializationException`.
- **The logger factory is process-global.** A test that drives this path leaves `ApplicationLogging.LoggerFactory` as null for
  every later test in the same process, unless it restores the factory in a `finally` or `Dispose`. That test should also join
  the existing `[Collection("DarkerHostBootstrap")]` (`DisableParallelization = true`), defined at
  `test/Paramore.Darker.Extensions.Tests/Logging/DarkerHostBootstrapCollection.cs:10` and
  `test/Paramore.Darker.Extensions.AspNetCore.Tests/DarkerHostBootstrapCollection.cs:9`. The doc comment on that collection
  says `AddDarker` resets the global. It actually happens when `IQueryProcessor` is resolved.

**Why the suite never caught it:** every test that resolves `IQueryProcessor` registers a logger factory, either directly or
through a host. Examples:

- `test/Paramore.Darker.Extensions.Tests/QueryProcessorIntegrationTests.cs:24` registers one with `AddSingleton<ILoggerFactory>`.
- `test/Paramore.Darker.Extensions.Tests/When_executing_two_queries_should_use_one_handler_and_not_dispose_it.cs:68` and
  `test/Paramore.Darker.Extensions.Tests/TestDoubles/TrackedDependencyScenario.cs:40` register `NullLoggerFactory.Instance`.
- `test/Paramore.Darker.Extensions.Tests/TestDoubles/AmbientProbeScenario.cs:37` uses `AddLogging(...)`.

Many PipelineValidation tests call `AddDarker` without logging, but they never resolve `IQueryProcessor`, so
`BuildQueryProcessor` never runs for them.

**What would falsify it:**

- With no `ILoggerFactory` registered, `ApplicationLogging.LoggerFactory` is still non-null right after
  `GetRequiredService<IQueryProcessor>()`.
- Or the first query on a fresh process succeeds.
- Or the inner exception's `ParamName` is not `factory`, or it comes from somewhere other than a static `CreateLogger<T>`
  initializer.

It is also falsified if registering `NullLoggerFactory.Instance` as `ILoggerFactory`, or calling `AddLogging()`, does not make
the failure go away.

**Cheapest probe:** a scratch console app with a ProjectReference to `src/Paramore.Darker.Extensions.DependencyInjection` and
no `AddLogging`, running the issue's Ping/PingHandler code. Print `ApplicationLogging.LoggerFactory is null` before and after
resolving `IQueryProcessor`, then run one `ExecuteAsync` and print the full exception chain, including `ParamName` and the type
in the `TypeInitializationException`. Then run it again with `services.AddLogging()` as the control.

**Fixes suggested in the issue, all UNVERIFIED — to be proven or refuted in /bugfix:confirm:**

1. Only assign `ApplicationLogging.LoggerFactory` when `loggerFactory != null`, keeping the default `new LoggerFactory()`. The
   issue prefers this one.
2. Fall back to `NullLoggerFactory.Instance` when none is registered.
3. Have `AddDarker` call `services.AddLogging()`.

## Confirmed Root Cause

`BuildQueryProcessor` runs inside the `IQueryProcessor` factory lambda
(`src/Paramore.Darker.Extensions.DependencyInjection/ServiceCollectionExtensions.cs:31`), so it runs on first resolution, not
in `AddDarker`. It calls `provider.GetService<ILoggerFactory>()` at line 76, which returns null when no factory is registered.
Line 77 assigns that null to the process-global `ApplicationLogging.LoggerFactory` with no guard; the `!` added by #429 only
silences CS8601. After that, the first static `ApplicationLogging.CreateLogger<T>()` initializer that runs
(`ApplicationLogging.cs:8`, which binds to Microsoft's `LoggerFactoryExtensions.CreateLogger<T>(this ILoggerFactory factory)`)
throws `ArgumentNullException("factory")`. The CLR wraps that as a `TypeInitializationException`. On the sync, async and stream
paths that type is `PipelineBuilder<TResult>` (`PipelineBuilder.cs:18`).

**This is a regression.** The original wiring had a guard: commit `498efba` (Aug 2022, "Fixes setting up LoggerFactory correctly
if found in DI") wrote `provider.GetService<ILoggerFactory>() ?? new NullLoggerFactory()`. Commit `b64c364` (Nov 2022, "Use
TryAdd on ServiceCollection so first registration wins") dropped the `?? new NullLoggerFactory()` as part of an unrelated
change. #429 did not introduce the bug; it only annotated the line.

## Evidence

- [x] **Red repro (executable probe).** A scratch console app (net10.0, ProjectReference to
  `src/Paramore.Darker.Extensions.DependencyInjection`, bare `ServiceCollection`, the issue's Ping/PingHandler plus sync and
  stream twins):

  | Path | No logging registered | Control: `AddLogging()` |
  |---|---|---|
  | async | factory null after resolve → `TypeInitializationException` (`Paramore.Darker.PipelineBuilder`1`) → `ArgumentNullException`, `ParamName=factory` | `pong` |
  | sync | same | `sync-pong` |
  | stream | same | `s1` |

  `ApplicationLogging.LoggerFactory is null` prints `False` before `GetRequiredService<IQueryProcessor>()` and `True` straight
  after.
- [x] **Code trace.**
  1. `ServiceCollectionExtensions.cs:31`: `IQueryProcessor` is registered through `TryAdd` with a factory lambda.
  2. `ServiceCollectionExtensions.cs:76-77`: the unguarded assignment.
  3. `ApplicationLogging.cs:7`: the default is `new LoggerFactory()`; the setter has no guard. It is the only mutable static
     under `src/`.
  4. `PipelineBuilder.cs:18`: static `_logger`. The constructor (`:39-55`) never reads it; the first read is in `Build`,
     `BuildAsync` or `BuildStream`.
  5. Path order in `QueryProcessor.cs`: async builds at `:114` and throws in `BuildAsync` at `:131`; sync builds at `:67` and
     throws in `Build` at `:80`; stream builds at `:174` and throws in `BuildStream` at `:191`. None of the catches log first.
     The teardown log in `PipelineBuilder.TryLogTeardownStart` (`:643-653`) swallows its own second failure, so the caller sees
     the build exception.
  6. Resolving `IQueryProcessor` touches no static logger (the `QueryProcessor` constructor, `:37-63`, never reads `_logger`), so
     a state-level regression test cannot poison a type initializer.

## Scope Notes

- **Sync/async/stream parity:** all three paths fail the same way, first on `PipelineBuilder<TResult>`. The fix is at the single
  assignment, so it covers all three; no path-specific gap.
- **Other process-global state set from the container:** none. The tracer, policy registry, resilience pipeline provider, scope
  provider and options are passed into the `QueryProcessor` instance (`ServiceCollectionExtensions.cs:79-88`), not stored
  globally.
- **`AdoptionDiagnostics.cs:46`** creates its logger lazily, so it would throw a plain `ArgumentNullException` on its first
  warning. The same fix covers it; it is not a separate defect.
- **`DarkerValidationHostedService`** (`DarkerValidationHostedService.cs:52`) takes `ILogger<DarkerValidationHostedService>` from
  DI, so a bare container without logging cannot resolve it. Only a Host resolves `IHostedService`, and a Host always registers
  logging, so this is unreachable in normal use. Out of scope for #430.
- **Fix options:**
  - **Option 1** (assign only when non-null, keep the existing factory): removes the null. It keeps a factory a user or test
    installed by hand. Side effect: after container A (with logging) is resolved, a later container B without logging keeps A's
    factory, which may be disposed. That is the existing "global outlives its container" hazard, extended to one more case.
  - **Option 2** (`?? NullLoggerFactory.Instance`): restores what `498efba` did before `b64c364` dropped it. The global always
    reflects the most recently resolved container; `NullLoggerFactory.Instance` is a singleton whose `Dispose` does nothing. It
    overwrites a hand-installed factory when the container has none. The namespace is already imported
    (`ServiceCollectionExtensions.cs:5`).
  - **Option 3** (`AddDarker` calls `AddLogging()`): more than #430 needs. It changes what a library registers in its consumers'
    containers and leaves line 77 unguarded. Not recommended.
- **Chosen fix (user, at the Confirm gate): option 2**, `?? NullLoggerFactory.Instance`, restoring the guard `b64c364`
  dropped.
- **Regression test shape:** in `test/Paramore.Darker.Extensions.Tests`, `[Collection("DarkerHostBootstrap")]`. Save the global,
  build a container with no `ILoggerFactory`, resolve `IQueryProcessor`, and assert on `ApplicationLogging.LoggerFactory`
  (option 1: `ShouldBeSameAs(previous)`; option 2: `ShouldBeSameAs(NullLoggerFactory.Instance)`). Restore the global in
  `finally`. Do not assert on the query symptom: type-initializer caching makes it order-dependent and a red run would poison
  the type for the rest of the test process. In this assembly the global is the capture factory installed by
  `LoggerCaptureFixture.cs:29-31`, not the default.
- **Docs:** `DarkerHostBootstrapCollection.cs:6-7` (Extensions.Tests and the AspNetCore twin) says `AddDarker` resets the
  global; it is `IQueryProcessor` resolution. Correct it in the docs commit.

## Regression Test

`test/Paramore.Darker.Extensions.Tests/Logging/When_the_container_registers_no_logger_factory_should_fall_back_to_the_null_logger_factory.cs`
(`NoLoggerFactoryRegisteredTests`, `[Collection("DarkerHostBootstrap")]`). It builds a bare container with `AddDarker()` and no
`ILoggerFactory`, resolves `IQueryProcessor`, and asserts `ApplicationLogging.LoggerFactory.ShouldBeSameAs(NullLoggerFactory.Instance)`.
The global is restored in `finally`. It asserts on the cause rather than the `TypeInitializationException`, which depends on
which static loggers earlier tests have already initialised; it runs no query, so it initialises none.

RED on net8.0, net9.0, net10.0 and net11.0, for the right reason: "should be same as NullLoggerFactory … but was null".
Approved at the test-first gate.

## Fix

`src/Paramore.Darker.Extensions.DependencyInjection/ServiceCollectionExtensions.cs:76`: `BuildQueryProcessor` now falls back
to `NullLoggerFactory.Instance` when the container registers no `ILoggerFactory`
(`provider.GetService<ILoggerFactory>() ?? NullLoggerFactory.Instance`). This restores the guard `498efba` added and `b64c364`
dropped. The `!` and the `see #430` comment from #429 are gone, because the value can no longer be null.

One line, covering the sync, async and stream paths and `AdoptionDiagnostics`' lazy logger, because they all read the one
global. Behaviour with a registered factory is unchanged. The regression test is green on net8.0 to net11.0, and the #430
console probe now returns `pong`, `sync-pong` and `s1` with no `AddLogging()`.
