# Review: design — 018-pin_test_logging

**Date**: 2026-12-20
**Threshold**: 60
**Verdict**: PASS

No findings at or above threshold 60. Consider addressing lower-scored items.

## Findings

### 1. The Positive bullet on deliberate overrides contradicts the FR4 bullet (Score: 45)

The Scope section says the override tests restore `Initializer.Factory` *instead of* whatever factory they found. A Positive consequence, carried over unchanged from the first draft, says they leave the global *as they found it*. Both cannot be true. In the serialised phase, an override test often finds `NullLoggerFactory` (left there by a capture test that no longer registers logging) or a container factory, and it now leaves `Initializer.Factory`. This is the stale-summary case that documentation.md § *Re-read the whole document* is meant to catch.

**Evidence**:
- ADR:48: "restore `Initializer.Factory` instead of whatever factory they found".
- ADR:349: "Deliberate overrides leave the global as they found it."
- requirements.md:48 (FR4): "not a factory captured from whatever ran before them".

**Recommendation**: Rewrite line 349, for example: "Deliberate overrides leave the global pinned to the shared factory. Today the container-based throwing tests leave a throwing factory behind (FR4)."

---

### 2. The AdoptionDiagnostics timing argument appears six times (Score: 40)

Round 2 fixed the adoption-warning finding by adding the same explanation in several places. The ADR now says roughly the same thing at six points: the logger is created from the global at the first warning, just after `BuildQueryProcessor` sets the global to the test's own container, and the serialised collection stops a parallel host re-pointing the global in between. Lines 137 and 311 are almost word for word the same. documentation.md (§ *Re-read the whole document*; lines 113–124 on blocks that duplicate) asks for one statement plus references to it.

**Evidence**: ADR:85 (Context), :92 (forces), :137 (invariant 4), :162 (collection table), :311 (Technology Choice), :367 (Risks row).

**Recommendation**:
- Keep the full argument in the Technology Choice at :311.
- Cut invariant 4 (:137) to one clause pointing to it.
- Drop the second half of the forces bullet (:92), because Context :85 already states the fact.
- Leave the table row and the Risks row: they are terse and do different jobs.

---

### 3. The Risks row on referenced initializers only covers the AspNetCore process (Score: 25)

The prose at :207 says *Risks and Mitigations* explains why both cross-assembly initializers are harmless. The Risks row (:369) only covers the Extensions.Tests initializer running inside AspNetCore, triggered by the two adoption tests.

The other case is the Core.Tests initializer running inside the Extensions.Tests process. Eight Extensions.Tests files use Core.Tests types, for example `QueryProcessorIntegrationTests.cs` and `When_adding_darker_with_registered_tracer_should_pass_tracer_to_processor.cs`. None of them is in `DarkerHostBootstrap`, so the re-point fires in the parallel phase. None of the serialised tests (adoption, capture, override) touches a Core.Tests type: `SimpleHandlerFactory` and the related doubles are in `src/Paramore.Darker`. So the conclusion holds, but the row does not show it.

**Evidence**:
- ADR:207 and :369.
- `grep -rl 'Paramore.Darker.Core.Tests' test/Paramore.Darker.Extensions.Tests` returns 8 files, none carrying `[Collection("DarkerHostBootstrap")]`.

**Recommendation**: Add one sentence to the row saying that in `Extensions.Tests` the Core.Tests initializer fires from parallel host-only tests, and that no serialised test uses a Core.Tests type.

---

### 4. "111 `AddDarker` files" counts a substring (Score: 15)

Of the 111 files containing the text `AddDarker`, 106 call `AddDarker(`. The rest only match through `AddDarkerScopeProvider` and similar names. The size of the number does not change Alternative 2's argument.

**Evidence**:
- ADR:377.
- `grep -rl "AddDarker(" test/Paramore.Darker.Extensions.Tests --include='*.cs' | wc -l` returns 106.

**Recommendation**: Say "106 files that call `AddDarker`", or "over a hundred".

---

## Summary

| Score Range | Count |
|-------------|-------|
| 90-100 (Critical) | 0 |
| 70-89 (High) | 0 |
| 50-69 (Medium) | 0 |
| 0-49 (Low) | 4 |

