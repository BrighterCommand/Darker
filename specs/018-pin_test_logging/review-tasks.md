# Review: tasks — 018-pin_test_logging

**Date**: 2026-12-20
**Threshold**: 60
**Verdict**: PASS

No findings at or above threshold 60. Consider addressing lower-scored items.

## Findings

### 1. The baseline figures have no workable durable home, and the README option breaks the tick-commit rule (Score: 55)

T5.3 compares against the figures T0.1 records, so they must outlive the session that records them. T0.1 offers two homes:

- **"PR description notes".** No PR exists at T0.1.
- **README "in the `docs:` tick commit".** This mixes a README edit into the bookkeeping commit. `spec/implement.md` Step 5 says to tick the task "then commit that **alone**". `ralph-implement.md` says a passing VERIFY is ticked "with the `docs:` bookkeeping commit alone".

Under `/spec:ralph-implement`, the figures come from a Sonnet sub-agent's report. If the orchestrator follows the "alone" rule, they are never persisted, and T5.3 steps 1–2 have nothing to compare against. T5.2 has the same problem ("Record the results in the PR description, or in the `docs:` tick commit").

**Evidence**: tasks.md:49 "Put all of these figures into the PR description notes, or into `specs/018-pin_test_logging/README.md` in the `docs:` tick commit. T5.3 compares against them."; tasks.md:263; implement.md:245-249; ralph-implement.md:191.

**Recommendation**: Name one durable place, for example a `## Baseline` section in `specs/018-pin_test_logging/README.md`. Write it as the task's own `docs:` change commit, then make the tick its own commit. Or say explicitly that VERIFY tasks T0.1 and T5.2 make one `docs:` record commit before the tick. Drop the "PR description" option for T0.1.

---

### 2. The T5.2 `dotnet run` command fails on the multi-targeted test projects (Score: 52)

All three projects set `<TargetFrameworks>net8.0;net9.0;net10.0;net11.0</TargetFrameworks>`. Run as written, `dotnet run --project … -- -?` stops with "Your project targets multiple frameworks. Specify which framework to run using '--framework'". The seed runs in the same step have the same problem.

Under ralph, a VERIFY whose command fails is marked `- [!]`. So the order check could be skipped, or wrongly recorded as "no runtime order switch".

**Evidence**: tasks.md:259 `dotnet run --project test/<Project> -c Release --no-build -- -?`. The three csproj files are at line 3. xunit.v3 is 3.2.2 (Directory.Packages.props:34).

**Recommendation**: Add `-f <tfm>`, e.g. `dotnet run --project test/<Project> -c Release -f net9.0 --no-build -- -?`, and say to repeat the seeded runs for each framework. xunit.v3 does expose `-seed`, so the "if a seed option exists" branch will apply.

---

### 3. The tag-comment list names two of the four marker types and misses an existing comment in the old wording (Score: 50)

T2.1 step 5 lists only `DebugLogFaultSyncTag` and `DebugLogFaultAsyncTag` as markers that get the "why the tag stays" comment. Two other markers in the same folder close the `LoggingFault*<TTag>` doubles used by the deliberate overrides:

- `ReleaseFaultTag`, which has no comment;
- `LifetimeFaultTag`, which already has its own, differently worded rationale comment.

Step 5 asks for "the same wording in every comment". The cross-check it prescribes, grepping `<TTag>`, cannot find marker classes, so it will not catch the gap. The result is inconsistent comments, against the ADR's "matching the one on `DebugLogFaultQuery`" and FR7.

**Evidence**:
- tasks.md:146 "the marker types `DebugLogFaultSyncTag` and `DebugLogFaultAsyncTag`".
- `test/Paramore.Darker.Extensions.Tests/TestDoubles/LifetimeFaultTag.cs:3-5` has the existing comment "Closed over a tag type, the query, result and item types are distinct per fact, so the static per-TResult logger in the pipeline is created against the logger factory current when that fact first runs."
- `TestDoubles/ReleaseFaultTag.cs` has no comment.
- Usage: `LoggingFaultAsyncResult<LifetimeFaultTag>` and `LoggingFaultAsyncResult<ReleaseFaultTag>`, among others.

**Recommendation**: Add `ReleaseFaultTag` and `LifetimeFaultTag` to the marker list, and say to rewrite `LifetimeFaultTag`'s comment to the common wording. Or state that markers get no comment and remove the two DebugLog markers from the list. Change the cross-check to grep `class \w*Tag\b` as well as `<TTag>`.

---

### 4. "Two of these call AddLogging()" understates the real factories among the 10 PipelineValidation host-only files (Score: 35)

The sentence is literally true: `When_only_start_async_is_called_should_validate.cs` and `When_start_async_is_called_twice_should_validate_once.cs` call `services.AddLogging()`. But seven of the other eight build through `Host.CreateApplicationBuilder()`, which also registers a real `ILoggerFactory`. Each of those carries a "deliberately not disposed" comment. The focused instruction "Confirm that neither disposes that provider" points the implementer at only two files. The general Read-before-you-remove check does cover the rest, so this is a framing gap, not a hole.

**Evidence**: tasks.md:172. Examples: `PipelineValidation/When_lifetime_validation_runs_should_create_no_handler_or_scope_provider.cs:19,30` and `When_the_host_starts_should_validate_before_any_hosted_service_starts.cs:25`.

**Recommendation**: Reword: "Two call `AddLogging()`, and the others build a `Host`, so all of them own a real `ILoggerFactory`. Confirm that none disposes its provider or host."

---

### 5. T2.1 is one very large task (Score: 30)

