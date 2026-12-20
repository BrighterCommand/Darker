# Review: design — 018-pin_test_logging

**Date**: 2026-12-20
**Threshold**: 60
**Verdict**: NEEDS WORK

4 findings at or above threshold 60. Address these before approving.

## Findings

### 1. Pre-binding by reflection on the internal `PipelineBuilder`1` breaks testing.md's no-coupling rule, and a public route was set aside (Score: 72)

testing.md says the rules in *Test Scope and Isolation*, *Narrow and deep* and *No InternalsVisibleTo* "all forbid the same one thing — coupling a test to the module's implementation details". It also says "It should be possible to refactor implementation details, without breaking tests." The plan resolves ``Paramore.Darker.PipelineBuilder`1`` by its string name from a test project, closes it, and runs its class constructor. That is a direct dependency on an internal type. It is worse than `InternalsVisibleTo`, because no compiler checks it. If `PipelineBuilder<TResult>` is renamed or moved to another namespace, which is a purely internal refactor, the module initializer throws and the whole of `Extensions.Tests` stops working. The ADR admits the coupling ("couples one helper in one file to one internal type name") and treats the loud failure as the mitigation. testing.md accepts no such exception. Under its own rule, the only honest options are to make the type public and record the widening, or to reach the behaviour through existing exports. NFR1 rules out the first. For the second, the ADR itself names a public-surface route: a warm-up query through the public `QueryProcessor`, which closes `PipelineBuilder<TResult>` without naming it. The ADR rejects that route for convenience: it "would need a handler and registry for each type, and it would write log entries at module load". With NFR1 and testing.md pulling against each other, this is a requirements conflict. The ADR resolves it silently in favour of the internal route.

**Evidence**: ADR:247 ("resolves ``typeof(QueryProcessor).Assembly.GetType("Paramore.Darker.PipelineBuilder`1", throwOnError: true)``"); ADR:298-300 (warm-up query rejected); ADR:302-304; ADR:354. testing.md:109-113 and 137-142. `src/Paramore.Darker/PipelineBuilder.cs:16` (`internal sealed class PipelineBuilder<TResult>`).

**Recommendation**: Pre-bind through the public surface. Run one warm-up `Execute`/`ExecuteAsync`/`ExecuteStream` per listed result type through a `QueryProcessor` built with the `Simple*`/`InMemory*` doubles. The loggers have just been pinned to the shared factory, so any entries go to a buffer that every reader clears first. Alternatively, raise the NFR1-versus-testing.md conflict in requirements and get an explicit decision there. Do not record it as a "departure from Brighter".

---

### 2. The reason the three pipeline-validation tests stay serialised is false; they can leave the collection (Score: 68)

The collection table keeps a test that "captures through a host whose factory can become the global (the three pipeline-validation tests)". The stated reason is "Static loggers of parallel tests could bind to that host's factory and write into its capture". A host's factory becomes the global only through `BuildQueryProcessor`, which runs only when `IQueryProcessor` is resolved. None of the three hosts resolves it:
- `DarkerValidationHostedService` calls `_provider.ValidateAll()`.
- `ValidateAll` resolves only `IAmAPipelineValidator`, `DecoratorOrderingRule` and `ServiceRegistrationSnapshot`.
- The logger the tests assert on is the injected `ILogger<DarkerValidationHostedService>`.

So no static logger can ever bind to these hosts' factories. Two of the three also filter their provider to the hosted-service category, so nothing else could reach their capture even if it tried. The ADR moves 10 other `PipelineValidation` host tests, built the same way, out of the collection. That makes this a self-contradiction, not a judgement call. It also means:
- FR6 and AC5 fail for these three tests: they keep the collection although the logging global was their only reason.
- NFR4 is understated: 27 files can leave, not 24.
- The FR3 bullet presents a carve-out instead of flagging that FR3 ("Every log-asserting test captures through the pinned factory") is not met for these tests.

**Evidence**: ADR:47, 160, 288. `src/Paramore.Darker.Extensions.DependencyInjection/DarkerValidationHostedService.cs:52,73`; `PipelineValidationExtensions.cs:96-110`; `ServiceCollectionExtensions.cs:31,76-77` (the only place the global is set); `test/.../PipelineValidation/When_validation_finds_only_warnings_should_log_them_and_start.cs` (`AddFilter<CapturingLoggerProvider>((category, _) => category == HOSTED_SERVICE_CATEGORY)`).