**Total findings**: 4
**Findings at or above threshold (60)**: 0

Verified as correct, so no finding:
- **Diagrams.** Both mermaid blocks render with mmdc@11: exit 0, SVG produced. The entity count (`&lt;|&gt;|&amp;`) is 0. Neither diagram shows the shared factory registered in a container. The sequence diagram's capturing test re-points the global to "a container or null factory", which matches capture files that no longer call `AddLogging`.
- **The five static-logger capture files hold 8 facts** (2+1+2+1+2).
  - Once `AddLogging(b => b.AddProvider(_logs.Provider))` is removed, their containers have no `ILoggerFactory`. `BuildQueryProcessor` then sets the global to `NullLoggerFactory.Instance` (`ServiceCollectionExtensions.cs:76`).
  - None of them disposes its provider, and none depends on the container's own logging.
  - Every asserted entry comes from a pre-bound type:
    - the Error entries come from `PipelineBuilder` and `QueryLifetimeScope`, and `QueryLifetimeScope` receives `PipelineBuilder`'s `_logger` (`PipelineBuilder.cs:70,132,366`);
    - "Executing query" comes from `QueryLoggingDecorator`.
  - The only Error-level logging calls in core are in those two types, so the "no Error" assertion is meaningful for its pipeline.
- **Pre-bind list.**
  - All seven closed types exist in `Extensions.Tests/TestDoubles`.
  - Each is used only by its one capture file, and no deliberate-override test uses one.
  - The excluded override types all exist (`LoggingFault*Result`, `LoggingFault*<TTag>`, `DebugLogFaultResult<TTag>`), and `DebugLogFaultQuery` carries the comment the ADR cites.
- **AdoptionDiagnostics timing.**
  - `_logger ??= ApplicationLogging.CreateLogger<AdoptionDiagnostics>()` runs at the first `WarnOnce`, during query execution (`AdoptionDiagnostics.cs:46`).
  - Inside the adoption tests, nothing between the resolution of `IQueryProcessor` and the first warning re-points the global:
    - the foreign-container test builds a container with no Darker in it;
    - the two-container test runs each scenario to completion before building the next;
    - in AspNetCore, `new CapturingLoggerProvider()`, which triggers the Extensions.Tests initializer, comes before `BuildServiceProvider`.
- **The `Provider` removal is safe.** The adoption files use `scenario.Provider` (a `ServiceProvider`), not the fixture's `Provider`.
- **Core.Tests tag collapse is safe.**
  - The tag doubles hold no static state.
  - All assertions filter by `ReferenceEquals(e.Exception, fault)`.
  - `nameof` drops type arguments.
  - The tag classes and their stale comment are deleted together.
  - Core.Tests assigns the global only in the fixture.
- **Collection counts.** 42 and 9 confirmed.
- **Headings.** They match the 0026 and 0027 skeleton.
- **Frontmatter and index row.** They match.
- **Tone.** There are no references to participants in the authoring conversation or to review rounds.
- **C5.** It stays within bounds: the reflection is in the initializer only, with `throwOnError: true`, and step 4 records it in testing.md.
- **Brighter references.** All the cited files exist. Brighter's Core.Tests initializer uses `RunClassConstructor`, and its Extensions.Tests initializer does not.
- **The 0026 forward note** is consistent with 0028.
- **Release notes.** None needed, because nothing changes under `src/`.

## Earlier findings

| # | Round-2 finding | Status |
|---|---|---|
| 1 | Ambient-probe move broke the two-container assertion | Holds. FR3 is amended (requirements.md:47), the adoption and ambient-probe tests keep per-container capture (ADR:47, :290, :311), and the assertion is unchanged |
| 2 | False reason for keeping Core.Tests tags | Holds. The tags collapse and the tag classes, along with their comment, are deleted (ADR:50, :273, :329) |
| 3 | No readability figures in the correction commit | Holds. Commit 871f397 carries before and after figures |
| 4 | NFR4 not measured | Holds. Step 5 records wall-clock time before step 1 and after step 3 (ADR:338) |
