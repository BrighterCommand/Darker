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
- [ ] **Tasks** — Break the design into implementation tasks (`/spec:tasks`)
- [ ] **Implementation** — Tidy-first implementation of tasks (`/spec:implement`)

## Artifacts

| Phase | File | Status |
|-------|------|--------|
| Requirements | `requirements.md` | Approved |
| Design | ADRs (`.adr-list`) | ADR 0028 accepted |
| Tasks | `tasks.md` | Not started |

## Notes

- **Risk to check first (from the issue):** about 24 capturing tests add their provider through the container (`AddLogging(b => b.AddProvider(...))`) and rely on `BuildQueryProcessor` copying the container's factory into the global. Pre-binding the non-generic static loggers early would hide those logs from them. Survey the capture paths before choosing which types to pre-bind, and move capturing tests to the shared factory where needed.
- If this lands, the `DarkerHostBootstrap` collection and the per-test result-type workaround may be removable; their doc comments and `.agent_instructions/testing.md` would then need updating.