**Recommendation**: Remove row 2 of the collection table. Move the three tests to the "No" row, or give a real, verified reason they must stay. Update the 24/17/25 counts, NFR4, the Positive bullet and the "unchanged" list. Either reword FR3's discharge to cover injected `ILogger<T>` loggers, which never pass through the global, or flag FR3 for amendment in requirements.

---

### 3. "Met in part" for FR6 and NFR3 is not squared with the requirements or the ACs (Score: 62)

The Scope section declares FR6 and NFR3 "met in part", but does not say whether the requirements should be amended or whether an acceptance criterion now fails.
- **AC5** requires that "Anything that stays carries a comment saying why", and FR6 says "the reason is recorded next to it". The ADR records the reason only once, in the collection's doc comment. The 25 + 2 files that stay get no comment of their own, apart from the tag doubles.
- **NFR3/AC8** require the suites to pass "with parallelisation enabled and in any order". Read plainly, the design meets this, because serialised collections still run with parallelisation enabled. Calling it "met in part" leaves a reader unsure whether AC8 passes.
- **FR6** asks that tests "no longer need a unique result type". The ADR replaces that workaround with a hand-kept pre-bind list and keeps every tag.

The requirements and the ADR now disagree, and the ADR does not say which one changes.

**Evidence**: ADR:50 ("FR6 … met in part"), ADR:54 ("NFR3 … met in part"), ADR:263. requirements.md:50, 57, 85, 88.

**Recommendation**: Decide which document changes. Either amend FR6, NFR3, AC5 and AC8 in requirements.md to state what is now true (capturing tests stay serialised because they share a buffer, and the reason lives in the collection doc comment), or add a one-line reason comment to each file that stays. Then remove "met in part" and state what is met.

---

### 4. The ADR overrides a test convention in Accepted ADR 0026 without saying so (Score: 60)

ADR 0026 is Accepted. Its Implementation Approach sets this convention: "Tests that build a host or a provider with real logging carry `[Collection("DarkerHostBootstrap")]`". It also places the `throwOnError` host test "in the DarkerHostBootstrap collection". ADR 0028 removes the collection from 10 `PipelineValidation` files that build a real `Host.CreateApplicationBuilder()` host, including `When_validation_finds_an_error_and_throw_on_error_is_true_should_fail_host_start`. ADR 0028 cites 0026 only for its disposal rule, and says 0026 "refer[s] to it by that name". It never says that it supersedes 0026's membership rule. adr_frontmatter.md requires a partial supersession to be noted in prose.

**Evidence**: docs/adr/0026-lifetime-scope-validation.md:352, 368. ADR 0028:164, 263, 276, 393.

**Recommendation**: In Scope, add a bullet saying that this ADR replaces the collection-membership convention in 0026's Implementation Approach, and that 0026's rule against disposing a real `ILoggerFactory` still holds. Mention the same in References. Consider adding a one-line forward note to 0026.

---

### 5. The ADR gives two different answers on whether unique result types are removed (Score: 50)

The Scope section and Consequences both say that no unique result type is removed, and that "The Core.Tests tags were never a binding workaround in a project with one factory." Implementation step 1 then tells the implementor to "Check the history of the `AsyncReleaseFault*` and `StreamReleaseFault*` tag doubles. Collapse them only if logger binding was their sole reason." The ADR states a conclusion and also leaves the same question open as an investigation.

**Evidence**: ADR:50, 326, 357.

**Recommendation**: Settle it during design. Either check the history now and drop step 1's conditional, or turn the Consequences sentence into an open item.

---

### 6. The failure-mode claim for a throwing module initializer is inaccurate (Score: 40)

The ADR says that if a listed type's initializer throws, "Every test in the assembly then fails with that exception". An xunit.v3 test project is an executable, so its module initializer runs before `Main`. A throw there ends the process. The runner reports a crash or a load failure, not per-test failures. In the AspNetCore process, `Extensions.Tests`' initializer runs at the first use of one of its types, for example `CapturingLoggerProvider` in the two adoption tests. There it would surface as a `TypeInitializationException` inside whichever test triggered it.

**Evidence**: ADR:228, 304.

**Recommendation**: Restate the claim: the test process fails to start, which is still loud. Add the cross-assembly case, where it is the first test touching an `Extensions.Tests` type that fails.

---

### 7. The decision table does not justify the AspNetCore pin (Score: 40)

