# PLC compile evidence: type-update success and attributed diagnostics (#261, #268)

Status: approved 2026-12-09. Three PRs, one fix each: A0, A (#261), B (#268).

## Problem

Content writes compile after import, but the compile result is used without knowing which
object owns each message.

- **#261.** `PlcTypePostconditionVerifier` compiles the whole PLC after `update_type_content`
  and, on any error, skips re-export and fails `postcondition_failed` with fixed text. An
  unrelated broken block therefore fails a type update that was applied (the issue's re-read
  hash equals the submitted document) and skips the rest of the call. `DiagnosticMessage` is
  dropped.
- **#268.** `BlockImportOutcomeProjection.CopyReport` replaces every compiler description and
  path with fixed text, so `compileDetailsOmitted` is always true and a caller cannot tell its
  own error from a pre-existing one. `compile_check` and `plc_write.sharedCompilations` return
  the same messages unredacted, so the redaction is already inconsistent.

## Decisions (taken 2026-12-09)

| #   | Decision                                                                                                                                                                                                                                                                                                                |
| --- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| D1  | Keep today's compile scopes: source block imports and type updates compile the selected PLC; XML block imports compile the block. Document the split and its consequence (XML imports do not report broken dependents). No timing change.                                                                               |
| D2  | Import-outcome compile reports carry the same detail as `compile_check`: real descriptions and project paths. Still removed: staging/temporary external-source names, local file-system paths, native exception text. A new ADR supersedes the wave-2 I2 redaction rule.                                                |
| D3  | `update_type_content` carries the same typed `importOutcome` (`BlockImportOutcomeInfo`) as block imports, on success and on failure.                                                                                                                                                                                    |
| D4  | Two PRs: A (#261) then B (#268). Spec first, live probes after approval.                                                                                                                                                                                                                                                |
| D5  | (Probes, 2026-12-09) The PR A final read uses the import format. A source read succeeds on an inconsistent type, so it does not prove the type compiled; only the XML read requires a compile.                                                                                                                          |
| D6  | (Probes) PR B owner matching is structural: PLC root, any category node (UI-language text, never matched), the target's exact user-group chain, then an object node labelled `<name> (`. The object node itself and its subtree are target-owned. A null or empty `Path` is valid.                                      |
| D7  | (Probes) PR B outcome rows: drop container rows (empty description). Order: target errors/warnings, other errors/warnings, target information, rest. Bound by the effective item budget, replacing the fixed 20-row/1,024-character caps.                                                                               |
| D8  | A native import/generation rejection in any content import (block or type) uses the shared Siemens classification (`engineering_rejected`/`worker_operation_failed`) and carries `engineeringError` alongside the typed `importOutcome`. It is delivered as PR A0, before PR A, so types never lose `engineeringError`. |
| D9  | (Planning correction) The PR A success path is hash export, compile, final-read export: the same number of exports as today, not one fewer. The worker export text is still discarded.                                                                                                                                  |

## Constraints

- No extra Portal calls and no new host processing beyond linear validation of bounded fields.
- A fresh export after a native import failure must never turn that failure into success
  (`IMPROVEMENT_LOG.md`, plc_write native-rejection follow-ups).
- #238 invariant: the shared compile scope is never broader than the per-operation source scope.
- New conditional members are registered in `ConditionalMemberRegisterTests`; budgets read the
  effective `MaxItemChars`/`MaxDocumentChars`.

## PR A0 — native rejections in content imports carry `engineeringError` (D8)

- `BlockImportCoordinator.RunOutcome`: when the target invocation (native import or generation)
  fails with a recoverable `EngineeringException`, classify it with
  `WorkerExecution.Classify(ex, mutates: true)` and attach `WorkerExecution.Describe(ex)`. The
  public message stays the fixed sanitized summary, and the typed outcome is unchanged. Observation
  failures and pre-target refusals are unchanged.
- Preserve `EngineeringError` wherever the block path rebuilds a `WorkerOperationException` or
  response (the coordinator re-wrap and `BlockUpdateOutcomeDecorator`). The `WorkerExecution`
  portal-loss re-check keeps `BlockImportOutcome`, so `portal_lost` still wins with its outcome.
- The host already forwards `engineeringError` (`WriteRun.WithEngineeringError`), so no host
  code changes. The tool description and the docs change, and ADR-0029 records the exposure
  decision (it narrows the wave-2 rule against echoing Siemens exceptions).

## PR A — #261: type update success is independent of compilation

**Worker** (`PlcTypeImporter`, `PlcTypePostconditionVerifier`)

- After a returned native import/generation, keep the whole-PLC compile (D1) as an observation
  via the existing `CompileChecker.CompileObserved` → `BlockCompileObservation`.
- Always attempt the final read (in the import format, D5): a worker re-export of the type, which also yields
  `TargetPresent`. Success = import completed ∧ final read succeeded ∧ target present, the
  `BlockPostconditionVerifier.VerifyImport` rule. Compile stage `failed` or `unavailable` no
  longer fails the item.
- Import completed but re-export refused (for example, the type itself is inconsistent):
  `postcondition_failed` carrying the typed outcome, so the compile report shows why.
- Catches in the verifier filter with `OpennessExceptions.IsRecoverable`. `NonRecoverableException`
  escapes to `portal_lost`. No raw `exception.Message` is echoed (closes the type half of the
  IMPROVEMENT_LOG Portal-loss follow-up).
- Remove the discarded export text: the host read-back remains the content authority.

**Contract and host**

- The worker carries the type outcome on the existing envelope member
  (`WorkerResponse.BlockImportOutcome`), which is already registered as conditional. The worker
  payload `PlcTypeImportResultInfo` is unchanged. The host projects a new public record
  `PlcTypeImportResult` (today's members plus `importOutcome`), mirroring `PlcBlockImportResult`.
  The type failure path already projects `failure.blockImportOutcome`. Reuse
  `BlockImportOutcomeProjection`, `BlockImportOutcomeValidator` and the existing stage matrix;
  no new enum value is needed.
- The type route runs through `BlockImportCoordinator` via one new direct entry point (no
  block-bundle staging). Its observation catch rethrows non-recoverable failures, so a Portal loss
  during the final read becomes `portal_lost`. This also closes the block half of that follow-up,
  because the catch is shared.
- A new worker capability string (pattern: `typed-block-import-outcome-v1`) gates the type
  outcome. An old worker without it is refused by the existing handshake.
- `PlcVerificationPolicy` read-back and hash are unchanged. A completed type item now reaches
  them instead of failing before them.
- `update_type_content` is not added to `sharedCompilations` (out of scope; D1).

**Timing** (D9): the same compile and the same number of exports as today. Net equal.

**Tests**: worker unit seams for the evidence matrix (compile failed + export ok → success;
compile ok + export refused → `postcondition_failed` with outcome; non-recoverable → escapes);
host decode/validator probes for a type outcome; conditional-member register; FakeWorker scenario
mirroring the issue (later item no longer skipped).

## PR B — #268: owner-attributed, unredacted compile diagnostics

**Owner attribution, worker only**

- `CompileReportProjection.Flatten` already walks the message tree depth-first. Carry the
  ancestor label chain through the walk and tag each row `owner: "target" | "other"`: `target`
  for the object node that denotes the imported block or type and its subtree, matched per D6.
  The group chain and name are computed once from the resolved target. Blocks and types are told
  apart by label suffix (`(FCn)`/`(FBn)`/`(DBn)`… vs `(UDT)`). `compile_check` rows stay untagged
  (null, conditional member).
- Outcome rows follow D7: no container rows, ranked, bounded by the effective item budget.
- `PlcCompileInfo` gains `targetErrorCount`/`otherErrorCount` (conditional), summed from
  tagged rows during the same walk.
- `BlockCompileObservation` stage semantics do not change: `failed` still means the compile
  reported errors; owner counts let the caller judge.
- Cost: one label stack per walk, O(nodes), no extra Portal reads.

**Redaction (D2)**

- `CopyReport` copies descriptions and paths, using the `compile_check` limits for
  per-field and total length.
- A single path sanitizer, shared with `compile_check`, removes staging/temp external-source
  node names (`tia-mcp-` prefix), drive-letter and UNC paths. Native exception text stays
  fixed. `compileDetailsOmitted` becomes true only when something was actually cut or removed.
- `BlockImportOutcomeValidator` caps rise in step with the worker caps. The 12,000-character
  outcome bound is revisited against the effective item budget (the result is a probe-measured
  bound, recorded in the ADR).
- `CompileReportProjectionTests` fixtures (`pw`, `SecretNode`) are rewritten to the new rule:
  project-relative text is kept; staging and local paths are removed.

**Docs**: new ADR-0029 (diagnostic exposure policy, supersedes I2 line 25; scope split per D1);
`IMPORT_EXPORT_OPTIONS_SUMMARY.md` (lines 62-70), `PLC_OPERATIONS_SUMMARY.md`,
`ARCHITECTURE.md` (type verifier paragraph), AGENTS.md failure-categories paragraph.

## Live probes (run 2026-12-09; results: `docs/superpowers/evidence/2026-12-09-plc-compile-evidence/probe-report.md`)

Still open (not probed): a non-English UI (are the label suffixes localized?); a
password-protected safety program; a multi-PLC unqualified selector; a type change breaking a
dependent block's interface.

Code check (resolved): both source routes remove the temporary external source before compiling.
`ExternalSourceScope.Dispose()` runs in the `finally` of `BlockImporter.ImportSource` (before the
separate `ObservePostconditions` step) and of `PlcTypeImporter.ImportSource` (before
`BuildEvidence`). If removal fails, a cleanup warning is already reported. External sources are
not compiled objects and never appeared in the probed trees, so the PR B path sanitizer remains
defence-in-depth only.

| Probe                                                                                                                       | Decides                                                                               |
| --------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------- |
| P1 Path labels per tree level for: block in a nested user group, UDT, source-generated FB/DB, PLC with unqualified selector | Target-label matching rule in PR B; whether temp-source names appear                  |
| P2 Whole-PLC compile with an unrelated broken FC, then type export (XML and source)                                         | Confirms PR A success path (issue evidence suggests export succeeds)                  |
| P3 Source-generated UDT export with no compile                                                                              | Whether a compile is strictly needed on the source route (informational; D1 keeps it) |
| P4 Representative real report size for one broken block                                                                     | Outcome size bound in PR B                                                            |

Raw Openness call/response files that support the ADR go to
`docs/superpowers/acceptance/reports/inputs/` as usual.

## Out of scope

Changing compile scopes; generalising `sharedCompilations` to XML/type items; #238 alias
follow-ups; library-type content paths.
