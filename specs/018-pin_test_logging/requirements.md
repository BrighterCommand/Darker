# Requirements

> **Note**: This document captures user requirements and needs. Technical design decisions and implementation details should be documented in an Architecture Decision Record (ADR) in `docs/adr/`.

**Linked Issue**: #435

## Problem Statement

As a **Darker contributor writing or running tests that assert on log output**, I would like every test project to pin `ApplicationLogging.LoggerFactory` to one stable factory before any test runs, **so that** which logger a static field binds to no longer depends on test order. Then I can write a log-asserting test without inventing a fresh result type, and run host-building tests that capture nothing without serialising them.

Today the order-dependence works like this:

- These types each hold a `static readonly ILogger`, created from `ApplicationLogging.LoggerFactory` the first time the closed type is touched in the process. It never rebinds after that: `QueryProcessor`, `PipelineBuilder<TResult>`, `QueryHandler<,>`, `QueryHandlerAsync<,>`, `RetryableQueryDecorator<,>`/`Async`, `FallbackPolicyDecorator<,>`/`Async`, `QueryLoggingDecorator<,>`/`Async` and `StreamQueryLoggingDecorator<,>`.
- Resolving `IQueryProcessor` from the container reassigns the global to the container's `ILoggerFactory` (`ServiceCollectionExtensions.BuildQueryProcessor`). After that, any static logger touched for the first time binds to that container's factory.
- We work around this in two ways:
  - **Serialising host tests.** Host-building tests join `[Collection("DarkerHostBootstrap")]` (`DisableParallelization = true`), which is used by 42 test files in `Extensions.Tests` and 9 in `Extensions.AspNetCore.Tests`.
  - **A result type per test.** Each log-asserting test needs its own `TResult`, often a tag generic (`TTag`, used in 13 files), so that its closed `PipelineBuilder<TResult>._logger` has not already bound to some other factory.
- The same order-dependence makes some symptoms untestable. For example, the #430 symptom (`TypeInitializationException` when the global is null) disappears if an earlier test has already initialised the static logger.

### Current capture paths (survey)

The survey shows four ways tests capture logs today. The design must account for each one:

| # | Path | Where | Notes |
|---|------|-------|-------|
| P1 | Assembly fixture `LoggerCaptureFixture` (`[assembly: AssemblyFixture]`) swaps the global for a capturing factory and restores it on dispose | `Core.Tests`, `Extensions.Tests` | ~30 files use it. Already "install before touch", but done as an assembly fixture, not a module initializer |
| P2 | Container capture: `AddLogging(b => b.AddProvider(...))`, relying on `BuildQueryProcessor` copying the container factory into the global | 17 files in `Extensions.Tests`, 2 in `Extensions.AspNetCore.Tests` | The risk the issue names: once a static logger is pre-bound to the pinned factory, these tests stop seeing that logger's output |
| P3 | A test assigns the global directly (e.g. a throwing provider) and restores it in `finally` | `Extensions.Tests/Logging` (3 files), #430 regression test | These tests set the global on purpose. The pinning must not stop them from working |
| P4 | Scenarios set the global directly | `Tests.AOT` | Not an xunit project; not in scope for change (see Out of Scope) |

## Proposed Solution

Adopt Brighter's test-logging pattern (`tests/Paramore.Brighter.*.Tests/Initializer.cs`) in each affected Darker test project:

- A module initializer sets `ApplicationLogging.LoggerFactory` to a single, stable, test-wide factory before any test in the assembly runs.
- Where order-dependence bites, the initializer forces the relevant static loggers to bind to that factory. Brighter's `Core.Tests` does this with `RuntimeHelpers.RunClassConstructor`.
- Tests that capture a static logger's output add their provider to that shared factory, not to a per-test container factory.

Once this is in place, the per-test result-type workaround and the `DarkerHostBootstrap` collection can be removed wherever they are no longer needed.

## Requirements

### Functional Requirements