The decision table asks two questions. `Extensions.AspNetCore.Tests` answers "No" to the first: it asserts on no static logger. Its only capture is `AdoptionDiagnostics`, which the ADR routes through container registration. By the ADR's own rule ("A project that captures nothing gains nothing from a pin, because its hosts re-point the global anyway"), the pin there buys nothing beyond NFR5 consistency. The table still says "Needs: Pin only" as though the two questions produced that answer. Separately, the two AspNetCore capture tests use `Extensions.Tests`' `CapturingLoggerProvider`. That makes them the trigger for `Extensions.Tests`' initializer, including its reflection pre-binds, running in the AspNetCore process. The Risks row covers the general case, but not that these two tests are where it happens.

**Evidence**: ADR:147, 153, 366. `When_queries_run_inside_a_request_…cs:7,22` (`using Paramore.Darker.Extensions.Tests.Logging; new CapturingLoggerProvider()`).

**Recommendation**: State that the AspNetCore pin exists for NFR5 consistency. Note in the Risks row that the two capture tests trigger `Extensions.Tests`' initializer.

---

### 8. Several survey counts are inaccurate or counted on different bases (Score: 35)

- "24 files via `LoggerCaptureFixture`" in `Core.Tests`: 24 files mention it, but one is `LoggerCaptureFixture.cs` itself, so 23 test files use it.
- `Extensions.Diagnostics.Tests`, "Yes, 6 host files": 6 files call `AddDarker`, but only 1 resolves `IQueryProcessor`, and resolving it is the only thing that re-points the global.
- `Validation.*`, "1 host file each": each project has 2 `AddDarker` files, of which 1 resolves `IQueryProcessor`.

So the Diagnostics row and the Validation rows count different things. The other numeric claims check out: 42/9 members, 17/7 leaving, 111 `AddDarker` files, 5 files and 7 types, 18 Caching hosts, the project references, and the two folders with no project file.

**Evidence**: ADR:145, 149, 150.

**Recommendation**: Count every row on one basis, files that resolve `IQueryProcessor`, and correct 24 to 23.

---

### 9. The Context opening and the problem section carry type names and citations inside argument prose (Score: 30)

Context opens with `static readonly ILogger` and `ApplicationLogging.LoggerFactory` before the reader learns the problem: log-asserting tests pass or fail depending on test order. The problem section's mechanism paragraph puts two `file:line` citations into argument prose (`ApplicationLogging.cs:7`, `ServiceCollectionExtensions.cs:76-77`). documentation.md puts citation density in Implementation Approach.

**Evidence**: ADR:25, 81, 83.

**Recommendation**: Open Context with the symptom in user terms. Move the citations to Implementation Approach, or to the Where-each-type-is-touched table.

---

### 10. Roles table: the classifiers do not match the prose, and one row names a line of code as its type (Score: 25)

The prose says "`Initializer` decides where loggers bind", but its classifier lists only knowing and doing. The "Routes container-resolved logging" row gives a line of code, `services.AddSingleton<ILoggerFactory>(Initializer.Factory)`, as its Type.

**Evidence**: ADR:212, 216, 219.

**Recommendation**: Either add **deciding** to `Initializer`'s classifier or reword the prose. Name the role's holder as "each capturing host test" and put the line of code under Responsibilities.

---

Verified as correct, so no finding:
- Both mermaid diagrams render with mmdc@11 (exit 0, SVG produced). The sequence diagram, rendered to PNG at 1600px wide, reads clearly.
- No HTML entities in the file (count 0).
- Headings match the 0026 and 0027 skeleton in wording, order and nesting.
- Frontmatter: `id` matches the file name, status matches the body, the tags come from the taxonomy, and the index is regenerated.
- No references to participants in the authoring conversation, and no references to ephemeral state.
- Technical claims that hold:
  - `LoggerFactory.AddProvider` adds the provider to loggers it already created, and there is no remove.
  - `LoggerFilterOptions` defaults pass Trace and above, and `AddLogging` passes Information and above.
  - An instance registered with `AddSingleton` is not disposed by the container.
  - `AdoptionDiagnostics` reads the global lazily (line 46).
  - `DarkerValidationHostedService` takes an `ILogger<T>`.
  - The seven pre-bind types, the five excluded override types, and the claim that `Core.Tests` has no `AddDarker` call and no assignment to the global outside the fixture.
- No release-notes section is needed, because nothing outside the tests changes.

## Summary

| Score Range | Count |
|-------------|-------|
| 90-100 (Critical) | 0 |
| 70-89 (High) | 1 |
| 50-69 (Medium) | 4 |
| 0-49 (Low) | 5 |

**Total findings**: 10
**Findings at or above threshold (60)**: 4
