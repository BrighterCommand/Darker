---
id: 0028-pin-test-logging-with-module-initializer
title: "Pin Test Logging with a Module Initializer"
status: Accepted
author:
  - "Ian Cooper"
created: 2026-12-20
summary: "Core.Tests, Extensions.Tests and Extensions.AspNetCore.Tests each get a Brighter-style Initializer whose [ModuleInitializer] sets ApplicationLogging.LoggerFactory to one shared factory; Extensions.Tests also pre-binds its seven log-asserted closed types with RunClassConstructor, resolving the internal PipelineBuilder by name. Static-logger capture tests read a provider on the shared factory and stay in the DarkerHostBootstrap collection, because they share a buffer. AdoptionDiagnostics tests keep per-container capture. 27 test files that neither read the shared buffer nor override the global leave the collection."
tags:
  - "testing"
  - "logging"
  - "concurrency"
---

# 28. Pin Test Logging with a Module Initializer

Date: 2026-12-20

## Status

Accepted

## Context

A Darker test that asserts on log output can pass or fail depending on which tests ran before it. Darker's pipeline types each write through a static logger, taken once from a process-wide logger factory and never replaced. Building a host replaces that process-wide factory with the host's own. So the factory a logger writes to depends on which test touched the logger first.

Tests work around this today in three ways. They serialise every host-building test. They route capture through each container. They invent a unique result type for each log-asserting test. Each workaround costs parallelism or clarity, and none of them makes the result independent of test order.

### Terms

- **Bind.** A static logger binds when its type initializer calls `ApplicationLogging.CreateLogger`. It keeps the logger from that factory for the life of the process.
- **Shared factory.** One `LoggerFactory` per test project, exposed as `Initializer.Factory`. It is created once and never disposed.
- **Pin.** Set `ApplicationLogging.LoggerFactory` to the shared factory at module load, before any code in the test assembly runs.
- **Pre-bind.** Run a listed closed type's initializer at module load, so its static logger binds to the shared factory before any test can change the global.
- **Re-point.** Any later assignment to the global. `BuildQueryProcessor` re-points it on every resolution of `IQueryProcessor`, and deliberate-override tests re-point it on purpose.
- **Capture buffer.** The entries a `CapturingLoggerProvider` records. A provider added to the shared factory receives every entry that any logger bound to that factory writes.
- **Deliberate override.** A test that re-points the global to a throwing or null factory because the override is the behaviour it tests (path P3 in the requirements).

### Scope

