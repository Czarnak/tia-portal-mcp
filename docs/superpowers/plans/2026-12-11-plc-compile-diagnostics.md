# Plan: PLC compile evidence — PR B (#268): owner-attributed, unredacted import diagnostics

Source decisions: the approved spec, section "PR B" and D1–D9 (PR #279, commit `389aff42`,
`docs/superpowers/specs/2026-12-09-plc-compile-evidence-design.md`) and its probe report (commit
`6ca0e225`). Read both with `git show <sha>:<path>`. PR A0 (#277) and PR A (#279) are merged; the
compile-scope split (D1) is already documented, so PR B does not touch scopes.

## Decisions added while planning (2026-12-11)

| #   | Decision                                                                                                                                                                                                                                        |
| --- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| D10 | Each kept import-outcome row gets a conditional `object` member: the nearest object label with its user-group chain (`Group/Sub/Name (FC1)`), built during the same walk. Category text is never included. `compile_check` rows stay unchanged. |
| D11 | The outcome is bounded by fixed worker limits under the 60,000-character item-budget floor (budgets are raise-only), like `compile_check`'s own fixed limit. No request plumbing.                                                               |
| D12 | If the target's object node is not found in a PLC's tree, that PLC's rows keep `owner` null and its owner counts are null. Unprobed shapes (software-unit targets, localized labels, other PLCs) therefore never claim `other`.                 |
| D13 | Live probing happens only in the final live gate; unprobed shapes are recorded as follow-ups.                                                                                                                                                   |

## Global constraints (copy into every task brief)

- **Branch:** `fix/plc-compile-diagnostics-268` from `main`. Never push without approval.
- **Per task:** write the failing tests first and watch them fail, implement the smallest change,
  run the task test command, run `dotnet csharpier format` on changed files, then commit with a
  one-line `<type>: <description>` (no body, no trailers). The orchestrator runs the full suite;
  implementers run only their task tests.
- **Commands (PowerShell, not Bash; `/p:` flags):**
  - Build: `dotnet build TiaMcpServer.slnx -m:1 /p:UseTiaPortalReferenceStubs=true`
  - Task tests: `dotnet test TiaMcpServer.Tests --no-build --filter "FullyQualifiedName~<Class>"`
  - Suite: `dotnet test TiaMcpServer.Tests --filter "Category!=Packaging"`
  - Docs: `python -I scripts/verify-docs.py --archive-tag docs-archive-2026-10-30`
- **Spec constraints:** no extra Portal calls beyond reading names already resolved for the
  target; no new host processing beyond linear validation of bounded fields; budgets read the
  effective `MaxItemChars`/`MaxDocumentChars`; every new conditional member is registered in
  `ConditionalMemberRegisterTests` with a description of when it appears.
- **Never** write TIA project names or paths into repo files, tests or commits.
- **Seams:** the test project links worker sources; Siemens types are stubs. `CompilerResultMessage`
  is reached only through the `Flatten` delegates, so all walk tests use plain fake message trees.

## Probe facts the code relies on (from the probe report)

- Every compile scope returns the same rooted tree: PLC node (label = PLC name) → category node
  (UI-language text) → one node per user group → object node `Name (FC1)`/`(FB2)`/`(DB3)` or
  `Name (UDT)` → message nodes (network number, `Interface`, …). A separate depth-1 root carries
  the summary `Compiling finished (…)` with a null `Path`.
- `Path` is only the node's own label. Container nodes have an empty description. The object node
  can carry the target's own message, and can appear twice under one parent.
- Whole-PLC compiles add depth-1 `Safety` and `Consistency check` nodes; `Path` can be null or empty.

## After the tasks (orchestrator and maintainer, not part of any task brief)

1. **Branch check:** full suite green, `dotnet csharpier check .`, docs check 0 errors.
2. **Live gate (maintainer authorization required, disposable project the owner names; never
   saved; restore baseline hashes).** Build with real assemblies
   (`/p:TiaPortalV21Dir=...`), drive `TiaMcpServer.dll --access-mode full` through a stdio MCP
   driver, `bind_project` first. Cases:
   - L1 XML `patch_block_logic` introducing an SCL error in an FC inside a nested user group:
     a target `Error` row with the real description, `object` = group chain + label,
     `targetErrorCount:1`, `compileDetailsOmitted:false`.
   - L2 source `update_block_logic` of a valid FB while an unrelated FC is broken: the FC's rows
     are `other` with their own `object`, `targetErrorCount:0`, `otherErrorCount≥1`.
   - L3 `update_type_content` with the unrelated FC still broken: the type's own information row is
     `target`.
   - L4 a block in a software unit, if the project has one: rows untagged, counts null.
   - L5 `compile_check` on the PLC: no `owner`/`object`/owner counts; otherwise unchanged.
     Raw responses go to `priv/live-gate-268/`; the report is written in Task 7.
3. Task 7 (docs) runs only after the live gate passes.

---

### Task 1 — contract members and register

**Files:** `TiaMcpServer.Contracts/Block/CompileMessageInfo.cs`,
`TiaMcpServer.Contracts/Plc/PlcCompileInfo.cs`,
`TiaMcpServer.Tests/Json/ConditionalMemberRegisterTests.cs`.

**Produces:**

- `CompileMessageInfo.Owner : string?` — `"target"` or `"other"`; conditional
  (`[JsonIgnore(Condition = WhenWritingNull)]`). Appears only on import-outcome rows of a PLC whose
  target object node was located.
- `CompileMessageInfo.Object : string?` — conditional. Appears only on import-outcome rows that lie
  inside an object node: `Group/Sub/Name (FC1)`, descriptive, not a selector.
- `PlcCompileInfo.TargetErrorCount : int?`, `PlcCompileInfo.OtherErrorCount : int?` — conditional.
  Appear only on an import-outcome PLC whose target was located and whose walk was not truncated.
- `TiaMcpServer.Contracts` stays netstandard2.0 and Siemens-free.

**Tests:** register entries for the four members (with descriptions as above); a serialization
test that a `compile_check`-shaped report with null members writes none of them.

Run: task tests `ConditionalMemberRegisterTests` and `CompileCheckInfoTests`. Expected: register
test fails before the entries exist, then passes.
Commit: `feat: add compile owner members to the report contract`.

### Task 2 — one diagnostic sanitizer for every compile report

**Files:** new `TiaMcpServer.OpennessWorker/Openness/Block/CompileDiagnosticSanitizer.cs`;
`CompileReportProjection.cs`; tests in `TiaMcpServer.Tests/Block/CompileReportProjectionTests.cs`
(link the new file in `TiaMcpServer.Tests.csproj` if the Block folder is enumerated).

**Produces:** `internal static string CompileDiagnosticSanitizer.Sanitize(string text, out bool removed)`.

- Replaces each `tia-mcp-`-prefixed name token, each drive-letter path (`C:\…`, `C:/…`) and each
  UNC path (`\\server\…`) with one fixed marker `[removed]`; sets `removed`.
- Replaces control characters with spaces (today's `ReplaceControls` behavior, moved here).
- Pure, linear, no allocation when nothing matches.
- `Flatten` applies it to every description and path before `TakeText`; a removal sets
  `WasTruncated`, so `compile_check` gets the omission note too (spec: shared with `compile_check`).

**Tests:** names the break each one catches —

- `SanitizerRemovesStagingNames` (a `tia-mcp-import-<guid>` token disappears);
- `SanitizerRemovesDriveAndUncPaths` (both slash styles; UNC);
- `SanitizerKeepsProjectLabels` (`Name (FC1)`, `Group/Sub`, `Tag #X not defined.` unchanged,
  `removed:false`);
- `CompileCheckFlattenNotesRemoval` (a removed path adds the omission note).

Run: task tests `CompileReportProjectionTests`. Expected: new tests fail first, then pass; existing
`compile_check` fixtures unchanged.
Commit: `fix: share one compile diagnostic sanitizer`.

### Task 3 — observation walk: owner, object, container drop, ranking, counts

**Files:** new `TiaMcpServer.OpennessWorker/Openness/Block/CompileOwner.cs`;
`CompileReportProjection.cs`; `CompileChecker.cs` (internal signatures only); tests in
`CompileReportProjectionTests.cs` and `CompileCheckerTests.cs`.

**Produces:**

- `internal sealed class CompileOwner(string plcName, IReadOnlyList<string> groupChain,
string objectName, CompileOwnerKind kind)`; `enum CompileOwnerKind { Block, Type }`.
- `CompileReportProjection.Flatten(…, Budget budget, CompileOwner? owner, bool observation)`.
  Existing `compile_check` callers pass `observation:false` and get today's rows exactly.
- `CompileChecker.CompileObserved(ProjectBase project, string? plcName, string? blockPath,
CompileOwner? owner)`; `BuildPlcCompileInfo` threads `owner` and `observation:true`.

**Rules (observation mode only):**

- Carry a label stack through the walk. Depth 1 = PLC label; depth 2 = category (never compared);
  deeper = groups then object. An _object label_ matches `^(.+) \((UDT|[A-Z]+\d+)\)$`.
- **Target node (D6):** depth-1 label equals `owner.PlcName` (ordinal), the labels between depth 2
  and the node equal `owner.GroupChain` exactly (ordinal), and the node label is
  `owner.ObjectName + " ("` followed by `UDT)` for `Type` or `<letters><digits>)` for `Block`. The
  node and its whole subtree are `target`; repeated matching nodes are all target.
- **Object of a row (D10):** the first object-label node on the stack below depth 2, prefixed by the
  group labels above it, joined with `/`. Rows outside any object node have `object` null.
- **Owner:** if the PLC's target was located, every kept row is `target` or `other`; otherwise all
  `owner` null (D12). `owner` null also when `owner` argument is null or `PlcName` differs.
- **Container drop (D7):** rows with an empty description are not added and do not consume the
  message budget; their children are still walked.
- **Ranking (D7):** after the walk, stable-sort the PLC's rows: target Error/Warning, other
  Error/Warning, target Information, rest. Without a located target: Error/Warning, then rest.
  Ranking runs before `BoundSerializedReport`, so trailing removal drops the least important rows.
- **Counts:** `TargetErrorCount` = kept `Error` rows owned by target; `OtherErrorCount` = kept
  `Error` rows owned by other with non-null `object` (so the summary row is not counted). Both null
  when the target was not located or the walk was truncated.
- Cost: one label stack per walk, O(nodes), no extra Portal reads.

**Tests:**

- `ObservationTagsTargetSubtreeIncludingObjectNode` (object node's own message is target);
- `ObservationRequiresExactGroupChain` (same name in another group → other);
- `ObservationIgnoresCategoryText` (any depth-2 label works);
- `ObservationSplitsBlocksFromTypes` (`Name (UDT)` is not a Block target and vice versa);
- `ObservationTagsRepeatedObjectNodes`;
- `ObservationBuildsObjectWithGroupChain` and `SummaryRowHasNoObject`;
- `ObservationDropsContainersButWalksChildren`;
- `ObservationRanksTargetErrorsFirst` (and owner-blind order when not located);
- `ObservationLeavesRowsUntaggedWhenTargetNotFound` (counts null);
- `ObservationNullsCountsWhenTruncated`;
- `ObservationAcceptsNullAndEmptyPaths`;
- `CompileCheckRowsUnchanged` (observation:false: containers kept, DFS order, no new members).

Run: task tests `CompileReportProjectionTests` and `CompileCheckerTests`. Expected: new tests fail
first, then pass.
Commit: `feat: attribute observed compile messages to the import target`.

### Task 4 — pass the owner from block and type imports

**Files:** `Openness/Block/BlockImporter.cs` (XML and source routes, `ObservePostconditions`),
`Openness/Plc/PlcTypeImporter.cs`, `Openness/Plc/PlcTypePostconditionVerifier.cs`,
`CompileOwner.cs` (factories); tests in `BlockImporterRouteSourceTests.cs`,
`BlockImportCoordinatorTests.cs` or the type verifier tests, whichever already holds the seam.

**Consumes:** `CompileOwner`, `CompileChecker.CompileObserved(…, CompileOwner? owner)` from Task 3.

**Produces:**

- `static CompileOwner? CompileOwner.ForBlock(ResolvedBlockTarget target)` and
  `ForType(ResolvedTypeTarget target)`: built from the **preflight** target before the native
  import, from names already resolved (`PlcName`, `CanonicalGroupPath` split into the user-group
  chain below the root blocks/types group, `Block.Name`/`Type.Name`). Return null for a
  software-unit owner (D12/D13) and when a name read throws a recoverable Openness exception
  (`OpennessExceptions.IsRecoverable`); non-recoverable exceptions still escape.
- `ObservePostconditions` and `PlcTypePostconditionVerifier.Observe` take `CompileOwner? owner`
  and pass it to `CompileObserved`. Deferred compilation and `compileAllowed:false` ignore it.
- Verify the `CanonicalGroupPath` format in `BlockTargetResolver`/`PlcTypeTargetResolver` before
  splitting; if it does not give live group names, read them from the resolved group chain
  instead (still no reads after the import).

**Tests:** XML and source routes pass a block owner with the live-cased group chain; the type route
passes a `Type` owner; a unit-scoped target passes null; a recoverable failure while building the
owner yields null without failing the import.

Run: task tests for the touched test classes. Expected: fail first, then pass.
Commit: `feat: pass the import target to the compile observation`.

### Task 5 — outcome projection keeps the detail; host validator in step

**Files:** `Openness/Block/BlockImportOutcomeProjection.cs`,
`TiaMcpServer/Worker/BlockImportOutcomeValidator.cs`; tests in
`CompileReportProjectionTests.cs` (rewrite the `pw`/`SecretNode` test around line 220),
`BlockImportOutcomeInfoTests.cs`, and the validator tests.

**Worker projection (D2, D11):**

- `CopyReport` copies `Description`, `Path`, `Object`, `Owner` and both counts, through
  `CompileDiagnosticSanitizer`. `BlockPath` is copied (it is the caller's own selector).
  Worker-authored `DiagnosticNotes` are copied verbatim (up to `MaxNotes`).
- Limits become the `compile_check` limits: 1,024 characters per field, 32,000 total diagnostic
  text, 200 messages; `MaxPlcs` stays 8. `MaxSerializedChars` = **48,000** (12,000 headroom under
  the 60,000 floor for the enclosing result members: type path, format, item id).
- Trimming removes the last row first (rows are ranked, so least important first), then notes,
  then metadata, then PLCs, as today.
- `compileDetailsOmitted` is true only when something was cut, sanitized or removed, or the source
  was already marked omitted. A small complete report gives `false`.

**Host validator:** same caps (per field, total text, messages, 48,000 serialized); `owner` ∈
{null, `target`, `other`}; counts null or ≥ 0, and both null or both set. Malformed evidence stays
`protocol_error` without echoing it.

**Tests:**

- `OutcomeKeepsDescriptionsPathsAndObjects` (issue scenario: `Expression expected.` row present);
- `OutcomeRemovesStagingAndLocalPaths` (rewritten `pw`/`SecretNode` test: project text kept,
  `tia-mcp-` and drive/UNC paths removed, omitted true);
- `OutcomeOmittedFalseWhenComplete`;
- `OutcomeTrimsLowestRankedRowsFirst`;
- `OutcomeStaysUnderSerializedBoundWithEscapeHeavyText` (update the existing escape-heavy and
  near-limit tests to the new bound);
- validator: accepts the new maximum shape; rejects an unknown owner, a negative count, one count
  without the other, a field over 1,024 and a document over 48,000.

Run: task tests `CompileReportProjectionTests`, `BlockImportOutcomeInfoTests` and the validator
test class. Expected: fail first, then pass.
Commit: `fix: keep compile diagnostics in import outcomes`.

### Task 6 — host round trip, budget fit and tool description

**Files:** `TiaMcpServer.FakeWorker/Block/BlockScenarios.cs` (or the PLC write scenario that
returns an import outcome), `TiaMcpServer/Plc/PlcWriteTools.cs` (description), host tests in
`TiaMcpServer.Tests/Worker/OpennessWorkerClientIntegrationTests.cs` and the PLC write budget tests.

- FakeWorker scenario: a succeeded `update_block_logic` whose outcome has one target `Error` row
  with `object` and counts, plus one `other` row.
- Description: replace "inspect result.importOutcome.compileStage and compileReport" with wording
  that rows carry `owner` (`target`/`other`) and `object`, and that `targetErrorCount`/
  `otherErrorCount` tell the caller whether its own object failed. Keep the rest unchanged.

**Tests:**

- integration: the scenario's members reach `result.importOutcome` unchanged in text and
  structured content (one serialization);
- budget: a 48,000-character outcome in a succeeded type result with the longest admissible type
  path fits the default 60,000 item budget with `omission:null`; the same outcome on a failed
  item with a maximal `engineeringError` follows the existing `OmitOutcome` path;
- tool-description pin test updated, if one exists.

Run: build, then task tests `OpennessWorkerClientIntegrationTests` and the budget test class.
Expected: fail first, then pass.
Commit: `test: cover attributed compile diagnostics end to end`.

### Task 7 — documentation (after the live gate)

**Files:** new `docs/adr/0030-import-compile-diagnostics-owner-and-exposure.md` (+ row in
`docs/adr/README.md`); `docs/SupportedOperations/IMPORT_EXPORT_OPTIONS_SUMMARY.md` (lines 65–70
and the outcome table: `compileReport`, `compileDetailsOmitted`, new `owner`/`object`/counts rows);
`docs/SupportedOperations/PLC_OPERATIONS_SUMMARY.md` (compile report limits near line 85);
`docs/ARCHITECTURE.md` (compile report / outcome paragraph); `AGENTS.md` (the type-import sentence
on `compileStage`/`compileReport`: one clause on owner attribution); `docs/IMPROVEMENT_LOG.md`;
live report `docs/superpowers/acceptance/reports/2026-12-1x-import-compile-diagnostics-live.md`
linked from `docs/superpowers/README.md`.

- ADR-0030: import outcomes expose compiler text at `compile_check` parity (supersedes the
  wave-2 I2 description-redaction rule in ADR-0001, as ADR-0029 narrowed the exception rule);
  structural owner rule (D6); `object` (D10); fixed bound and the probe-measured sizes (D11);
  untagged fallback (D12). Do not edit ADR-0001 beyond what `docs/adr/README.md` allows.
- IMPROVEMENT_LOG follow-ups: unprobed label shapes (localized UI, software units, F-blocks under
  safety nodes, multi-PLC); a truncated walk can lose target rows (counts null) — target-priority
  traversal if it shows up in practice.
- Never link plans/evidence from outside `docs/superpowers/`.

Run: `python -I scripts/verify-docs.py --archive-tag docs-archive-2026-10-30`. Expected: 0 errors.
Task test command: `rg -n "Compiler descriptions in the import outcome remain sanitized" docs` →
no match.
Commit: `docs: describe attributed compile diagnostics`.

## Out of scope

Compile scopes (D1); `sharedCompilations` (stays `compile_check`, untagged); passing the effective
item budget to the worker (D11); target-priority traversal on truncation; #238 alias follow-ups.
