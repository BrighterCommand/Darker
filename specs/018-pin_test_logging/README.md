# Pin Test Logging with a Module Initializer

**Spec ID:** 018
**Created:** 2026-12-20
**Status:** Requirements
**Issue:** [#435](https://github.com/BrighterCommand/Darker/issues/435)

## Overview

Darker's static loggers (`PipelineBuilder<TResult>`, `QueryProcessor`, `QueryHandler`, `QueryHandlerAsync`, and the retry, fallback and logging decorators) bind to whatever `ApplicationLogging.LoggerFactory` holds the first time each type is touched, and never rebind. Resolving `IQueryProcessor` reassigns that global, so which factory a static logger uses depends on test order. Today we work around this with the `DarkerHostBootstrap` collection (no parallelization) and with a distinct `TResult` per log-asserting Core test.

Proposal: adopt Brighter's pattern. A `[ModuleInitializer]` in each affected test project sets `ApplicationLogging.LoggerFactory` to one stable `LoggerFactory` before any test runs, and forces the relevant static loggers to bind to it with `RuntimeHelpers.RunClassConstructor`. Capturing tests add their `ILoggerProvider` to that factory directly. Reference: Brighter `tests/Paramore.Brighter.Extensions.Tests/Initializer.cs`.

**Scope:** test infrastructure only, no `src` change. Structural: `/refactor:tidy-first`, one `refactor:` commit per test project, full suite green before and after. Separate from #430.

## Status Checklist

- [x] **Requirements** — Define WHAT the feature must do (`/spec:requirements`)
- [x] **Design (ADR)** — Technical design decisions (`/spec:design`)
- [x] **Adversarial Review** — Multiple rounds of critical review (`/spec:review`)
- [x] **Tasks** — Break the design into implementation tasks (`/spec:tasks`)
- [ ] **Implementation** — Tidy-first implementation of tasks (`/spec:implement`)

## Artifacts

| Phase | File | Status |
|-------|------|--------|
| Requirements | `requirements.md` | Approved |
| Design | ADRs (`.adr-list`) | ADR 0028 accepted |
| Tasks | `tasks.md` | Approved |

## Notes

- **Risk to check first (from the issue):** about 24 capturing tests add their provider through the container (`AddLogging(b => b.AddProvider(...))`) and rely on `BuildQueryProcessor` copying the container's factory into the global. Pre-binding the non-generic static loggers early would hide those logs from them. Survey the capture paths before choosing which types to pre-bind, and move capturing tests to the shared factory where needed.
- If this lands, the `DarkerHostBootstrap` collection and the per-test result-type workaround may be removable; their doc comments and `.agent_instructions/testing.md` would then need updating.

## Baseline

Recorded on `feature/435-pin_test_logging` with a clean tree, before any change (T0.1). `dotnet build Darker.Filter.slnf -c Release` succeeded with 0 errors (762 warnings). `dotnet test Darker.Filter.slnf -c Release --no-build` was green: 0 failed, 0 skipped. All of net8.0, net9.0, net10.0 and net11.0 ran.

### Test counts (passed / failed / skipped)

| Project | net8.0 | net9.0 | net10.0 | net11.0 |
|---------|--------|--------|---------|---------|
| `Paramore.Darker.Core.Tests` | 423 / 0 / 0 | 423 / 0 / 0 | 423 / 0 / 0 | 423 / 0 / 0 |
| `Paramore.Darker.Extensions.Tests` | 182 / 0 / 0 | 182 / 0 / 0 | 182 / 0 / 0 | 182 / 0 / 0 |
| `Paramore.Darker.Extensions.AspNetCore.Tests` | 14 / 0 / 0 | 14 / 0 / 0 | 14 / 0 / 0 | 14 / 0 / 0 |

Other test projects (each identical on all four frameworks): `Caching.Tests` 26, `Extensions.Diagnostics.Tests` 27, `SampleMinimalApi.Tests` 5, `Validation.DataAnnotations.Tests` 8, `Validation.FluentValidation.Tests` 11, `Validation.Tests` 9.

**Solution total: 2820 passed, 0 failed, 0 skipped** (705 per framework x 4 frameworks).

### Wall-clock time

`time dotnet test test/<Project>/<Project>.csproj -c Release --no-build` (all frameworks, includes host start-up), three runs each, median kept.

| Project | Run 1 | Run 2 | Run 3 | Median |
|---------|-------|-------|-------|--------|
| `Core.Tests` | 2.95 s | 2.92 s | 3.37 s | **2.95 s** |
| `Extensions.Tests` | 4.50 s | 4.40 s | 4.34 s | **4.40 s** |
| `Extensions.AspNetCore.Tests` | 2.10 s | 1.70 s | 1.82 s | **1.82 s** |

### Starting state (verified by grep)

- `DarkerHostBootstrap` members: **42** files in `Extensions.Tests` and **9** in `Extensions.AspNetCore.Tests`. A raw grep for the name finds 43 and 10 files, because each project also holds its `DarkerHostBootstrapCollection.cs` definition. No other test project mentions it.
- `LoggerCaptureFixture` is used by **23** `Core.Tests` files. A raw grep finds 24, because it also matches `Logging/LoggerCaptureFixture.cs`, the fixture itself.
- No `Core.Tests` file other than `Logging/LoggerCaptureFixture.cs` assigns `ApplicationLogging.LoggerFactory`. That file does so at lines 33 (set) and 42 (restore in `Dispose`).
- No `Core.Tests` file resolves `IQueryProcessor` from a container. There are no hits for `ServiceCollection`, `IServiceCollection`, `ServiceProvider`, `GetService`, `GetRequiredService`, `AddDarker` or `Microsoft.Extensions.DependencyInjection`. The `IQueryProcessor` mentions are fields built from `QueryProcessor` directly. This confirms the premise behind pinning only in `Core.Tests`.

### Results after the work (T5.3)

Re-measured after Phases 1–4, with the same commands as the baseline.

| Project | Baseline median | After median (3 runs) | Change |
|---------|-----------------|-----------------------|--------|
| `Core.Tests` | 2.95 s | **2.90 s** (2.90, 2.92, 2.67) | same |
| `Extensions.Tests` | 4.40 s | **4.06 s** (4.13, 4.06, 3.98) | faster |
| `Extensions.AspNetCore.Tests` | 1.82 s | **1.59 s** (1.67, 1.58, 1.59) | faster |

- **Machine noise.** The machine was not idle: the load average was 14–18, and 36 during one earlier pass. Two earlier passes under heavier load gave medians of 3.20 s, 4.57 s and 2.02 s (python-timed), then 3.59 s, 4.44 s and 1.78 s (shell-timed), all within run-to-run spread of the baseline. The figures in the table come from the quietest pass. None of the runs showed a project consistently slower than its baseline.
- **Counts are identical to the baseline.** On net8.0, net9.0, net10.0 and net11.0: `Core.Tests` 423, `Extensions.Tests` 182, `Extensions.AspNetCore.Tests` 14, with 0 failed and 0 skipped. The solution total is **2820 passed, 0 failed, 0 skipped**.
- **Commit shape** (`git log master..HEAD`): exactly three `refactor:` commits, one each for `Core.Tests`, `Extensions.Tests` and `Extensions.AspNetCore.Tests`. One `docs:` commit for `testing.md`. The `docs:` record commits for T0.1 and T5.2, and a `docs:` tick after each task. No `feat:` or `test:` commits.
- **Deviation recorded.** The `Extensions.Tests` pre-bind uses `QueryLoggingDecorator<IQuery<ExtensionsLoggingTestQuery.Result>, ExtensionsLoggingTestQuery.Result>`, not the concrete query ADR 0028 names, because `PipelineBuilder` closes every decorator over `IQuery<TResult>`.

## Stability

Recorded after Phases 1–4 (T5.2), on `feature/435-pin_test_logging`, with the build from `dotnet build Darker.Filter.slnf -c Release`. Nothing was changed to take these figures.

- **Parallelisation is on.** No `xunit.runner.json` exists in any test project, and no assembly attribute or `DisableTestParallelization` setting turns it off. A run reports `parallel test collections = on [8 threads]`.
- **Repeated runs.** Each of `Core.Tests`, `Extensions.Tests` and `Extensions.AspNetCore.Tests` ran five times in a row with `dotnet test test/<Project>/<Project>.csproj -c Release --no-build`, covering net8.0, net9.0, net10.0 and net11.0. All 60 framework runs were green, with counts identical to the baseline (423, 182 and 14).
- **Changed order.** xunit.v3 3.2.2 has a seed option: the first runner argument `:<seed>` randomises test order, and a run reports `seed = <n>`. Each project ran with seeds **1234** and **98765** on every framework (`dotnet run --project test/<Project> -c Release -f <tfm> --no-build -- :<seed>`). All 24 runs were green, with no failures, errors or skips.
- **Collection scheduling.** The `-reporter verbose` event stream for `Extensions.Tests` (net9.0) shows every matched `DarkerHostBootstrap` member starting after the last non-member test finished: 33 member tests, 131 non-member tests, and the first member `STARTING` event comes immediately after the last non-member `FINISHED` event. Serialised collections still run after the parallel tests. The pattern did not match 18 of the 182 tests (probably theory cases with arguments in their names), so this covers the 164 matched tests. If the order ever changes, ADR 0028 Risks says only types not on the pre-bind list are affected.