**Parent requirement:** [specs/018-pin_test_logging/requirements.md](../../specs/018-pin_test_logging/requirements.md) (issue #435).

**In scope**

- **FR1 (pinned factory).** `Paramore.Darker.Core.Tests`, `Paramore.Darker.Extensions.Tests` and `Paramore.Darker.Extensions.AspNetCore.Tests` each get an `Initializer` with a `[ModuleInitializer]` that pins the global. The decision table under *The mechanism, end to end* shows why no other test project needs one.
- **FR2 (deterministic binding).** `Extensions.Tests` pre-binds the seven closed types whose static loggers its tests assert on. `Core.Tests` and `Extensions.AspNetCore.Tests` have nothing that needs pre-binding. Core.Tests never re-points the global, and AspNetCore.Tests asserts on no static logger.
- **FR3 (one capture route).** Tests that assert on a static logger read the fixture's provider, which is attached to the shared factory. Two kinds of logger never take the static route, and FR3 lets their tests keep capturing through their own container. The three pipeline-validation capture tests assert on an `ILogger<T>` their host injects. The adoption-warning tests assert on `AdoptionDiagnostics`, which creates its logger from the global at its first warning, and they stay in the serialised collection.
- **FR4 (deliberate overrides).** The three `When_the_logging_provider_throws_*` files and the #430 regression test restore `Initializer.Factory` instead of whatever factory they found. The closed types they use stay off every pre-bind list.
- **FR5 (one mechanism).** Both `LoggerCaptureFixture` classes are rebuilt over the shared factory. They add their provider to it and no longer replace or restore the global.
- **FR6 (remove workarounds).** 20 of 42 `DarkerHostBootstrap` members in `Extensions.Tests` and 7 of 9 in `Extensions.AspNetCore.Tests` leave the collection. The rest stay, and the collection's doc comment gives the reason once for all of them: a shared capture buffer, per-container capture of `AdoptionDiagnostics`, or a deliberate override. The `Core.Tests` tag doubles collapse to plain types, because their only reason was logger binding. The `Extensions.Tests` tag doubles stay, and each gets a comment saying why.
- **FR7 (documentation).** The `Initializer`, fixture and collection doc comments are updated, and `.agent_instructions/testing.md` gains a section on testing log output.
- **NFR1 (no production change).** Nothing under `src/` changes. The internal `PipelineBuilder<TResult>` is pre-bound by reflection, not by widening it.
- **NFR2 (behaviour-preserving).** No assertion changes what it checks. There is one `refactor:` commit per test project, and the full suite runs before and after each one.
- **NFR3 (stable across orders).** Binding no longer depends on order. Capturing tests stay in a non-parallel collection, which NFR3 counts as running with parallelisation enabled.
- **NFR4 (suite time).** 27 test files move from serialised to parallel execution, and no test moves the other way. Implementation step 5 records the wall-clock time before and after.
- **NFR5 (consistency with Brighter).** Every project uses the same `Initializer` / `Factory` / `[ModuleInitializer]` shape. Each departure from Brighter is recorded under *Technology Choices*, except the choice not to register the shared factory in every container, which Alternative 2 records.
- **C5 (internal type by reflection).** The `Extensions.Tests` initializer names the internal `PipelineBuilder<TResult>` by reflection, only to run its class constructor. C5 allows this one exception to `testing.md`, and `testing.md` records it.
- **Collection membership.** This ADR replaces the test convention in [0026-lifetime-scope-validation](0026-lifetime-scope-validation.md)'s Implementation Approach that every test building a host with real logging joins `DarkerHostBootstrap`. Membership now follows the collection table under *The mechanism, end to end*. The rule in ADR 0026 that a test never disposes a provider whose `ILoggerFactory` is real still holds.

**Out of scope**

- Changing production logging: rebindable or instance loggers, or stopping `BuildQueryProcessor` from re-pointing the global. Requirement NFR1 forbids this, and no ADR yet covers it.
- `Paramore.Darker.Tests.EndToEnd` and `Paramore.Darker.SampleMinimalApi.Tests`, which are real-host projects covered by [0027-end-to-end-verification-outside-developer-tests](0027-end-to-end-verification-outside-developer-tests.md). Also out of scope: `Paramore.Darker.Tests.AOT`, which sets the global itself, and `Paramore.Darker.Benchmarks`.
- The `QueryLoggingJsonOptions`, `QueryLoggingJsonOptionsOrdering`, `DarkerActivitySource` and `DarkerMeter` collections. They serialise other process-wide statics (see [0012-json-serializer-swap](0012-json-serializer-swap.md)), not the logging global.
- The #430 fix itself, which is already in `BuildQueryProcessor` (bugfix 0008).

### The problem: a static logger keeps whichever factory it met first

| What ran before the closed type was first used | Factory the static logger binds to | What a capturing test sees |
| --- | --- | --- |
| Nothing (the default) | `new LoggerFactory()` from `ApplicationLogging`, or a fixture's factory | Its own fixture's entries, if the fixture ran first |
| A host test resolved `IQueryProcessor` | That host's container factory, for the rest of the process | Nothing, unless its provider is in that container |
| A deliberate-override test was inside its `try` block | The throwing or null factory | Nothing, or a thrown logging fault |
| Another test used the same result type | Whatever that other test had installed | The other test's sink, not its own |

The consequences follow from the table:

- **Order decides pass or fail.** A log-asserting test passes when it is the first to use its closed type, and fails when it is not.
- **Unique types multiply.** Each log-asserting test invents its own `TResult`, often a tag generic, so that no other test can have used that closed type first.
- **Host tests serialise.** 42 test files in `Extensions.Tests` and 9 in `Extensions.AspNetCore.Tests` join `[Collection("DarkerHostBootstrap")]`, a collection with parallelisation disabled. They do this only so that hosts do not re-point the global under one another.
- **Negative assertions go vacuous.** A test that asserts "no Error was logged" passes when the logger is bound to some other factory. It has not checked anything.

The mechanism is two lines of production code. `ApplicationLogging.LoggerFactory` is a settable static. `BuildQueryProcessor` assigns the container's factory to it, or `NullLoggerFactory.Instance` when the container has none, every time it builds a processor. The static loggers are in `QueryProcessor`, `PipelineBuilder<TResult>`, `QueryHandler<,>`, `QueryHandlerAsync<,>`, the retry and fallback decorators, and the three logging decorators. `QueryLifetimeScope` receives `PipelineBuilder<TResult>`'s logger, so teardown faults are written through that same static.

Two other loggers matter because they are not static. `AdoptionDiagnostics` reads the global lazily, at its first warning, which comes after `BuildQueryProcessor` has re-pointed the global. `DarkerValidationHostedService` takes an `ILogger<T>` from the host's container and never reads the global.

### The forces

- **No production change.** Requirement NFR1 fixes `ApplicationLogging`, the static fields and `BuildQueryProcessor` as they are. Whatever pins the loggers must work from the test side.
- **Hosts still re-point the global.** A host test resolves `IQueryProcessor` and replaces the global, and nothing in the test assembly can stop it (requirement A3). Only a logger that bound before the first host ran is safe.
- **`PipelineBuilder<TResult>` is internal.** Most of the asserted output comes from it, and a test project cannot name it with `typeof`. `InternalsVisibleTo` is forbidden by `.agent_instructions/testing.md`. Requirement C5 allows the initializer, and only the initializer, to name it by reflection.
- **Some capture does not come from a static logger.** `AdoptionDiagnostics` creates its logger from the global at its first warning, so neither pinning nor pre-binding reaches it.
- **Deliberate overrides need unbound types.** A throwing-provider test proves nothing if its logger is already bound to a factory that does not throw.
- **`LoggerFactory` cannot remove a provider.** `ILoggerFactory` has `CreateLogger`, `AddProvider` and `Dispose`, and nothing else. A provider added to the shared factory stays for the life of the process.
- **Test projects reference each other.** `Extensions.Tests` references `Core.Tests`, and `Extensions.AspNetCore.Tests` references `Extensions.Tests`. A referenced assembly's module initializer runs in the referencing process at first use.
- **Brighter already has this shape.** Brighter's `Extensions.Tests` and `Extensions.AspNetCore.Tests` pin only. Brighter's `Core.Tests` pins and pre-binds (requirement NFR5).

## Decision

**Each affected test project pins `ApplicationLogging.LoggerFactory` to one shared factory in a module initializer, and pre-binds every closed type whose static logger its tests assert on, wherever something in that process can re-point the global.**

Each project gets a Brighter-shaped `Initializer` that holds a `Factory` and has one `[ModuleInitializer]` method. That method pins the global and, where the project needs it, runs the listed type initializers. Static-logger capture moves onto the shared factory: a capturing test reads a provider attached to it. Tests that assert on `AdoptionDiagnostics` keep capturing through their own container. Tests that share one capture buffer stay serialised. Tests that only build hosts no longer need serialising.

### The mechanism, end to end

```mermaid
sequenceDiagram
    participant CLR as Runtime
    participant Init as Initializer
    participant Global as ApplicationLogging
    participant Listed as Pre-bound static logger
    participant Fixture as LoggerCaptureFixture
    participant Host as Non-capturing host test
    participant Cap as Capturing test

    CLR->>Init: module load, before any test code runs
    Init->>Global: LoggerFactory = Initializer.Factory
    Init->>Listed: RuntimeHelpers.RunClassConstructor
    Listed->>Global: CreateLogger, binds to Initializer.Factory
    Fixture->>Init: Factory.AddProvider(capturing provider)
    Note over Listed: LoggerFactory adds the provider to loggers it already created
    Host->>Global: BuildQueryProcessor sets the container factory
    Note over Global: an unlisted type used for the first time now binds to that container
    Note over Listed: pre-bound loggers keep Initializer.Factory
    Cap->>Fixture: Clear()
    Cap->>Global: BuildQueryProcessor re-points the global to a container or null factory
    Cap->>Listed: Execute, the logger writes to Initializer.Factory
    Listed->>Fixture: entry recorded
    Cap->>Fixture: CapturedLogs, then assert
```

The sequence rests on four invariants.

1. The initializer runs before any code in the module. A module initializer runs before the first access to any type or method that the module defines. No test, fixture or static field initializer in the assembly can use a static logger first.
2. A pre-bound logger ignores later re-pointing. Its binding has already happened, so `BuildQueryProcessor` and deliberate overrides do not reach it.
3. A provider added later still receives entries. `LoggerFactory.AddProvider` adds the new provider to every logger the factory has already created. So the fixture can attach its provider after the initializer has pre-bound the listed loggers. This confirms requirement assumption A1 for `Microsoft.Extensions.Logging.LoggerFactory`, the type used for the shared factory.
4. Per-container capture still works for `AdoptionDiagnostics`, for the reason given under *Why do the adoption-warning tests keep per-container capture?*

The rule that results is one sentence. It goes into the `Initializer` doc comment and into `testing.md`.

> In a project where anything can re-point the global, any closed type whose static-logger output a test asserts on is pre-bound in that project's `Initializer`.

Which half of the pattern each project needs follows from two questions:

| Project | Asserts on a static logger? | Can something re-point the global? | Needs | Brighter analogue |
| --- | --- | --- | --- | --- |
| `Core.Tests` | Yes, 23 test files via `LoggerCaptureFixture` | No. No file resolves `IQueryProcessor` from a container, and only the fixture assigns the global | Pin only | Departs from Brighter `Core.Tests`, which pre-binds |
| `Extensions.Tests` | Yes, 5 files, 7 closed types | Yes. Its host tests resolve `IQueryProcessor`, and the deliberate overrides assign the global | Pin and pre-bind | Departs from Brighter `Extensions.Tests`, which pins only |
| `Extensions.AspNetCore.Tests` | No. Its 2 capturing tests assert on `AdoptionDiagnostics` | Yes, its hosts | Pin only, for NFR5 consistency | Matches Brighter `Extensions.AspNetCore.Tests`, without assembly-wide serialisation |
| `Caching.Tests` | No | Yes, 18 files resolve `IQueryProcessor` | Nothing | None |
| `Extensions.Diagnostics.Tests` | No | Yes, 1 file resolves `IQueryProcessor` | Nothing | None |
| `Validation.DataAnnotations.Tests`, `Validation.FluentValidation.Tests` | No | Yes, 1 file each resolves `IQueryProcessor` | Nothing | None |
| `Validation.Tests` | No | No | Nothing | None |

`test/Paramore.Darker.Tests` and `test/Paramore.Test.Helpers` hold only stale `bin/` and `obj/` folders. They have no project file and are not projects. The table counts files that resolve `IQueryProcessor`, because only that resolution re-points the global. A project that asserts on no static logger gains nothing from a pin, because its hosts re-point the global anyway. `Extensions.AspNetCore.Tests` is pinned only so that every project that captures logs has the same shape (NFR5).

The `DarkerHostBootstrap` collection keeps a test when one of these holds:

| Situation | Stays serialised | Reason |
| --- | --- | --- |
| Reads a provider attached to the shared factory, by count or emptiness | Yes | Every logger bound to the shared factory writes to that provider, so another test's entries would land in it |
| Captures `AdoptionDiagnostics` warnings through its own container | Yes | A parallel host could re-point the global before the first warning, and the warning would go to that host's factory |
| Re-points the global on purpose (deliberate overrides, #430) | Yes | A parallel test's logger could bind to the throwing or null factory |
| Builds a host, captures nothing, overrides nothing, and does not dispose a container that owns a real `ILoggerFactory` | No | The re-pointing affects only unlisted types, and no test asserts on those |
| Captures only through an `ILogger<T>` its own host injects, and never resolves `IQueryProcessor` (the three pipeline-validation capture tests) | No | The host's factory never becomes the global, so no other test's logger can reach that capture |

The host-only row needs its disposal condition. If a test disposed a container that owned a real `ILoggerFactory` while the global pointed at it, the next first-use of a static logger anywhere would call `CreateLogger` on a disposed factory and throw. Every test that leaves the collection either registers no logging or leaves its host undisposed, as ADR 0026 already requires.

### Where the pieces live

```mermaid
flowchart LR
    subgraph Darker["Paramore.Darker - unchanged"]
        AL["ApplicationLogging.LoggerFactory"]
        SL["Static loggers: QueryProcessor, PipelineBuilder, handlers, decorators"]
    end
    subgraph DI["Paramore.Darker.Extensions.DependencyInjection - unchanged"]
        BQP["BuildQueryProcessor"]
        AD["AdoptionDiagnostics"]
    end
    subgraph Core["Paramore.Darker.Core.Tests"]
        CI["Initializer - new, pin only"]
        CF["LoggerCaptureFixture - rebuilt"]
    end
    subgraph Ext["Paramore.Darker.Extensions.Tests"]
        EI["Initializer - new, pin and pre-bind"]
        EF["LoggerCaptureFixture - rebuilt"]
        EC["DarkerHostBootstrapCollection - doc comment"]
    end
    subgraph Asp["Paramore.Darker.Extensions.AspNetCore.Tests"]
        AI["Initializer - new, pin only"]
        AC["DarkerHostBootstrapCollection - doc comment"]
    end
    CI --> AL
    CF --> CI
    EI --> AL
    EI --> SL
    EF --> EI
    AI --> AL
    SL --> AL
    BQP --> AL
    AD --> AL
    Ext -.->|"existing project reference"| Core
    Asp -.->|"existing project reference"| Ext
```

Arrows point from user to dependency. Nothing in `src/` gains a reference to any test project. The two dotted references already exist. They mean `Core.Tests`' initializer can run inside the `Extensions.Tests` process, and `Extensions.Tests`' initializer can run inside the AspNetCore process. *Risks and Mitigations* explains why that is harmless.

### Key Components

#### The roles, and what each is responsible for

| Role | Type | Responsibilities | Responsibility classifier | Collaborators |
| --- | --- | --- | --- | --- |
| Pins logging for one test process | `Initializer` (one per affected project) | Holds the shared factory. Assigns it to the global at module load. In `Extensions.Tests`, runs the initializer of each listed closed type | **knowing** (the factory, the pre-bind list), **doing** (pin, pre-bind), **deciding** (which factory static loggers bind to) | `ApplicationLogging`, `RuntimeHelpers`, `LoggerFactory` |
| Hands tests the shared capture buffer | `LoggerCaptureFixture` (`Core.Tests`, `Extensions.Tests`) | Attaches one `CapturingLoggerProvider` to the shared factory once. Exposes a snapshot. Clears the buffer | **knowing** (entries), **doing** (attach, clear) | `Initializer.Factory`, `CapturingLoggerProvider` |
| Records log entries | `CapturingLoggerProvider` (unchanged) | Stores every entry its loggers receive | **knowing** | `CapturingLogger` |
| Keeps buffer readers and overrides apart from each other | `DarkerHostBootstrapCollection` | Runs its members one at a time, after the parallel tests | **deciding** | xunit.v3 |
| Replaces the global for one test | Deliberate-override tests | Installs a throwing or null factory, uses only unlisted closed types, and restores `Initializer.Factory` in `finally` | **doing** | `ApplicationLogging`, `Initializer.Factory` |

The split runs along one line. `Initializer` decides where loggers bind, and does nothing else. The fixture owns what a test reads. Neither type knows about containers.

#### `Initializer`

`internal static class Initializer` sits in the root namespace of each affected project.

| Member | Input | Output | Error conditions |
| --- | --- | --- | --- |
| `Factory` (`public static readonly ILoggerFactory`) | none | The one `new LoggerFactory()` for the process | Never disposed. Disposing it would make every logger bound to it throw on its next `CreateLogger` call and would stop all capture |
| `Initialize()` (`[ModuleInitializer]`) | None. The runtime calls it once at module load | The global is set to `Factory`. In `Extensions.Tests`, each listed closed type's static logger is bound to `Factory` | If a listed type's initializer throws, or if the internal ``Paramore.Darker.PipelineBuilder`1`` type cannot be found, the test process fails to start. When the initializer runs in a referencing test process instead, the first test that touches a type from its assembly fails with a `TypeInitializationException`. Both failures are loud and immediate |

The `Extensions.Tests` pre-bind list holds exactly these seven types:

| Closed type | Asserted by |
| --- | --- |
| `PipelineBuilder<ThrowingDisposeDependencyResult>` | `When_a_scoped_service_throws_on_dispose_inside_the_per_query_scope_…` |
| `PipelineBuilder<AsyncOnlyDisposableResult>` | `When_execute_tears_down_a_scope_holding_an_IAsyncDisposable_only_service_…` |
| `PipelineBuilder<AsyncTeardownResult>` | `When_execute_async_completes_with_an_IAsyncDisposable_only_service_…` (asserts that no Error was logged) |
| `PipelineBuilder<AsyncTeardownStreamItem>` | the same file, stream case |
| `PipelineBuilder<FaultingAsyncDisposeResult>` | `When_a_scoped_service_faults_in_dispose_async_on_execute_async_…` |
| `PipelineBuilder<FaultingAsyncDisposeStreamItem>` | the same file, stream case |
| `QueryLoggingDecorator<IQuery<ExtensionsLoggingTestQuery.Result>, ExtensionsLoggingTestQuery.Result>` | `When_AddJsonQueryLogging_called_should_configure_json_options` |

The decorator's query argument is `IQuery<ExtensionsLoggingTestQuery.Result>`, not the concrete query, because `PipelineBuilder` closes every decorator over `IQuery<TResult>`. Pre-binding the concrete closed type binds a logger that nothing uses.

Some types are deliberately left off the list:

- `QueryProcessor` is not listed, because no `Extensions.Tests` test asserts on its output.
- The deliberate-override types are not listed: `LoggingFaultReleaseResult`, `LoggingFaultLifetimeResult`, `DebugLogFaultResult<TTag>`, `LoggingFaultAsyncResult<TTag>` and `LoggingFaultStreamItem<TTag>`. Those tests need their loggers to bind to the override.

The `PipelineBuilder` entries are built by name through one private helper. That helper resolves ``typeof(QueryProcessor).Assembly.GetType("Paramore.Darker.PipelineBuilder`1", throwOnError: true)`` and closes it with `MakeGenericType`. Public types use `typeof` directly.

#### `LoggerCaptureFixture`

The fixture is still registered with `[assembly: AssemblyFixture]` and still injected through test constructors.

| Member | Input | Output | Error conditions |
| --- | --- | --- | --- |
| constructor | none | One `CapturingLoggerProvider` added to `Initializer.Factory` | None. The fixture no longer reads or writes the global |
| `CapturedLogs` | none | A snapshot of entries received since the last `Clear()` | None. It includes entries from every logger bound to the shared factory, so callers filter |
| `Clear()` | none | Empty buffer | None |
| `Provider` (`Extensions.Tests` only) | none | Removed. The five static-logger capture tests read the fixture instead of adding `Provider` to a container | None |
| `Dispose()` | none | Removed. There is no previous factory to restore, and `LoggerFactory` cannot detach a provider | None |

#### `DarkerHostBootstrapCollection`

The collection name stays the same. ADRs 0026 and 0027 refer to it by that name. The doc comment changes from "hosts race on the global" to: "Serialises tests that read a provider attached to the shared logger factory, capture `AdoptionDiagnostics` warnings through their own container, or re-point `ApplicationLogging.LoggerFactory` on purpose. Host tests that do none of these do not belong here."

#### Where each type is touched

| Assembly | Type | Change |
| --- | --- | --- |
| `Paramore.Darker.Core.Tests` | `Initializer` | New. Pin only |
| `Paramore.Darker.Core.Tests` | `Logging/LoggerCaptureFixture` | Attaches to `Initializer.Factory`. Global swap and restore removed |
| `Paramore.Darker.Core.Tests` | `AsyncReleaseFault*` and `StreamReleaseFault*` doubles, and the three facts in `AsyncTeardownReleaseFaultTests` that use them | Collapsed to plain types. `HandlerFaultsTag`, `EveryComponentFaultsTag` and `StreamHandlerFaultsTag` are deleted |
| `Paramore.Darker.Extensions.Tests` | `Initializer` | New. Pin and seven pre-binds |
| `Paramore.Darker.Extensions.Tests` | `Logging/LoggerCaptureFixture` | Attaches to `Initializer.Factory`. Swap, restore and `Provider` removed |
| `Paramore.Darker.Extensions.Tests` | 5 static-logger capture files | `AddLogging(b => b.AddProvider(fixture.Provider))` removed. The test reads the fixture |
| `Paramore.Darker.Extensions.Tests` | 3 deliberate-override files, #430 regression test | Restore `Initializer.Factory`. Container-based overrides gain a `finally` that restores it |
| `Paramore.Darker.Extensions.Tests` | `LoggingFault*` tag doubles | A comment saying why the tag must stay, matching the one on `DebugLogFaultQuery` |
| `Paramore.Darker.Extensions.Tests` | 17 host-only test files and the 3 pipeline-validation capture files | `[Collection("DarkerHostBootstrap")]` removed |
| `Paramore.Darker.Extensions.Tests` | `Logging/DarkerHostBootstrapCollection` | Doc comment |
| `Paramore.Darker.Extensions.AspNetCore.Tests` | `Initializer` | New. Pin only |
| `Paramore.Darker.Extensions.AspNetCore.Tests` | 7 host-only files, `DarkerHostBootstrapCollection` | Collection attribute removed. Doc comment updated |
| `.agent_instructions` | `testing.md` | New *Testing log output* section |

Several things are deliberately unchanged:

- Everything under `src/`.
- `CapturingLoggerProvider`, `CapturingLogger` and `CapturedLogEntry`.
- Every assertion.
- The capture route of the adoption-warning tests in both projects and of `TestDoubles/AmbientProbeScenario`, which keep per-container capture and their collection membership.
- The capture route of the three pipeline-validation capture tests, which keep host-local capture through their host's injected `ILogger<T>`.
- The `Core.Tests` collections for `QueryLoggingJsonOptions` and `DarkerActivitySource`.
- Every project in the "Nothing" rows of the decision table.

### Technology Choices

#### Why a module initializer and not the existing assembly fixture?

An assembly fixture is built by xunit after discovery and before the first test. A module initializer runs before any code in the module, so it comes before fixture constructors, static field initializers in test classes, and `MemberData` providers. It is the earliest point a test project controls (requirement C4). The fixture stays, but only as the capture handle. It no longer controls binding.

#### Why `RuntimeHelpers.RunClassConstructor` and not a warm-up query?

Running a probe query through each pipeline would also bind the loggers. It would need a handler and registry for each type, and it would write log entries at module load. `RunClassConstructor` runs the type initializer and nothing else, which is how Brighter's `Core.Tests` does it.

#### Why resolve `PipelineBuilder<TResult>` by name?

The type is `internal sealed`. Brighter's equivalent is public, so Brighter writes `typeof(PipelineBuilder<T>)`, and Darker cannot. Two other routes exist. Making the type public breaks NFR1. `InternalsVisibleTo` is forbidden by `testing.md`, because it makes `internal` a lie. Requirement C5 allows this one exception to `testing.md`, inside the initializer only. Resolving by name couples one helper in one file to one internal type name. If that name changes, the run fails at once, as the `Initializer` contract describes, so the coupling cannot go unnoticed.

#### Why do the adoption-warning tests keep per-container capture?

`AdoptionDiagnostics` is not a static logger, so pinning does not reach it. It creates its logger from the global at its first warning, which comes just after `BuildQueryProcessor` has set the global to the test's own container factory. A provider in that container therefore sees the warning, as long as no parallel host re-points the global in between, and the serialised collection ensures none does. Moving these tests onto the shared factory would merge every container's warnings into one buffer. `When_two_containers_share_the_misconfiguration_should_log_one_warning_in_each` asserts one warning per container, and it could not keep that assertion (NFR2).

#### Why does `Core.Tests` pin only, when Brighter's `Core.Tests` pre-binds?

Nothing in Darker's `Core.Tests` re-points the global. With nothing to defend against, a pre-bind list would be speculative code that someone has to maintain. The first `Core.Tests` test that resolves `IQueryProcessor` from a container, or that overrides the global, makes the project subject to the rule. The `Initializer` doc comment says so.

#### Why does `Extensions.AspNetCore.Tests` not copy Brighter's assembly-wide serialisation and `[ResetApplicationLogging]`?

Its two capturing tests capture `AdoptionDiagnostics` warnings through their own containers, and stay in the collection so that no parallel host re-points the global before the first warning. Resetting the global after each test would not close that window for parallel tests anyway. Serialising the whole assembly to protect two tests costs more than keeping those two in a collection.

#### Why keep one shared provider in `Extensions.Tests` and not one per test?

`LoggerFactory` cannot remove a provider. A provider per test would stay attached for the rest of the run and copy every later entry from every bound logger. Five files in this project, with eight facts, read the shared factory, and it records Debug entries. One fixture-owned provider, cleared at the start of each reading test, holds one buffer instead of eight.

### Implementation Approach

Each step is a structural change made with `/refactor:tidy-first`. The full suite (`dotnet test Darker.Filter.slnf -c Release`) runs green before and after each commit, and test counts per project stay the same (requirement C1).

1. **`refactor:` Core.Tests.** Add `test/Paramore.Darker.Core.Tests/Initializer.cs` (pin only). Rebuild `test/Paramore.Darker.Core.Tests/Logging/LoggerCaptureFixture.cs:31-42` so the constructor calls `Initializer.Factory.AddProvider(_provider)`, and remove the global swap and `Dispose` restore. Collapse the `AsyncReleaseFault*` and `StreamReleaseFault*` doubles to plain types, and delete `HandlerFaultsTag`, `EveryComponentFaultsTag` and `StreamHandlerFaultsTag`. Their only reason was to stop a static logger binding to another factory, and the tests already pick out their entries by exception identity. The helper `AsyncProcessor<TTag>` becomes non-generic. No asserted value changes, because `nameof` ignores type arguments.
2. **`refactor:` Extensions.Tests.** Add `test/Paramore.Darker.Extensions.Tests/Initializer.cs` with the pin and the seven pre-binds listed under *Key Components*. Resolve `PipelineBuilder<TResult>` by name in one private helper. Then:
   - Rebuild `test/Paramore.Darker.Extensions.Tests/Logging/LoggerCaptureFixture.cs:27-47` over the shared factory, and remove `Provider` and the restore.
   - In the five static-logger capture files, remove `AddLogging(b => b.AddProvider(fixture.Provider))` and read through the fixture. Leave the adoption-warning files and `TestDoubles/AmbientProbeScenario.cs` as they are.
   - In the three `When_the_logging_provider_throws_*` files and `When_the_container_registers_no_logger_factory_should_fall_back_to_the_null_logger_factory.cs`, restore `Initializer.Factory` in `finally`.
   - Remove `[Collection("DarkerHostBootstrap")]` from each host-only file and each pipeline-validation capture file that meets a "No" row of the collection table. Confirm each file by reading it, not by grep alone. Requirement A2 also asks whether the file touches other process-wide state.
   - Update the doc comment in `test/Paramore.Darker.Extensions.Tests/Logging/DarkerHostBootstrapCollection.cs`.
3. **`refactor:` Extensions.AspNetCore.Tests.** Add `test/Paramore.Darker.Extensions.AspNetCore.Tests/Initializer.cs` (pin only). Remove the collection attribute from the seven host-only files, and update `test/Paramore.Darker.Extensions.AspNetCore.Tests/DarkerHostBootstrapCollection.cs`.
4. **`docs:` testing guidance.** Add a *Testing log output* section to `.agent_instructions/testing.md`. It states the pre-bind rule sentence, the capture route for static loggers (the fixture), the per-container route for `AdoptionDiagnostics`, and when a test still belongs in `DarkerHostBootstrap`. It also records the C5 exception: an `Initializer` may name an internal type by reflection only to run its class constructor.
5. **Stability check (NFR3).** Run each affected project several times in a row with parallelisation enabled. Where xunit.v3 allows it, also run once with a changed test order. Confirm that xunit.v3 still runs `DisableParallelization` collections after the parallel tests. Record the wall-clock time of each affected project before step 1 and after step 3 (NFR4).

## Consequences

### Positive

- Binding no longer depends on test order. A pre-bound logger writes to the shared factory whatever ran before it (FR2).
- New capturing tests no longer need a unique result type, as long as their types are on the list (FR6).
- The `Core.Tests` tag doubles collapse to plain types (FR6).
- 27 test files leave serialised execution: 20 in `Extensions.Tests` and 7 in `Extensions.AspNetCore.Tests` (FR6, NFR4).
- Negative assertions become meaningful. "No Error was logged" now reads the factory the logger actually uses (NFR3).
- Deliberate overrides leave the global pinned to the shared factory. Today the container-based throwing tests leave a throwing factory behind (FR4).
- Each project has one bootstrap mechanism. Only the `Initializer` sets the global outside deliberate-override tests (FR5).

### Negative

- The pre-bind list is maintained by hand. A contributor who adds a capturing test must also edit `Initializer` (`test/Paramore.Darker.Extensions.Tests/Initializer.cs`).
- A missing list entry is hard to see. A positive assertion fails only when some earlier test used the closed type under another factory. A negative assertion passes without checking anything. No cheap check catches this: the static field is private, reading it by reflection would run the initializer, and `Logger` does not expose its factory.
- 22 `Extensions.Tests` files and 2 AspNetCore files stay serialised. Their reasons are the shared buffer, the deliberate overrides, and the window before `AdoptionDiagnostics` first reads the global.
- One test helper depends on the internal name ``Paramore.Darker.PipelineBuilder`1``, under the C5 exception to `testing.md`.
- The shared factory uses `LoggerFilterOptions` defaults, which pass Trace and above. `AddLogging` passes Information and above. Buffers now also hold Debug entries, and assertions must keep filtering by level or message.
- Hosts still re-point the global (requirement A3). An unlisted type used for the first time after a host test binds to that host's factory, so its output stays unpredictable and must not be asserted on.
- The `Extensions.Tests` tag doubles stay, because the deliberate overrides need closed types that no other test has bound.

### Risks and Mitigations

| Risk | Mitigation |
| --- | --- |
| A contributor asserts on a static logger whose type is not listed | The `Initializer` doc comment states the rule, `testing.md` repeats it, and the collection doc comment points to it. The NFR3 repeated and reordered runs give a missed entry the chance to show |
| An adoption-warning test leaves the collection | A parallel host can re-point the global before the first warning. A positive warning count then fails intermittently, and a "no warning" test passes without checking. The collection doc comment names this reason |
| A deliberate-override type is added to the pre-bind list | The override test then passes without checking anything. The list's doc comment names the override types as excluded, and the tag doubles carry a comment saying why |
| A referenced test assembly's `Initializer` runs in the referencing process and re-points the global | That only happens at first use of a type from that assembly. In `Extensions.AspNetCore.Tests`, the two adoption-warning tests trigger it, because they use `Extensions.Tests`' `CapturingLoggerProvider`. In `Extensions.Tests`, parallel host-only tests that use `Core.Tests` types trigger the `Core.Tests` initializer, and no serialised test uses a `Core.Tests` type. It sets the global to a live, never-disposed factory, so it is one more re-pointing that pre-bound loggers ignore. Capturing tests restore their factory through `BuildQueryProcessor` in the serialised phase, where nothing runs beside them. If this ever matters, the initializer can return early when `Assembly.GetEntryAssembly()` is not its own assembly |
| A host-only test that left the collection disposes a container that owns a real `ILoggerFactory` | The leave-the-collection rule excludes such tests, and ADR 0026 already forbids disposing them |
| Serialised collections stop running after the parallel ones in a future xunit release | The collection runs its own members one at a time, so they cannot overlap each other. Only overlap with parallel tests would change, and that touches only unlisted types |

## Alternatives Considered

**1. Do nothing.** Keep the fixtures, route capture through containers, and serialise host tests. **Rejected because** order still decides which factory a logger uses. Negative assertions stay vacuous, and every new capturing test still needs a unique type.

**2. Register the shared factory as `ILoggerFactory` in every host test, and pre-bind nothing.** `BuildQueryProcessor` would then re-point the global to the object already pinned, and there would be no type list. **Rejected because** every host-building test, including the 106 files in `Extensions.Tests` that call `AddDarker`, would have to remember one line. A single `AddLogging` added without it silently brings back the order dependence, and nothing would detect that. Brighter's `Extensions.Tests` takes this route, but Brighter's `Core.Tests` pre-binds where order matters, and Darker's `Extensions.Tests` is where order matters (NFR5).

**3. Do both: pre-bind, and register the shared factory in every host test.** **Rejected because** it carries the hand-kept pre-bind list of this decision and the every-test discipline of option 2. The second half adds protection only for types no test asserts on.

**4. Share the factory, and let capturing tests run in parallel by filtering on a marker only they produce.** `Core.Tests` already does this for some tests: it filters on `ReferenceEquals(e.Exception, fault)`. **Rejected for `Extensions.Tests` and AspNetCore** for three reasons. First, the adoption tests count Warning entries, and the warning text depends on the reason, not on the test, so two parallel tests with the same reason produce the same entry. Second, each of about twenty tests would need its own marker, and its filter would have to be right in every assertion. Third, providers cannot be removed from a `LoggerFactory`, so per-test providers would pile up for the rest of the run. `Core.Tests` keeps its existing filters unchanged.

**5. Keep the assembly fixtures and pre-bind from their constructors.** **Rejected because** a fixture runs later than a module initializer (requirement C4), and the project would then have two bootstrap points, which FR5 rules out.

**6. Make `PipelineBuilder<TResult>` public or add `InternalsVisibleTo`.** **Rejected because** NFR1 forbids a `src/` change, and `testing.md` forbids `InternalsVisibleTo`.

**7. Follow Brighter's AspNetCore shape everywhere: serialise the whole assembly and reset the global after each test.** **Rejected because** it gives up all parallelism to protect a few readers. A reset after each test cannot protect tests that are running at the same time.

## References

- Parent requirement: [specs/018-pin_test_logging/requirements.md](../../specs/018-pin_test_logging/requirements.md) (issue #435).
- Related ADRs:
  - [0011-merge-builtin-decorators](0011-merge-builtin-decorators.md): moved the retry, fallback and query-logging decorators, and their static loggers, into core `Paramore.Darker`.
  - [0012-json-serializer-swap](0012-json-serializer-swap.md): `QueryLoggingJsonOptions`, another process-wide static, and the reason for the `QueryLoggingJsonOptions` collections this ADR leaves alone.
  - [0013-migrate-legacy-tests-to-test-doubles](0013-migrate-legacy-tests-to-test-doubles.md): the `TestDoubles/` and `Exported/` conventions the capture doubles follow.
  - [0026-lifetime-scope-validation](0026-lifetime-scope-validation.md): this ADR replaces its `DarkerHostBootstrap` membership convention. Its rule never to dispose a provider whose `ILoggerFactory` is real still holds.
  - [0027-end-to-end-verification-outside-developer-tests](0027-end-to-end-verification-outside-developer-tests.md): the real-host projects that are out of scope here.
- Related fix: `bugfixes/0008-null-logger-factory-without-add-logging` (#430), the `NullLoggerFactory` fallback in `BuildQueryProcessor`.
- Brighter reference implementations: `tests/Paramore.Brighter.Core.Tests/Initializer.cs` (pin and pre-bind), `tests/Paramore.Brighter.Extensions.Tests/Initializer.cs` (pin only, with `services.AddSingleton<ILoggerFactory>(Initializer.Factory)` in tests), `tests/Paramore.Brighter.Extensions.AspNetCore.Tests/Initializer.cs` and `TestDoubles/ResetApplicationLoggingAttribute.cs`.
- External references:
  - [`ModuleInitializerAttribute`](https://learn.microsoft.com/dotnet/api/system.runtime.compilerservices.moduleinitializerattribute)
  - [`RuntimeHelpers.RunClassConstructor`](https://learn.microsoft.com/dotnet/api/system.runtime.compilerservices.runtimehelpers.runclassconstructor)
  - [`LoggerFactory` source](https://github.com/dotnet/runtime/blob/main/src/libraries/Microsoft.Extensions.Logging/src/LoggerFactory.cs): `AddProvider` adds the provider to every logger already created, and there is no remove.