- **FR1 — Pinned factory.** Every affected test project has a module initializer that sets `ApplicationLogging.LoggerFactory` to one stable factory before any test runs. Affected projects are those whose tests run Darker pipelines and either assert on logs or bootstrap a host: at least `Core.Tests`, `Extensions.Tests` and `Extensions.AspNetCore.Tests`. The design confirms the full list.
- **FR2 — Deterministic binding.** For each static logger a test asserts on, the type it lives in binds to the pinned factory, whatever order the tests run in. The design chooses which closed types to pre-bind.
- **FR3 — One capture route.** Every log-asserting test captures through the pinned factory, either directly or via a helper over it. No test may rely on `BuildQueryProcessor` copying a container factory into the global in order to see a static logger's output (static-logger capture in path P2 moves). Two kinds of logger never take the static route, and a test that asserts on one may keep capturing through its own container: an `ILogger<T>` that a host injects from its own container, and a non-static logger that creates itself from the global at first use (`AdoptionDiagnostics`), provided the test stays in a non-parallel collection.
- **FR4 — Deliberate overrides still work.** Tests that set the global on purpose (path P3, including the #430 regression test) keep passing. They restore the pinned factory when they finish, not a factory captured from whatever ran before them.
- **FR5 — Retire the assembly fixtures.** The `LoggerCaptureFixture` assembly fixtures (P1) are folded into, or rebuilt on, the module-initializer factory, so each project has one mechanism, not two.
- **FR6 — Remove the workarounds that are no longer needed.** The `DarkerHostBootstrap` collection is removed from any test whose only reason to be in it was that hosts re-pointed the global under static loggers. Tests that read a shared capture buffer, that capture a lazily created non-static logger through their own container, or that re-point the global on purpose, stay in the collection. The collection's doc comment states those reasons once, for every member. In a project where every test is freed, the collection definition is removed too. A new log-asserting test no longer needs a unique result type to dodge a previously bound logger. Existing tag-generic types stay where a test needs a closed type of its own: a deliberate-override test needs one that no other test has bound. Each tag-generic type that stays carries a comment saying why. Ordinary named result doubles are not workarounds and need no comment.
- **FR7 — Documentation matches.** The doc comments on the collection definitions and fixtures, and `.agent_instructions/testing.md`, describe the new pattern: how to capture logs in a test, and when (if ever) a host test still needs serialising. `testing.md` also records the exception that C5 allows.

### Non-functional Requirements

- **NFR1 — No production change.** Nothing under `src/` changes. This includes `ApplicationLogging`, the static loggers and `BuildQueryProcessor`.
- **NFR2 — Behaviour-preserving.** The change is structural. The same tests pass before and after each step, and no assertion is weakened or deleted to make a test pass. A test that only passed because of the order-dependence is called out, not quietly rewritten.
- **NFR3 — Stable across orders and parallelism.** The log-asserting suites pass with parallelisation enabled and in any order. Tests in a non-parallel collection still count as running with parallelisation enabled: the collection serialises its own members, and the rest of the assembly runs in parallel. Repeated runs show no flakiness: at least several consecutive full runs of each affected project, plus at least one run with a randomised or reversed test order if xunit allows it.
- **NFR4 — Suite time does not regress.** Removing serialisation should keep the wall-clock time of the affected test projects the same or lower it.
- **NFR5 — Consistency with Brighter.** The shape and naming (`Initializer`, `[ModuleInitializer]`, a shared factory field) follow Brighter's, so a contributor who knows one codebase recognises the other. Where Darker departs from Brighter, the ADR records why.

### Constraints and Assumptions

- **C1.** Work is done as a structural change through `/refactor:tidy-first`, with one `refactor:` commit per test project. The full suite is green before and after each commit. No new behaviour is added, so `/tdd:test-first` is not the driver.
- **C2.** Test projects target the frameworks the solution builds (.NET 8.0/9.0), so `[ModuleInitializer]` and `RuntimeHelpers.RunClassConstructor` are available.
- **C3.** Each test assembly runs in its own process, so each project needs its own initializer. They cannot share one through `Paramore.Test.Helpers` without care, because a module initializer runs per module.
- **C4.** xunit.v3 is in use. `AssemblyFixture` is available as an alternative, but the module initializer runs earlier (at module load, before xunit discovery touches any type). That is why we prefer it.
- **C5.** A test project's initializer may name an internal type of `Paramore.Darker` by reflection, solely to run that type's class constructor so its static logger binds to the pinned factory. This is a narrow exception to `testing.md`'s rule against coupling tests to implementation details. It applies only inside the initializer, never in a test body, and a rename of the internal type must fail the test run loudly.
- **A1.** A static logger bound to a `LoggerFactory` sees providers added to that factory later, via `LoggerFactory.AddProvider`. Capturing tests depend on this. The design must verify it holds for the factory type chosen.
- **A2.** Some host tests may still need serialising for reasons other than the logging global, such as shared ports or other process-wide state. These keep their collection, with the reason stated (FR6).
- **A3.** `BuildQueryProcessor` still reassigns the global when a host is resolved. In a test process, that leaves the global pointing at a container factory after a host test runs. The design must make sure this does not break FR2 (for example, by pre-binding before any host is built) and say what happens to static loggers first touched after that point.

### Out of Scope

- Any change to production logging: `ApplicationLogging`, static logger fields, or `BuildQueryProcessor` overwriting the global. Making the loggers rebindable or instance-based is a separate design question.
- The #430 fix itself (already in `BuildQueryProcessor`).
- `Tests.AOT` (not an xunit project; its scenarios set the global themselves), `Tests.EndToEnd`, `SampleMinimalApi.Tests` and `Benchmarks`, unless the survey in the design phase finds they suffer the same order-dependence.
- Serialisation that exists for reasons other than the logging global.
- Changing Brighter.

## Acceptance Criteria

- **AC1.** Each affected test project contains a module initializer that pins `ApplicationLogging.LoggerFactory`. Any type the initializer pre-binds is listed, with the reason (FR1, FR2).
- **AC2.** No test in those projects captures a static logger's output only through `AddLogging(b => b.AddProvider(...))` on a container. Capture goes through the pinned factory (FR3).
- **AC3.** The P3 tests and the #430 regression test pass unchanged in what they assert (FR4).
- **AC4.** There is one logging bootstrap mechanism per project. The `LoggerCaptureFixture` assembly fixtures are gone or rebuilt over the initializer (FR5).
- **AC5.** The `DarkerHostBootstrap` collection is removed from every test whose only reason was that hosts re-pointed the global under static loggers. The collection's doc comment states why its remaining members stay. Each tag-generic result type that stays carries a comment saying why (FR6).
- **AC6.** `.agent_instructions/testing.md` and the affected doc comments describe the new pattern (FR7).
- **AC7.** `git diff` across the work shows no change under `src/` (NFR1).
- **AC8.** `dotnet test Darker.Filter.slnf -c Release` is green after every commit. The affected projects pass several consecutive runs with parallelisation enabled, as NFR3 defines it. Test count per project is unchanged unless a removed test is justified in the commit message (NFR2, NFR3).
- **AC9.** One `refactor:` commit per test project, plus a separate `docs:` commit for spec bookkeeping (C1).

## Additional Context

- Brighter reference implementations:
  - `tests/Paramore.Brighter.Extensions.Tests/Initializer.cs` and `Extensions.AspNetCore.Tests/Initializer.cs` expose a shared `Factory` field and only pin the global. `AspNetCore.Tests` also keeps assembly-wide serialisation and a `[ResetApplicationLogging]` attribute.
  - `tests/Paramore.Brighter.Core.Tests/Initializer.cs` pins the global and then pre-binds closed `RequestHandler<>`, `RequestHandlerAsync<>` and `PipelineBuilder<>` types with `RuntimeHelpers.RunClassConstructor`.
  - The two halves of the pattern appear in different projects in Brighter. Darker's ADR should say which half each Darker project needs.
- Related: #430 (null `ILoggerFactory` fallback; bugfix 0008), spec 005 (built-in decorators merged into core), and the `LoggerCaptureFixture` "install-before-touch" invariant (FR10 of the earlier logging spec).
- Next ADR number: **0028**.