T2.1 has seven sub-steps touching about 40 files: a new initializer with reflection, the fixture rebuild, 5 capture files, 4 override files with new `try/finally` blocks, about 8 comment edits, 20 attribute removals each needing a full read, and a collection doc comment. Ralph hands it to a single Sonnet sub-agent. C1 requires one commit per project, so splitting it into committed tasks is not an option, and the in-task intermediate check after step 5 is the right mitigation.

**Evidence**: tasks.md:90-198.

**Recommendation**: Optional. Add a note that T2.1 should run under `/spec:implement` (`review-before`) rather than ralph, or that the sub-agent should run the project's tests after each numbered step without committing.

---

### 6. T1.1 says Debug entries "now" land in the Core.Tests buffer, but they already do (Score: 20)

The Core.Tests fixture today builds `new LoggerFactory(new ILoggerProvider[] { _provider })` (LoggerCaptureFixture.cs:33), which already passes Trace and above. Debug entries reach the buffer now. Only Extensions.Tests changes from the `AddLogging` default (Information) to Trace. The comment T1.1 step 3 asks for would state something untrue for Core.Tests.

**Evidence**: tasks.md:73 "Note that the factory passes Trace and above, so Debug entries now land in the buffer."

**Recommendation**: For Core.Tests, write "the buffer includes Debug entries" without "now". Keep the "now" wording for Extensions.Tests only (T2.1 step 2).

---

## Summary

| Score Range | Count |
|-------------|-------|
| 90-100 (Critical) | 0 |
| 70-89 (High) | 0 |
| 50-69 (Medium) | 3 |
| 0-49 (Low) | 3 |

**Total findings**: 6
**Findings at or above threshold (60)**: 0

## Verified as correct

**Collection membership**
- **Extensions.Tests**: 42 `DarkerHostBootstrap` members, split 20 leave / 22 stay:
  - Leave: 7 root host-only and 10 PipelineValidation host-only files (the ADR's 17), plus 3 PipelineValidation capture files.
  - Stay: 9 in `Logging/`, 6 root `AdoptionDiagnostics` files, and 7 `AmbientProbeScenario` files.
  - Every listed filename exists.
- **Extensions.AspNetCore.Tests**: 9 members, split 7 leave / 2 stay. The filenames match.
- **Done-check greps**: `grep -rl 'Collection("DarkerHostBootstrap")'` does not match `[CollectionDefinition("DarkerHostBootstrap", …)]`, so it gives 42 today and 22 (Extensions) and 2 (AspNetCore) afterwards. Both done-checks are internally consistent.
- **The 7 root host-only files**: each uses `using var provider` and registers only `NullLoggerFactory.Instance`, with no `AddLogging`.
- **AspNetCore's 7 host-only files**: none calls `AddLogging`. `RequestHost` registers `NullLoggerFactory`. Only the 2 adoption tests call `AddLogging(b => b.AddProvider(logs))`.
- **Other process-wide state**: none of the freed files touches `QueryLoggingJsonOptions`, `DarkerActivitySource` or `DarkerMeter`. They mention `ApplicationLogging` only in comments.

**Logging files**
- **The five capture files** each contain `services.AddLogging(b => b.AddProvider(_logs.Provider))`. Two of them contain it twice. Each test calls `_logs.Clear()` first.
- **The container-based override facts** have no `finally`, as stated: the sync teardown file's first fact (line 15), and the async teardown file's facts at lines 17 and 34, which use `LifetimeFaultProcessor` at line 112. The other overrides and the #430 test restore `previousFactory` in `finally`.
- **The `<TTag>` generic doubles** are exactly the six listed.
- **The seven pre-bind types** all exist, and each is used by the capture file the task names. The excluded override types also exist.

**Core.Tests**
- 23 files use `LoggerCaptureFixture`, not counting the fixture file itself.
- Only `Logging/LoggerCaptureFixture.cs` assigns `ApplicationLogging.LoggerFactory`.
- No Core.Tests file uses `AddDarker`, `ServiceCollection` or a container-resolved `IQueryProcessor`.
- The `AsyncReleaseFault*` and `StreamReleaseFault*` doubles and the three `*Tag` files exist. They are used only by the named test file. `AsyncProcessor<TTag>` is at line 120.

**Project facts**
- **Target frameworks**: net8.0–net11.0 in all three projects.
- **Project references**: Extensions.Tests references Core.Tests, and AspNetCore.Tests references Extensions.Tests, which justifies the phase order.
- **xunit**: version 3.2.2, and there is no `xunit.runner.json` or `CollectionBehavior` attribute.
- **Production code**: `BuildQueryProcessor` (ServiceCollectionExtensions.cs:76-77) re-points the global, and `PipelineBuilder`'s static logger is at `src/Paramore.Darker/PipelineBuilder.cs:18`.

**Task form and workflow**
- **Tag form**: every checkbox leads with the tag (`**VERIFY: T0.1 — …**`, `**STRUCTURAL: …**`, `**DOC: …**`), and ralph recognises all three tags. No task tries to encode the review gear. The absence of TEST and CHARACTERISE tasks is justified by C1.
- **Commit shape**: the branch so far has only `docs:` commits (5), so T5.3's "exactly three `refactor:`" and "no `feat:`/`test:`" are reachable.
- **Tidy-first compatibility**: `/refactor:tidy-first` commits structural work as `refactor:`, which matches the per-task commit messages.

**Coverage and writing**
- **Coverage**: every FR, NFR, constraint, assumption, AC and ADR step or touched-type row maps to a task.
- **Tone**: no references to the authoring conversation or to ephemeral state.
- **Licence header**: the requirement matches `.agent_instructions/documentation.md` § Licensing.
