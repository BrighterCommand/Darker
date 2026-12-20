# Review: design — 018-pin_test_logging

**Date**: 2026-12-20
**Threshold**: 60
**Verdict**: NEEDS WORK

2 findings at or above threshold 60. Address these before approving.

## Findings

### 1. Moving the ambient-probe tests onto the shared buffer breaks a per-container assertion, so "No assertion changes" cannot hold (Score: 72)

The ADR moves `TestDoubles/AmbientProbeScenario` and every adoption-warning test onto the shared factory: "replace `AddLogging(b => b.AddProvider(...))` with `services.AddSingleton<ILoggerFactory>(Initializer.Factory)` and read through the fixture". It also promises, under NFR2, "No assertion changes", and lists "Every assertion" as deliberately unchanged.

`When_two_containers_share_the_misconfiguration_should_log_one_warning_in_each` builds two scenarios in one fact. It then asserts that each container's own provider saw exactly one Warning:

```csharp
first.Logs.Snapshot().Count(e => e.LogLevel == LogLevel.Warning).ShouldBe(1);
second.Logs.Snapshot().Count(e => e.LogLevel == LogLevel.Warning).ShouldBe(1);
```

The test exists to prove that "the latch belongs to the container, so neither silences the other". Once both containers write to `Initializer.Factory`, there is one buffer, and both containers' warnings land in it. Giving each scenario a fresh provider on the shared factory does not help either, because every provider on that factory receives every entry. So `first.Logs` would see 2.

The only assertions the new route allows are:
- a total of 2, which is weaker: 2/0 would also pass; or
- a check after each run, followed by a `Clear()`, which restructures the test.

Either one is a change NFR2 forbids, or at least must call out. The ADR does not mention it.

The root cause is a claim in *Why register the shared factory in capturing containers*: "Its warnings reach the capture only if the container's factory is the shared factory". That claim over-states the case. `AdoptionDiagnostics` creates its logger lazily, at its first warning, from the global. `BuildQueryProcessor` has just set that global to the container's own factory. These tests stay in the serialised collection anyway, so nothing can re-point the global in between. Per-container capture works for them today, and would keep working. What forces the move is FR3's first sentence ("Every log-asserting test captures through the pinned factory"), whose only exception is a host-injected `ILogger<T>`.

So this is a conflict between FR3 and NFR2, and the ADR does not raise it.

**Evidence**:
- `test/Paramore.Darker.Extensions.Tests/When_queries_reach_the_probe_together_should_log_the_warning_once.cs:78-91`.
- `TestDoubles/AmbientProbeScenario.cs:34-36,83-85`, where `Logs` is a per-scenario `CapturingLoggerProvider` added through `AddLogging`.
- `src/Paramore.Darker.Extensions.DependencyInjection/AdoptionDiagnostics.cs:44-48`, where the logger is created lazily from the global.
- ADR:53, ADR:290, ADR:311, ADR:332.
- requirements.md:47 (FR3) and :56 (NFR2).

**Recommendation**: Choose one, and record it.
- (a) Amend FR3 so that a non-static logger read lazily from the global (`AdoptionDiagnostics`) may keep per-container capture in a serialised test. Then drop `AmbientProbeScenario` and the six adoption files from the re-routing, and correct the sentence at ADR:311.
- (b) Keep the re-route, but name this test as one whose assertions are restructured, say how its per-container claim is kept, and stop saying "No assertion changes".

---

### 2. The reason the ADR gives for keeping the Core.Tests tag generics is not true, and the comment already on them says the opposite (Score: 62)

Step 1 says the `AsyncReleaseFault*` / `StreamReleaseFault*` tag doubles stay, and that they get a comment saying "they keep each test's pipeline apart in the shared buffer, not apart from another factory". The Negative bullet and the FR6 bullet say the same ("The `Core.Tests` tags were never a binding workaround").

The only test that uses them does not rely on the tag to separate entries:
- It picks out its entries by exception identity: `ErrorsFor(fault)` filters on `ReferenceEquals(e.Exception, fault)`, and the three-fault fact filters on `faults.Any(f => ReferenceEquals(e.Exception, f))`.
- Its message assertions use `nameof(AsyncReleaseFaultHandler<HandlerFaultsTag>)`, which is `"AsyncReleaseFaultHandler"` whatever the tag is.

ADR Alternative 4 cites this same filter as Core.Tests' way of sharing a buffer.

The tag classes also already carry a comment that gives the binding reason the ADR denies: "Closed over a tag type, the query, result and item types are distinct per fact, so the static per-TResult logger in the pipeline is not shared between facts." That comment came in with commit ba340b7, which introduced the tags.

Under the pinned design, Core.Tests has one factory and never re-points it, so that binding reason is gone. FR6/AC5 keep a tag only "where a test needs a closed type of its own", and this test does not. The ADR would add a false comment next to a contradicting one, and keep a workaround that FR6 says to remove.

**Evidence**:
- ADR:50, 273, 329, 360, 381.
- `test/Paramore.Darker.Core.Tests/When_the_handler_faults_on_release_in_execute_async_should_release_the_decorators_dispose_the_lifetime_and_log_one_error.cs:41-43,69-77,152-154`.
- `test/Paramore.Darker.Core.Tests/TestDoubles/HandlerFaultsTag.cs`, `EveryComponentFaultsTag.cs` and `StreamHandlerFaultsTag.cs` (the existing comment).
- requirements.md:50 and :86.

