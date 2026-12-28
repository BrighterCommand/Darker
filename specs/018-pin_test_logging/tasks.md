# Tasks — 018 Pin Test Logging with a Module Initializer

This task list implements [requirements.md](requirements.md) (issue #435) as designed in [ADR 0028](../../docs/adr/0028-pin-test-logging-with-module-initializer.md) (Accepted). ADR 0028 replaces the `DarkerHostBootstrap` membership rule in [ADR 0026](../../docs/adr/0026-lifetime-scope-validation.md). ADR 0026's rule against disposing a provider whose `ILoggerFactory` is real still applies.

**This spec is structural (C1).** It adds no behaviour and no tests. So there is no `TEST + IMPLEMENT` or `CHARACTERISE` task. Each requirement is either a behaviour-preserving restructuring that the existing suite already covers, or a documentation or verification step. The existing tests prove the change: the capture tests, the deliberate-override tests and the #430 regression test must pass unchanged in what they assert (NFR2, AC3). Requirement assumption A1 (a provider added to a `LoggerFactory` reaches loggers the factory created earlier) is proved by the five static-logger capture tests in `Extensions.Tests` passing after T2.1. A new test for A1 would only duplicate them.

**How the phases depend on each other.** Each phase starts only after the one before it is committed and green.
- **Phase 0** records the baseline.
- **Phases 1–3** are one `refactor:` commit each, in ADR 0028 Implementation Approach order (steps 1–3).
- **Phase 4** is the `testing.md` `docs:` commit (step 4).
- **Phase 5** holds the closing checks (step 5, AC7, AC8, AC9).

Phase 2 must come after Phase 1. `Extensions.Tests` references `Core.Tests`, so the `Core.Tests` `Initializer` also runs inside the `Extensions.Tests` process. Phase 3 must come after Phase 2 for the same reason: `Extensions.AspNetCore.Tests` references `Extensions.Tests`.

### Conventions for every task in this file

- **Build and test commands.** Build with `dotnet build Darker.Filter.slnf -c Release`, then test with `dotnet test Darker.Filter.slnf -c Release --no-build`. Run every target framework the build produces: the test projects target net8.0, net9.0, net10.0 and net11.0. "Green" means every test project passes on every framework.
- **STRUCTURAL tasks.**
  - Run each one through `/refactor:tidy-first <change>`.
  - Each STRUCTURAL task is exactly **one `refactor:` commit** (C1, AC9). If you check progress partway through a task, do not commit until the whole task is done.
  - The full suite must be green before and after the commit.
  - The test count for each project must equal the Phase 0 baseline (AC8). If a count changes, stop and explain why in the commit message. Do not adjust tests to restore the count.
- **No weakened assertions (NFR2).** You may change how a test captures logs or restores the global. You may not change what any assertion checks. If a test was passing only because of test order, call it out in the commit message. Do not quietly rewrite it.
- **Nothing under `src/` changes (NFR1, AC7).** `PipelineBuilder<TResult>` is `internal sealed` (`src/Paramore.Darker/PipelineBuilder.cs:16`). Reach it only by name, inside `Initializer`, under the C5 exception. Never add `InternalsVisibleTo`.
- **Licence header.** `.agent_instructions/documentation.md` § Licensing asks for an MIT `#region Licence` block, with the contributor's name and year, at the top of each new source file. Most existing test files have no header, but each new `Initializer.cs` gets the block, with the year 2026, to match Brighter's test initializers.
- **Commit shape (CLAUDE.md).** After each task's own commit, tick its checkbox in this file in a separate `docs:` commit. This applies to every task below and is not repeated in each one.
- **Read before you remove (A2).** Read each file in full before you remove its `[Collection("DarkerHostBootstrap")]` attribute. Do not rely on grep alone. Confirm that the file:
  - does not read the shared capture buffer;
  - does not capture `AdoptionDiagnostics` warnings through its own container;
  - does not re-point `ApplicationLogging.LoggerFactory`;
  - does not dispose a container that registers a real `ILoggerFactory` (ADR 0026);
  - does not touch other process-wide state: `QueryLoggingJsonOptions`, `DarkerActivitySource` or `DarkerMeter`.

  If a file fails any of these checks, it stays in the collection, and the commit message says why.

---

## Phase 0 — Baseline

- [x] **VERIFY: T0.1 — Record the green baseline, test counts and wall-clock time before any change (C1, AC8, NFR4; ADR 0028 step 5 "before step 1")**
  1. On `feature/435-pin_test_logging`, with a clean tree, run the build and the full suite. Both must be green. If not, stop: the work below assumes a green starting point.
  2. Record the passed, failed and skipped counts for each framework of `Paramore.Darker.Core.Tests`, `Paramore.Darker.Extensions.Tests` and `Paramore.Darker.Extensions.AspNetCore.Tests`. Also record the solution total.
  3. Record the wall-clock time of each of the three projects. Use `time dotnet test test/<Project>/<Project>.csproj -c Release --no-build` on an otherwise idle machine. Run each project three times and keep the median.
  4. Record the starting state:
     - the `DarkerHostBootstrap` member counts: 42 files in `Extensions.Tests` and 9 in `Extensions.AspNetCore.Tests`;
     - the 23 `Core.Tests` files that use `LoggerCaptureFixture`;
     - that no `Core.Tests` file other than `Logging/LoggerCaptureFixture.cs` assigns `ApplicationLogging.LoggerFactory`;
     - that no `Core.Tests` file resolves `IQueryProcessor` from a container. This is the premise behind pinning only in `Core.Tests` (ADR decision table).
  5. Write all of these figures into a `## Baseline` section of `specs/018-pin_test_logging/README.md`, and commit that alone as `docs: record spec 018 baseline (#435)`. T5.3 compares against them. The checkbox tick follows in its own `docs:` commit, as for every task.
  - No source change, so no `refactor:` commit.

## Phase 1 — Core.Tests

- [x] **STRUCTURAL: T1.1 — Core.Tests pins the logging global at module load and collapses its logger-binding tag doubles (ADR 0028 step 1; FR1, FR5, FR6, FR7, NFR5, C2–C4; AC1, AC4)**
  - **USE COMMAND**: `/refactor:tidy-first Pin ApplicationLogging in Core.Tests with an Initializer, rebuild LoggerCaptureFixture over Initializer.Factory, and collapse the AsyncReleaseFault/StreamReleaseFault tag doubles`
  - Checklist (one commit):
    1. **Add `test/Paramore.Darker.Core.Tests/Initializer.cs`** (new file) with the MIT licence header:
       - `internal static class Initializer` in the root namespace `Paramore.Darker.Core.Tests`;
       - `public static readonly ILoggerFactory Factory = new LoggerFactory();`;
       - one `[ModuleInitializer] public static void Initialize()` that sets `ApplicationLogging.LoggerFactory = Factory`. It pins only, with no pre-bind.

       Write a doc comment on the class that says:
       - `Factory` is never disposed;
       - the project pins only, because nothing in `Core.Tests` re-points the global (a departure from Brighter's `Core.Tests`, recorded in the ADR);
       - the rule, word for word: *"In a project where anything can re-point the global, any closed type whose static-logger output a test asserts on is pre-bound in that project's `Initializer`."*;
       - the first `Core.Tests` test that resolves `IQueryProcessor` from a container, or overrides the global, makes this project subject to that rule.
    2. **Rebuild `test/Paramore.Darker.Core.Tests/Logging/LoggerCaptureFixture.cs`** (around lines 26–42):
       - the constructor creates `_provider` and calls `Initializer.Factory.AddProvider(_provider)`;
       - remove `_previousFactory`, the global assignment, `Dispose()` and `IDisposable`;
       - keep `CapturedLogs` and `Clear()` as they are;
       - keep `[assembly: AssemblyFixture(typeof(LoggerCaptureFixture))]`;
       - leave `CapturingLoggerProvider`, `CapturingLogger` and `CapturedLogEntry` unchanged.
    3. **Rewrite the fixture's comments** (the file-header comment about "install-before-touch" and the class `<summary>`). They must say that the fixture attaches one provider to `Initializer.Factory` and no longer reads or writes the global. They must also say that the buffer holds entries from every logger bound to the shared factory, so callers filter. Note that the factory passes Trace and above, so the buffer includes Debug entries.
    4. **Collapse the tag doubles.** In `test/Paramore.Darker.Core.Tests/TestDoubles/`, make these types non-generic:
       - `AsyncReleaseFaultQuery`, `AsyncReleaseFaultResult`, `AsyncReleaseFaultHandler`;
       - `StreamReleaseFaultQuery`, `StreamReleaseFaultItem`, `StreamReleaseFaultHandler`.

       Delete `HandlerFaultsTag.cs`, `EveryComponentFaultsTag.cs` and `StreamHandlerFaultsTag.cs`.
    5. **Update the three facts of `AsyncTeardownReleaseFaultTests`** in `test/Paramore.Darker.Core.Tests/When_the_handler_faults_on_release_in_execute_async_should_release_the_decorators_dispose_the_lifetime_and_log_one_error.cs`:
       - drop the type arguments;
       - make the private helper `AsyncProcessor<TTag>` (around line 120) non-generic.
  - Risk checks before committing:
    - **The tag collapse leaves asserted values unchanged.** `nameof(AsyncReleaseFaultHandler<HandlerFaultsTag>)` and `nameof(AsyncReleaseFaultHandler)` both give `"AsyncReleaseFaultHandler"`. The same holds for `StreamReleaseFaultHandler`. The error filters still match on `ReferenceEquals(e.Exception, fault)`. Diff the assertion lines and confirm that only type arguments changed.
    - The first two facts now share `PipelineBuilder<AsyncReleaseFaultResult>`. This is safe because each picks out its entries by exception identity (ADR step 1). Confirm that no other `Core.Tests` file uses these doubles: grep shows only this test file and the doubles themselves.
    - The `QueryLoggingJsonOptions`, `QueryLoggingJsonOptionsOrdering` and `DarkerActivitySource` collections stay untouched.
  - Done when the build and full suite are green, the `Core.Tests` counts match T0.1, and `git diff --stat` touches only `test/Paramore.Darker.Core.Tests/`. Commit as `refactor: pin Core.Tests logging with a module initializer (#435)`.

## Phase 2 — Extensions.Tests

- [x] **STRUCTURAL: T2.1 — Extensions.Tests pins and pre-binds its asserted static loggers, captures through the shared factory, and frees its host-only tests from serialisation (ADR 0028 step 2; FR1–FR7, NFR2, NFR3, NFR5, C5, A1–A3; AC1–AC5)**
  - Depends on T1.1.
  - **USE COMMAND**: `/refactor:tidy-first Pin and pre-bind ApplicationLogging in Extensions.Tests with an Initializer, move static-logger capture onto Initializer.Factory, restore Initializer.Factory in deliberate overrides, and remove DarkerHostBootstrap from host-only tests`
  - This is one task and one `refactor:` commit (C1). The sub-steps cannot be committed separately anyway: step 2 removes `LoggerCaptureFixture.Provider`, which the five capture files use, so steps 2 and 3 must land together. Run the project's tests after step 5, as an intermediate check only, before you remove any collection attributes. Because of its size, this task is better run under `/spec:implement` than under an unattended loop; either way, run the project's tests after each later numbered step, without committing.
  - Checklist:
    1. **Add `test/Paramore.Darker.Extensions.Tests/Initializer.cs`** (new file) with the MIT licence header:
       - `internal static class Initializer` in namespace `Paramore.Darker.Extensions.Tests`;
       - `public static readonly ILoggerFactory Factory = new LoggerFactory();`;
       - `[ModuleInitializer] Initialize()` sets `ApplicationLogging.LoggerFactory = Factory`, then calls `RuntimeHelpers.RunClassConstructor(t.TypeHandle)` for exactly these seven types:
         - `PipelineBuilder<ThrowingDisposeDependencyResult>`
         - `PipelineBuilder<AsyncOnlyDisposableResult>`
         - `PipelineBuilder<AsyncTeardownResult>`
         - `PipelineBuilder<AsyncTeardownStreamItem>`
         - `PipelineBuilder<FaultingAsyncDisposeResult>`
         - `PipelineBuilder<FaultingAsyncDisposeStreamItem>`
         - `QueryLoggingDecorator<IQuery<ExtensionsLoggingTestQuery.Result>, ExtensionsLoggingTestQuery.Result>` (public, so use `typeof`; the query argument is `IQuery<TResult>` because `PipelineBuilder` closes every decorator over it)

       Build each `PipelineBuilder` entry through one private helper. The helper resolves ``typeof(QueryProcessor).Assembly.GetType("Paramore.Darker.PipelineBuilder`1", throwOnError: true)`` and calls `MakeGenericType(result)`. A rename then fails the run at once (C5).

       Write a doc comment that:
       - lists each pre-bound type with the test file that asserts on it (the ADR pre-bind table);
       - states the rule sentence word for word;
       - names the types left out on purpose, and why:
         - `QueryProcessor`, because no test here asserts on its output;
         - the deliberate-override types `LoggingFaultReleaseResult`, `LoggingFaultLifetimeResult`, `DebugLogFaultResult<TTag>`, `LoggingFaultAsyncResult<TTag>` and `LoggingFaultStreamItem<TTag>`, because those tests need their loggers to bind to the override, and pre-binding one makes its test pass without checking anything;
       - records that naming the internal `PipelineBuilder` by reflection is the single C5 exception, allowed only inside `Initializer`;
       - says `Factory` is never disposed.
    2. **Rebuild `test/Paramore.Darker.Extensions.Tests/Logging/LoggerCaptureFixture.cs`** (around lines 22–47):
       - the constructor calls `Initializer.Factory.AddProvider(_provider)`;
       - remove `_previousFactory`, the global swap, `Provider`, `Dispose()` and `IDisposable`;
       - keep `CapturedLogs`, `Clear()` and the `[assembly: AssemblyFixture]` line;
       - rewrite the file-header comment and the `<summary>` as in T1.1 step 3, and note that Debug entries now land in this buffer, because the shared factory passes Trace and above where `AddLogging` passed Information and above;
       - leave `CapturingLoggerProvider`, `CapturingLogger` and `CapturedLogEntry` unchanged. `Extensions.AspNetCore.Tests` uses them.
    3. **Move static-logger capture onto the shared factory.** In each of the five files below, remove `services.AddLogging(b => b.AddProvider(_logs.Provider))`, plus any comment saying that `AddDarker` resets the global. Each test keeps calling `_logs.Clear()` first and asserting on `_logs.CapturedLogs`, with its existing level and message filters. The five files, all in `test/Paramore.Darker.Extensions.Tests/Logging/`:
       - `When_a_scoped_service_throws_on_dispose_inside_the_per_query_scope_should_return_the_result_and_log_at_error.cs`
       - `When_execute_tears_down_a_scope_holding_an_IAsyncDisposable_only_service_should_log_error_and_return_result.cs`
       - `When_execute_async_completes_with_an_IAsyncDisposable_only_service_should_await_its_dispose_async.cs`
       - `When_a_scoped_service_faults_in_dispose_async_on_execute_async_should_return_the_result_and_log_at_error.cs`
       - `When_AddJsonQueryLogging_called_should_configure_json_options.cs`

       If a test registered `AddLogging` only to carry the provider, decide whether the container still needs `AddLogging()`. Keep a bare `AddLogging()` only if the test depends on a real container `ILoggerFactory`. Otherwise drop it, and `BuildQueryProcessor` falls back to `NullLoggerFactory`. Either way, do not dispose a provider that owns a real factory (ADR 0026).

       Leave these exactly as they are: the adoption-warning files, `TestDoubles/AmbientProbeScenario.cs`, and the three pipeline-validation capture files (they capture through their host's injected `ILogger<T>`).
    4. **Restore `Initializer.Factory` in the deliberate overrides (FR4, AC3).** In each `finally` that now restores a captured `previousFactory`, restore `Initializer.Factory` instead, and remove the `previousFactory` local. The files, all in `Logging/`:
       - `When_the_logging_provider_throws_on_the_debug_message_that_starts_teardown_should_still_return_the_result.cs`
       - `When_the_logging_provider_throws_while_teardown_logs_a_lifetime_fault_should_still_return_the_result.cs`
       - `When_the_logging_provider_throws_while_async_teardown_logs_a_lifetime_fault_on_execute_async_should_still_return_the_result.cs`
       - `When_the_container_registers_no_logger_factory_should_fall_back_to_the_null_logger_factory.cs` (the #430 regression test)

       The container-based override facts have no `finally` today. Wrap each of them in `try { … } finally { ApplicationLogging.LoggerFactory = Initializer.Factory; }`. These facts re-point the global through `services.AddLogging(b => b.AddProvider(new ThrowingLoggerProvider()))` and `BuildQueryProcessor`. They are the first fact of the sync teardown file (around line 15) and the two facts of the async teardown file that use the helper at around line 112. Do not change any assertion.

       These files keep their collection membership. Confirm that none of the closed types they use is on the pre-bind list.
    5. **Comment the tag doubles that stay (FR6, AC5).** Give each tag-generic type in `test/Paramore.Darker.Extensions.Tests/TestDoubles/` a comment saying why the tag must stay: a deliberate-override test needs a closed type that no other test has bound, so that its logger binds to the throwing factory. The types are:
       - `DebugLogFaultQuery<TTag>`, `DebugLogFaultResult<TTag>`
       - `LoggingFaultAsyncQuery<TTag>`, `LoggingFaultAsyncResult<TTag>`
       - `LoggingFaultStreamQuery<TTag>`, `LoggingFaultStreamItem<TTag>`
       - the marker types `DebugLogFaultSyncTag`, `DebugLogFaultAsyncTag`, `ReleaseFaultTag` and `LifetimeFaultTag`

       Rewrite the existing comment on `DebugLogFaultQuery` to give this reason. Today it says "so each fact gets its own PipelineBuilder<TResult>", which is a reason that no longer applies on its own. Rewrite the existing comment on `LifetimeFaultTag` to the same reason. Use the same wording in every comment. Grep `TestDoubles/` for both `<TTag>` and `class \w*Tag\b` to make sure none is missed. Ordinary named result doubles need no comment.
    6. **Remove `[Collection("DarkerHostBootstrap")]` from the 20 files that meet a "No" row of the ADR collection table.** Before each removal, apply the Read before you remove check from the Conventions.
       - 7 host-only files in the project root:
         - `When_AddDarkerScopeProvider_is_called_twice_should_use_the_later_provider_and_keep_one_registration_of_each.cs`
         - `When_an_ambient_scope_is_offered_should_ignore_it_and_dispose_each_owned_scope.cs`
         - `When_both_run_in_one_adopted_scope_should_create_a_decorator_each_resolving_the_ambient_dependency.cs`
         - `When_both_run_in_one_adopted_scope_should_resolve_the_same_scoped_handler_instance.cs`
         - `When_executing_an_async_query_should_resolve_the_ambient_instance_and_leave_the_ambient_scope_alone.cs`
         - `When_executing_with_an_adopted_scope_should_give_handler_and_decorator_the_ambient_instance.cs`
         - `When_the_owner_disposes_the_scope_while_the_pipeline_is_built_should_surface_ObjectDisposedException.cs`

         These files dispose their provider with `using var provider`. Confirm that none of them registers `AddLogging` or any other real `ILoggerFactory`.
       - 10 host-only files in `PipelineValidation/`:
         - `When_lifetime_validation_runs_should_create_no_handler_or_scope_provider.cs`
         - `When_only_start_async_is_called_should_validate.cs`
         - `When_services_start_concurrently_should_still_validate_before_any_hosted_service_starts.cs`
         - `When_start_async_is_called_twice_should_validate_once.cs`
         - `When_the_host_starts_should_validate_before_any_hosted_service_starts.cs`
         - `When_the_host_starts_with_an_inert_scope_affinity_should_fail_start.cs`
         - `When_ValidateAll_is_called_should_create_no_scope.cs`
         - `When_ValidatePipelines_is_called_twice_should_take_throw_on_error_from_the_last_call.cs`
         - `When_validation_finds_an_error_and_throw_on_error_is_true_should_fail_host_start.cs`
         - `When_validation_runs_should_create_no_handler_or_decorator.cs`

         Two call `AddLogging()`, and the others build a `Host`, so all of them own a real `ILoggerFactory`. Confirm that none disposes its provider or host.
       - 3 pipeline-validation capture files in `PipelineValidation/`:
         - `When_the_only_finding_is_a_duplicate_scope_provider_should_let_the_host_start.cs`
         - `When_validation_finds_errors_and_throw_on_error_is_false_should_log_and_start.cs`
         - `When_validation_finds_only_warnings_should_log_them_and_start.cs`

         Confirm that each one captures only through its host's injected `ILogger<T>` and never resolves `IQueryProcessor`.
       - **22 files keep the attribute:**
         - the 9 files in `Logging/` (5 shared-buffer readers, 3 deliberate overrides, and the #430 test);
         - 6 root files that capture `AdoptionDiagnostics` through their own container:
           - `When_executing_a_query_should_resolve_the_ambient_instance_and_leave_the_ambient_scope_alone.cs`
           - `When_executing_many_queries_should_resolve_from_the_root_and_log_one_warning.cs`
           - `When_executing_many_queries_with_a_transient_handler_should_use_an_owned_scope_each_and_log_one_warning.cs`
           - `When_executing_many_queries_without_a_scope_provider_should_use_an_owned_scope_each_and_log_one_warning.cs`
           - `When_no_scope_is_ambient_should_use_an_owned_scope_each_query_and_log_no_warning.cs`
           - `When_the_registered_affinity_differs_from_the_default_should_use_the_registered_affinity.cs`
         - the 7 `AmbientProbeScenario` files (`When_queries_reach_the_probe_together_…` and the six `When_the_offered_…` and `When_the_ambient_scope_was_disposed_…` files).

         If your reading produces a different 20/22 split, stop and reconcile it with ADR 0028 before you commit.
    7. **Update `test/Paramore.Darker.Extensions.Tests/Logging/DarkerHostBootstrapCollection.cs`.** Replace the `<summary>` with the ADR text: *"Serialises tests that read a provider attached to the shared logger factory, capture `AdoptionDiagnostics` warnings through their own container, or re-point `ApplicationLogging.LoggerFactory` on purpose. Host tests that do none of these do not belong here."* Add a pointer to `Initializer` for the pre-bind rule. Keep the collection name and `DisableParallelization = true`, because ADRs 0026 and 0027 refer to the name.
  - Risk checks before committing:
    - **A1 holds.** The five capture tests from step 3 pass. The fixture attaches its provider after `Initializer` has already pre-bound their loggers, so a pass proves that `LoggerFactory.AddProvider` reaches loggers created earlier. If any of them fails because the buffer is empty, stop. A1 is broken for this factory type, and the design must be revisited.
    - **A negative assertion is no longer vacuous.** `When_execute_async_completes_with_an_IAsyncDisposable_only_service_…` asserts that no Error was logged. Its logger now writes to `Initializer.Factory`.
    - **Order-dependence check (NFR2).** Did any test pass before only because of test order? In particular: does a capture test now see extra Debug entries that its filters do not exclude? If so, name it in the commit message. Do not loosen its assertion.
    - **Referenced-initializer risk.** The `Core.Tests` `Initializer` now runs in this process at the first use of a `Core.Tests` type. That re-points the global to a live, never-disposed factory. Confirm that no serialised test here uses a `Core.Tests` type, as ADR 0028 Risks says.
    - `DarkerActivitySourceCollection` stays untouched.
  - Done when the build and full suite are green, the `Extensions.Tests` counts match T0.1, `grep -rl 'Collection("DarkerHostBootstrap")' test/Paramore.Darker.Extensions.Tests` lists exactly 22 files, `grep -rn 'AddProvider(_logs.Provider)'` finds nothing, and the diff touches only `test/Paramore.Darker.Extensions.Tests/`. Commit as `refactor: pin and pre-bind Extensions.Tests logging with a module initializer (#435)`.

## Phase 3 — Extensions.AspNetCore.Tests

- [x] **STRUCTURAL: T3.1 — Extensions.AspNetCore.Tests pins the logging global and frees its host-only tests from serialisation (ADR 0028 step 3; FR1, FR6, FR7, NFR5; AC1, AC5)**
  - Depends on T2.1.
  - **USE COMMAND**: `/refactor:tidy-first Pin ApplicationLogging in Extensions.AspNetCore.Tests with an Initializer and remove DarkerHostBootstrap from its seven host-only tests`
  - Checklist (one commit):
    1. **Add `test/Paramore.Darker.Extensions.AspNetCore.Tests/Initializer.cs`** (new file) with the MIT licence header. It has the same shape as the `Core.Tests` one and pins only:
       - `internal static class Initializer` in namespace `Paramore.Darker.Extensions.AspNetCore.Tests`;
       - `public static readonly ILoggerFactory Factory`;
       - a `[ModuleInitializer]` that sets the global.

       Write a doc comment that says:
       - the project pins only for NFR5 consistency, because it asserts on no static logger;
       - unlike Brighter, it does not serialise the whole assembly and does not reset the global after each test (the ADR gives the reason);
       - the rule sentence word for word.
    2. **Remove `[Collection("DarkerHostBootstrap")]` from the seven host-only files.** Apply the Read before you remove check first. The files are:
       - `When_a_query_runs_inside_a_request_should_join_the_request_scope_whatever_the_call_order.cs`
       - `When_a_query_runs_inside_a_request_should_not_join_the_request_scope_and_dispose_its_own.cs`
       - `When_a_sync_query_runs_in_a_request_should_resolve_the_request_instance_and_not_dispose_it.cs`
       - `When_requests_run_in_succession_should_adopt_each_requests_own_scope.cs`
       - `When_the_request_ends_before_the_first_move_next_should_enumerate_in_an_owned_scope.cs`
       - `When_the_request_scope_is_registered_with_a_transient_handler_lifetime_should_report_inert_scope_affinity.cs`
       - `When_the_service_collection_is_null_should_throw_naming_the_services_parameter.cs`

       None of these registers `AddLogging`. Confirm this for each, including `RequestHost` in the sync-query file.
    3. **Keep the two `AdoptionDiagnostics` capture tests in the collection, with no other change:**
       - `When_queries_run_inside_a_request_should_not_adopt_the_request_scope_and_log_one_warning.cs`
       - `When_there_is_no_http_context_should_use_an_owned_scope_each_query_and_log_no_warning.cs`

       Removing either one would open the race named in the ADR Risks table.
    4. **Update `test/Paramore.Darker.Extensions.AspNetCore.Tests/DarkerHostBootstrapCollection.cs`.** Use the same doc-comment text as T2.1 step 7. Keep the name and `DisableParallelization = true`. The collection still has members, so its definition stays (FR6).
  - Risk check: the two adoption tests use `Extensions.Tests`' `CapturingLoggerProvider`, which triggers the `Extensions.Tests` `Initializer` in this process. Confirm that both tests still pass. They should, because their container factory becomes the global through `BuildQueryProcessor` in the serialised phase (ADR Risks).
  - Done when the build and full suite are green, the AspNetCore counts match T0.1, exactly two files keep the attribute, and the diff touches only `test/Paramore.Darker.Extensions.AspNetCore.Tests/`. Commit as `refactor: pin Extensions.AspNetCore.Tests logging with a module initializer (#435)`.

## Phase 4 — Documentation

- [x] **DOC: T4.1 — `testing.md` explains how to test log output and records the C5 exception (ADR 0028 step 4; FR7, C5; AC6)**
  - Depends on T3.1.
  - Add a *Testing log output* section to `.agent_instructions/testing.md`. Place it after *No InternalsVisibleTo* and before *Exploratory Tests for Implementation Details*, or wherever the existing structure reads best. It states:
    1. The pin: each affected project has an `Initializer` whose `[ModuleInitializer]` sets `ApplicationLogging.LoggerFactory` to `Initializer.Factory`. The factory is never disposed.
    2. The pre-bind rule sentence, word for word, with a pointer to `test/Paramore.Darker.Extensions.Tests/Initializer.cs`. A contributor who adds a static-logger capture test must add its closed type to the list. Never add a deliberate-override type to it.
    3. The capture route for static loggers: inject `LoggerCaptureFixture`, call `Clear()` first, read `CapturedLogs`, and filter by level and message, because the buffer is shared and includes Debug entries. Never use `AddLogging(b => b.AddProvider(...))` to capture a static logger.
    4. The routes that stay per-container: `AdoptionDiagnostics` warnings (the test stays in `DarkerHostBootstrap`), and an `ILogger<T>` injected by the test's own host (no collection needed if the test never resolves `IQueryProcessor`).
    5. When a test still belongs in `DarkerHostBootstrap`, using the three reasons from the collection doc comment. A host-only test that does none of these does not belong there. A test that leaves must not dispose a container that owns a real `ILoggerFactory` (ADR 0026).
    6. Deliberate overrides restore `Initializer.Factory` in `finally`, and use closed types that nothing has pre-bound.
    7. **The C5 exception:** an `Initializer` may name an internal `Paramore.Darker` type by reflection, only to run its class constructor. This is never allowed in a test body. A rename must fail the run loudly.
  - Follow `.agent_instructions/documentation.md` writing rules. Commit as `docs: document testing log output with the pinned factory (#435)`, separate from the `refactor:` commits (AC9).

## Phase 5 — Verification

- [x] **VERIFY: T5.1 — No production change across the work (NFR1; AC7)**
  - Depends on T4.1.
  - Run `git diff master...HEAD -- src/`. It must be empty.
  - Also run `git diff master...HEAD --stat`. Confirm the only changed paths are under the three test projects, `.agent_instructions/testing.md` and `specs/018-pin_test_logging/`, plus the ADR and spec commits already on the branch.

- [x] **VERIFY: T5.2 — The log-asserting suites are stable across repeated runs, a changed order and parallel execution (NFR3; AC8; ADR 0028 step 5)**
  - Depends on T4.1.
  1. Confirm that parallelisation is on. No `xunit.runner.json` or assembly attribute should disable it in the three projects (none exists at T0.1).
  2. Run each of `Core.Tests`, `Extensions.Tests` and `Extensions.AspNetCore.Tests` **five times in a row** with `dotnet test test/<Project>/<Project>.csproj -c Release --no-build`, on every framework. Every run must be green. Record any failure with the test name and framework. A failure here is a finding to fix before the PR, not a flaky test to ignore.
  3. **Changed order.** xunit.v3 3.2.2 test projects are executables. The projects target several frameworks, so `dotnet run` needs `-f`. List the runner options with `dotnet run --project test/<Project> -c Release -f net9.0 --no-build -- -?`.
     - If a seed or randomisation option exists (xunit.v3 offers `-seed <n>`), run each project with two different seeds, on every framework (`-f net8.0` … `-f net11.0`). Record the seeds.
     - If ordering can be changed only through a custom `TestCaseOrderer` or `TestCollectionOrderer`, do not add one in the committed code. Write down that xunit.v3 offers no runtime order switch, and that NFR3's order check rests on the repeated runs and on binding no longer depending on order.
  4. **Collection scheduling.** Confirm that xunit.v3 still runs `DisableParallelization` collections after the parallel tests. Check the xunit.v3 documentation or release notes for 3.2.x. Alternatively, run once with diagnostic messages on (`-diagnostics`, or `"diagnosticMessages": true` passed on the command line, not committed) and look at the start and end timestamps of `DarkerHostBootstrap` members against the parallel tests. Record what you found. If the order has changed, note that ADR 0028 Risks says only unlisted types are affected.
  - No source change. Write the results into a `## Stability` section of `specs/018-pin_test_logging/README.md`, and commit that alone as `docs: record spec 018 stability runs (#435)`, before the tick commit.

- [x] **VERIFY: T5.3 — Suite time does not regress, test counts are unchanged, and the commit shape is right (NFR4, NFR2; AC8, AC9)**
  - Depends on T5.2.
  1. Re-measure each project's wall-clock time exactly as in T0.1 (median of three, same machine, idle) and compare with the baseline. Expect `Extensions.Tests` and `Extensions.AspNetCore.Tests` to be the same or faster, because 27 files moved to parallel. If any project is slower beyond run-to-run noise, investigate before raising the PR, and record the finding.
  2. Compare the per-project and per-framework passed and skipped counts with T0.1. They must be identical.
  3. Run `git log master..HEAD --oneline` and confirm the shape:
     - exactly three `refactor:` commits, one each for Core.Tests, Extensions.Tests and Extensions.AspNetCore.Tests;
     - one `docs:` commit for `testing.md`;
     - the `docs:` record commits from T0.1, T5.2 and this task;
     - a `docs:` tick commit after each task;
     - no `feat:` or `test:` commits.
  4. Run a final build and full suite. Both must be green.
  - Write the after-figures and the comparison into the README `## Baseline` section, beside the T0.1 figures, and commit that alone as `docs: record spec 018 results (#435)` before the tick commit.

---

## Coverage cross-reference

### Requirements → tasks

| Item | Task(s) |
| --- | --- |
| FR1 Pinned factory | T1.1 (1), T2.1 (1), T3.1 (1); confirmed project list from ADR decision table checked in T0.1 (4) |
| FR2 Deterministic binding | T2.1 (1) seven pre-binds; T1.1/T3.1 doc comments say why none are needed; T5.2 |
| FR3 One capture route | T2.1 (3); exemptions kept in T2.1 (3) and T3.1 (3) |
| FR4 Deliberate overrides still work | T2.1 (4), (1) exclusion list |
| FR5 Retire the assembly fixtures | T1.1 (2–3), T2.1 (2) |
| FR6 Remove workarounds | T1.1 (4–5) tag collapse; T2.1 (5–7); T3.1 (2–4) |
| FR7 Documentation matches | T1.1 (1, 3), T2.1 (1, 2, 7), T3.1 (1, 4), T4.1 |
| NFR1 No production change | Conventions; T5.1 |
| NFR2 Behaviour-preserving | Conventions; risk checks in T1.1 and T2.1; T5.3 (2) |
| NFR3 Stable across orders and parallelism | T5.2 |
| NFR4 Suite time does not regress | T0.1 (3), T5.3 (1) |
| NFR5 Consistency with Brighter | `Initializer` / `Factory` / `[ModuleInitializer]` shape in T1.1, T2.1, T3.1; departures written into the doc comments |
| C1 tidy-first, one `refactor:` per project, green before and after | T1.1, T2.1, T3.1; T5.3 (3) |
| C2 net8+/9+ supports ModuleInitializer and RunClassConstructor | Conventions (all TFMs); T0.1, T5.3 builds |
| C3 Per-module initializer | One `Initializer` per project (T1.1, T2.1, T3.1); referenced-initializer risk checks in T2.1 and T3.1 |
| C4 Module initializer instead of AssemblyFixture | T1.1, T2.1 (fixture keeps only the capture role) |
| C5 Internal type by reflection only in Initializer | T2.1 (1); T4.1 (7) |
| A1 AddProvider reaches existing loggers | T2.1 risk check (the five capture tests passing) |
| A2 Other process-wide state | Read before you remove (Conventions), applied in T2.1 (6) and T3.1 (2) |
| A3 BuildQueryProcessor still re-points | T2.1 (1) pre-bind at module load; T4.1 (2) unlisted types not asserted |
| AC1 | T1.1, T2.1, T3.1 |
| AC2 | T2.1 (3) plus its done-check grep |
| AC3 | T2.1 (4) |
| AC4 | T1.1 (2), T2.1 (2) |
| AC5 | T2.1 (5–7), T3.1 (2–4) |
| AC6 | T4.1; doc comments in T1.1, T2.1, T3.1 |
| AC7 | T5.1 |
| AC8 | T0.1, each STRUCTURAL done-check, T5.2, T5.3 |
| AC9 | Conventions; T5.3 (3) |

No requirement, NFR, constraint or acceptance criterion is left without a task.

### ADR 0028 decisions → tasks

| ADR decision | Task(s) |
| --- | --- |
| Step 1 (Core.Tests) | T1.1 |
| Step 2 (Extensions.Tests, all five sub-bullets) | T2.1 (1–7) |
| Step 3 (AspNetCore) | T3.1 |
| Step 4 (testing.md) | T4.1 |
| Step 5 (stability, collection scheduling, wall-clock before and after) | T0.1, T5.2, T5.3 |
| Touched: Core.Tests `Initializer` | T1.1 (1) |
| Touched: Core.Tests `LoggerCaptureFixture` | T1.1 (2–3) |
| Touched: Core.Tests `AsyncReleaseFault*` / `StreamReleaseFault*` doubles, the 3 facts, the deleted tags | T1.1 (4–5) |
| Touched: Extensions.Tests `Initializer` | T2.1 (1) |
| Touched: Extensions.Tests `LoggerCaptureFixture` | T2.1 (2) |
| Touched: 5 static-logger capture files | T2.1 (3) |
| Touched: 3 deliberate-override files + #430 test (`finally` added to container overrides) | T2.1 (4) |
| Touched: `LoggingFault*` tag-double comments | T2.1 (5) |
| Touched: 17 host-only + 3 pipeline-validation files | T2.1 (6) |
| Touched: Extensions.Tests collection doc comment | T2.1 (7) |
| Touched: AspNetCore `Initializer` | T3.1 (1) |
| Touched: AspNetCore 7 files and collection doc comment | T3.1 (2, 4) |
| Touched: `testing.md` | T4.1 |
| Pre-bind list: all 7 entries | T2.1 (1) |
| Excluded: `QueryProcessor` and the 5 override types | T2.1 (1) doc comment, (4) confirmation |
| `PipelineBuilder` resolved by name through one helper | T2.1 (1) |
| Collection row: shared-buffer readers stay | T2.1 (6) |
| Collection row: `AdoptionDiagnostics` per-container capture stays | T2.1 (6), T3.1 (3) |
| Collection row: deliberate overrides stay | T2.1 (4, 6) |
| Collection row: host-only tests leave (with the disposal condition) | T2.1 (6), T3.1 (2) |
| Collection row: `ILogger<T>` pipeline-validation capture leaves | T2.1 (6) |
| `Initializer` contract (`Factory` never disposed, loud failure) | T1.1 (1), T2.1 (1), T3.1 (1) |
| `LoggerCaptureFixture` contract (attach once, `CapturedLogs`, `Clear`, no `Provider`, no `Dispose`) | T1.1 (2), T2.1 (2) |
| `DarkerHostBootstrapCollection` doc comment text, name kept | T2.1 (7), T3.1 (4) |
| Unchanged: `CapturingLogger*`, assertions, adoption and `AmbientProbeScenario` routes, other collections, "Nothing" projects | Explicit "leave as is" items in T1.1, T2.1, T3.1 |
| Risk: unlisted asserted type | T1.1 / T2.1 / T3.1 doc comments, T4.1, T5.2 |
| Risk: adoption test leaves the collection | T2.1 (6), T3.1 (3) |
| Risk: override type pre-bound | T2.1 (1, 5) |
| Risk: referenced assembly's initializer | Risk checks in T2.1 and T3.1 |
| Risk: host-only test disposes a real factory | Read before you remove check; T2.1 (6), T3.1 (2) |
| Risk: xunit stops running serial collections after parallel ones | T5.2 (4) |
| Consequence: Debug entries now land in the buffer | T1.1 (3), T2.1 risk check, T4.1 (3) |

No ADR decision is left without a task.

### Scope check

Every task traces back to a requirement or an ADR decision. Three items go beyond the ADR text without changing behaviour: the licence header on each new `Initializer.cs`, recording the baseline figures in the PR or README, and the order-option investigation in T5.2 (3), which NFR3 asks for and leaves the method to the implementor.