**Recommendation**:
- Either remove the Core.Tests tags in step 1, as the binding workaround FR6 retires (no assertion changes, because `nameof` drops the type arguments), and correct "No existing unique result type is removed";
- or give a reason that is true and verified, and say that it replaces the existing tag comment.

Either way, correct the Negative bullet and the FR6 bullet.

---

### 3. The round-1 correction batch carries no readability measurements (Score: 35)

documentation.md § *Correcting an ADR* says: "Measure a batch of corrections … Run *Measure the readability* … at both ends of the batch, and put both figures in the commit message." Commit e018110 rewrote 75 lines of the ADR and touched 0026. Its message lists the issues it worked, but gives no figures. The current document measures well (129 blocks, none over 150 words, longest 118), so this is a process gap, not a readability defect.

**Evidence**: `git show e018110` (commit message); `.agent_instructions/documentation.md:235-238, 305-308`.

**Recommendation**: Put the before/after figures in the commit that works this round.

---

### 4. NFR4 is asserted by construction and never measured (Score: 30)

NFR4 says that removing serialisation "should keep the wall-clock time … the same or lower it". The ADR discharges it with "27 test files move from serialised to parallel execution, and no test moves the other way". The stability check in step 5 runs the suites repeatedly, but records no timings. The design also adds work to every run:
- the shared factory now passes Debug and above;
- every bound logger in every parallel test writes to the fixture's provider.

**Evidence**: ADR:55, 338, 358.

**Recommendation**: In step 5, record the wall-clock time of each affected project before and after.

---

## Summary

| Score Range | Count |
|-------------|-------|
| 90-100 (Critical) | 0 |
| 70-89 (High) | 1 |
| 50-69 (Medium) | 1 |
| 0-49 (Low) | 2 |

**Total findings**: 4
**Findings at or above threshold (60)**: 2

Verified as correct, so no finding:
- **Diagrams.** Both mermaid blocks render with mmdc@11 (exit 0, SVG produced). Entity count is 0. The diagrams agree with the corrected prose: AspNetCore is "pin only", and no pipeline-validation serialisation is implied.
- **Headings.** They match the 0026 skeleton in wording, order and nesting.
- **Citations.** `file:line` references appear only in Implementation Approach, and the line ranges are accurate.
- **Tone.** There are no references to participants in the authoring conversation, and none to review rounds.
- **Frontmatter.** It is valid, and the index row matches the summary. No release notes are needed.
- **Collection counts.**
  - 42/9 members in total.
  - Extensions.Tests stay: 9 `Logging/` files (5 capture + 3 throwing + #430), 6 adoption files and 7 `AmbientProbeScenario` users, making 22.
  - Extensions.Tests leave: 13 `PipelineValidation` and 7 others, making 20 (17 host-only + 3 PV capture).
  - AspNetCore: 7 leave and 2 stay.
- **Every leaver meets a "No" row.**
  - None resolves `IQueryProcessor` with a real factory and then disposes it. The 7 non-PV leavers and the AspNetCore leavers register `NullLoggerFactory.Instance` or no logging, and the PV hosts are left undisposed.
  - None touches `QueryLoggingJsonOptions`, `DarkerActivitySource` or `DarkerMeter`.
  - Extensions.Tests has no mutable statics.
  - The 3 PV capture tests never resolve `IQueryProcessor`.
- **Other numbers.**
  - 23 Core.Tests fixture users (24 files, less the fixture itself).
  - Files resolving `IQueryProcessor`: Caching 18, Diagnostics 1, Validation.* 1 each, Validation.Tests 0.
  - The fixture is the only place Core.Tests assigns the global.
  - AspNetCore runs three extra providers per run (two files, one of them a two-row theory).
- **Tag doubles.** The `LoggingFault*` and `DebugLogFault*` tag doubles exist, and `DebugLogFaultQuery` carries the comment the ADR cites.
- **C5.** The reflection use stays inside C5's bounds: initializer only, `throwOnError: true`, recorded in testing.md in step 4.
- **ADR 0026.** Its forward note is consistent with 0028 and keeps the no-dispose rule. 0026 stays Accepted, as a partial supersession requires.

## Round-1 findings

| # | Finding | Status |
|---|---------|--------|
| 1 | Internal `PipelineBuilder` by reflection | Holds: covered by C5, with FR7/step 4 recording it in testing.md |
| 2 | Pipeline-validation tests wrongly serialised | Holds: they move to a "No" row; 27 = 20 + 7, verified |
| 3 | "Met in part" for FR6/NFR3 | Holds: requirements amended (FR6, NFR3, AC5, AC8) and the ADR states what is met |
| 4 | Override of 0026's convention unstated | Holds: Scope bullet, References entry and the 0026 forward note |
| 5 | Two answers on whether tags are removed | Holds for consistency, but the single answer it chose rests on a false reason (new finding 2) |
| 6 | Failure mode of a throwing initializer | Holds: the process fails to start; a referencing process gets `TypeInitializationException` |
| 7 | AspNetCore pin unjustified | Holds: "Pin only, for NFR5 consistency", and the Risks row names the two triggering tests |
| 8 | Counts on mixed bases | Holds: 23 fixture users, and every row counts files that resolve `IQueryProcessor` |
| 9 | Context opening and citations in prose | Holds: Context opens with the symptom, and the citations moved to Implementation Approach |
| 10 | Roles table classifier and type cell | Holds: **deciding** added; the role holder is "Each capturing host test" |
