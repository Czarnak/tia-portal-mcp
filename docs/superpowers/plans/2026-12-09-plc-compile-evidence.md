# Plan: PLC compile evidence — PR A0 and PR A (#261)

Spec: `docs/superpowers/specs/2026-12-09-plc-compile-evidence-design.md` (D1–D9). PR B (#268)
gets its own plan after PR A.

## Gates (apply to every task)

- **Branches.** A0: `fix/content-import-engineering-error`, branched from `main`, with no
  transient docs. A (#261): `fix/plc-compile-evidence-261-268`, which holds the spec, the probe
  report and this plan, rebased onto A0 once A0's code is done. Never push without approval.
- **Per task.** Write a failing test, observe it fail, implement the smallest change, then run the
  task test command and observe it pass. Run `dotnet csharpier format` on the changed files, then
  commit with one-line `<type>: <description>` (no body, no trailers).
- **Commands** (PowerShell):
  - Build: `dotnet build TiaMcpServer.slnx -m:1 /p:UseTiaPortalReferenceStubs=true`
  - Task tests: `dotnet test TiaMcpServer.Tests --no-build --filter "FullyQualifiedName~<Class>"`
  - Suite at the end of each PR: `dotnet test TiaMcpServer.Tests --filter "Category!=Packaging"`
  - Docs: `python -I scripts/verify-docs.py --archive-tag docs-archive-2026-10-30`
- **Seams.** The test project links worker sources (coordinator, importers, verifiers,
  decorator, `WorkerExecution`). Siemens exceptions are abstract stubs, so tests subclass them.
- **Docs after live acceptance.** Documentation tasks run after the live gate of their PR.

---

## PR A0 — native rejections in content imports carry `engineeringError` (D8)

### Task 1 — coordinator classifies native target failures

Files: `TiaMcpServer.OpennessWorker/Openness/Block/BlockImportCoordinator.cs`; tests in
`TiaMcpServer.Tests/Block/BlockImportCoordinatorTests.cs`.

- `RunOutcome` records whether `primaryFailure` came from `invokeTarget` (a native-boundary
  failure) or from observation. Only a target failure is classified.
- Target failure `EngineeringException` → `WorkerOperationException(category:
WorkerExecution.Classify(ex, mutates: true), message: sanitized summary (unchanged), warnings,
outcome, engineeringError: WorkerExecution.Describe(ex))`.
- A target failure that is already a `WorkerOperationException` keeps its own `EngineeringError`
  when re-wrapped. Today the re-wrap at the `workerFailure` branch drops it.
- Tests:
  - `EngineeringTargetInvocationException` thrown by the target → `engineering_rejected`,
    `EngineeringError.Type` and `.Message` present, outcome `importStage` as today, message
    unchanged;
  - plain `EngineeringException` → `worker_operation_failed` with `engineeringError`;
  - observation-only failure → no `engineeringError`;
  - re-wrapped worker failure keeps `EngineeringError`;
  - `NonRecoverableException` from the target still escapes unchanged.

Run: task tests `BlockImportCoordinatorTests`. Expected: new tests fail first, then all pass.
Commit: `fix: classify native block import rejections`.

### Task 2 — dispatch keeps the evidence end to end

Files: `Openness/Block/BlockUpdateOutcomeDecorator.cs`, `Worker/WorkerExecution.cs`; tests in
the decorator tests (or `BlockImportCoordinatorTests`) and `WorkerExecution` tests.

- `Decorate(WorkerOperationException, …)` copies `EngineeringError`. `Decorate(WorkerResponse, …)`
  already keeps it; a test pins that.
- In the `WorkerExecution` portal-loss branch for wrapped failures, also copy
  `ex.BlockImportOutcome`, so `portal_lost` wins with the outcome attached.
- Tests: decorator preserves `EngineeringError`; a disposal observed during execution gives
  `portal_lost` with `BlockImportOutcome` and no `engineeringError`.

Run: task tests for those classes. Commit: `fix: keep engineering error on block import failures`.

### Task 3 — host round trip and description

Files: `TiaMcpServer.FakeWorker` (the `plcWriteImportRejected` scenario returns
`engineeringError`), `TiaMcpServer/Plc/PlcWriteTools.cs` (description: a native rejection
carries `failure.engineeringError` with `importOutcome`); host tests in
`TiaMcpServer.Tests/Plc` (direct-apply or write-domain tests).

- Test: a failed `update_block_logic` item exposes `failure.category` (as scripted),
  `failure.engineeringError` and `failure.blockImportOutcome`; budget omission still applies
  (`GuardedWriteResponseBudget`).

Commit: `test: cover engineering error on block import items`.

### Task 4 — live gate A0 (needs the owner's authorization)

On the authorized disposable project, through a locally built server: submit an `update_block_logic`
that Portal refuses natively (for example, an XML document declaring an unknown block type), once
in XML and once in source. Record the category, `engineeringError` and `importOutcome`.
Raw responses go to `priv/` for review.

### Task 5 — A0 docs

- ADR-0029, "Content-import native rejections expose engineeringError". It narrows the wave-2
  rule: native Siemens messages may be echoed only in the bounded `engineeringError`, never in
  `error` or warnings.
- AGENTS.md (failure-categories paragraph: the block-content sentence),
  `docs/ARCHITECTURE.md` (failure categories),
  `docs/SupportedOperations/PLC_OPERATIONS_SUMMARY.md` and `IMPORT_EXPORT_OPTIONS_SUMMARY.md`
  (block-update outcome evidence), and `docs/adr/README.md` index.

Run: the docs check. Commit: `docs: record engineering error on content imports`.
Then run the full suite and open the A0 PR after approval.

---

## PR A — #261: type update success independent of compilation

Rebase `fix/plc-compile-evidence-261-268` onto A0 before Task 6.

### Task 6 — capability gate

Files: `TiaMcpServer.Contracts/Worker/WorkerProtocol.cs` (`RequiredCapabilities` +
`"typed-type-import-outcome-v1"`), `TiaMcpServer.Tests/Worker/WorkerProtocolHandshakeTests.cs`
(a new legacy mode `missing-type-import-outcome-capability` and its switch arm; extend
`ProtocolRequires*`).

Commit: `feat: require typed type-import outcome capability`.

### Task 7 — coordinator direct entry and fatal observation

File: `BlockImportCoordinator.cs`; tests in `BlockImportCoordinatorTests`.

- `internal static BlockImportResult ExecuteDirect(bool sourceApplicable,
Action<BlockImportInvocationBoundary, BlockSourceArtifactTracker> invokeTarget,
Func<bool, BlockPostconditionEvidence> observePostcondition, Func<string?>? cleanup = null)`.
  It forwards to `RunOutcome` with context `Generation` (source) or `Import` (XML).
- The observation catch and the `CreateAmbiguousBoundaryFailure` observation catch rethrow
  non-recoverable failures after cleanup (`IsRecoverableFailure`).
- Tests: `ExecuteDirect` success and failure shapes for both values of `sourceApplicable`; a
  `NonRecoverableException` thrown during observation escapes unchanged, and cleanup ran.

Commit: `fix: rethrow fatal import observation failures`.

### Task 8 — type verifier becomes observation-only

Files: `Openness/Plc/PlcTypePostconditionVerifier.cs`, `Openness/Plc/PlcTypeImporter.cs`,
`Openness/Block/BlockImportDiagnosticSanitizer.cs` (the type stale-target text registered as a
closed summary); tests in `TiaMcpServer.Tests/Worker/PlcLibraryInstanceImporterTests.cs`
(remove the `IsType` gates) or a new `TiaMcpServer.Tests/Plc/PlcTypePostconditionVerifierTests.cs`.

- Replace `BuildEvidence`/`Verify` with `static BlockPostconditionEvidence Observe(ProjectBase
project, PlcTypeAddress address, string format, bool compileAllowed, IReadOnlyList<string>?
warnings)`:
  - compile: `BlockCompileObservation.Observe(CompileChecker.CompileObserved(project, address.PlcName, null))`,
    or `Unavailable` when compilation is not allowed;
  - resolve the type: missing → `succeeded` with `TargetPresent=false`;
  - export in the import format (D5): non-empty → `succeeded`/`true`, otherwise `unavailable`;
  - recoverable catches only, and no message echo.
- `PlcTypeImporter.Import` keeps its preflight unwrapped: missing target, declared name and hash
  stay plain refusals (`MutationState None`). It then calls `ExecuteDirect(format == source, …)`:
  - the boundary replaces direct `MarkPossible`;
  - the source route passes the tracker to `ExternalSourceScope.Create`;
  - the XML staging cleanup returns a fixed warning instead of `ex.Message`.
- It returns `(PlcTypeImportResultInfo info, BlockImportResult result)`. The public payload is
  unchanged.
- Test matrix:
  - compile `failed` + export ok → success, `compileStage:"failed"` (#261);
  - compile ok + export refused → `postcondition_failed` with the outcome
    (`finalReadStage:"unavailable"`);
  - native `EngineeringTargetInvocationException` → `engineering_rejected` + `engineeringError` +
    outcome (A0 rule);
  - non-recoverable during export → escapes;
  - preflight refusals have no outcome;
  - source route `temporarySourceState` is `removed`.

Commit: `fix: judge type updates by final read, not compile`.

### Task 9 — worker dispatch

Files: `Program.PlcDispatch.cs` (`UpdateTypeContent`), `Program.cs` (the authorization-denial
decoration also covers `update_type_content`), `BlockUpdateOutcomeDecorator` (a default-format
parameter: types default to source).

- Success → `RawPayload(SerializePayload(info), result.Warnings, result.Outcome)`. Warnings move
  from stderr to the response.
- Failure → the same try/catch shape as `UpdateBlockLogic`, with `importerEntered`.
- Tests: the dispatch-level tests that exist for `UpdateBlockLogic`, mirrored for types (use the
  scripted or fake seams that exist).

Commit: `fix: return typed outcome from type updates`.

### Task 10 — host

Files: `TiaMcpServer/Worker/OpennessWorkerClient.Plc.cs` (`UpdateTypeContentAsync` →
`NormalizeBlockImportOutcome(result, normalizedFormat)`; protocol text "import outcome
evidence"), `TiaMcpServer/Plc/PlcWorkerInvoker.cs` (a format error gives `NotSent` plus a
synthesized outcome, as for blocks), `TiaMcpServer/Plc/PlcPayloadContract.cs` (type success
requires an outcome, otherwise `protocol_error`), `TiaMcpServer/Plc/PlcToolResponses.cs` (new
`PlcTypeImportResult`), `PlcWriteTools.cs` (description), and the contract comments that say
"update_block_logic".

Tests: `PlcWritePayloadContractTests` (type success carries the outcome; a type success without
one gives `protocol_error`; a type failure exposes the outcome), `PlcWriteInvokerTests` (the
format error flips to `NotSent` with an outcome), the `OpennessWorkerClientIntegrationTests` type
twin of the invalid-outcome case, and fixtures that build type results without an outcome.

Commit: `fix: project type import outcome on plc_write`.

### Task 11 — FakeWorker and issue scenario

Files: `TiaMcpServer.FakeWorker/Block/BlockScenarios.cs` (`CompletedTypeOutcome(format,
compileStage)`: plc scope, `BlockPath=null`), `Plc/PlcWriteRoundtripScenario.cs` (`UpdateType`
emits the outcome; the `notStarted` catch covers types), `FakeWorker/Program.cs` (the scenario
`plcWriteTypeCompileFailed`).

Test, mirroring #261: `update_type_content` with compile `failed` succeeds with
`importOutcome.compileStage:"failed"`, a later item in the same call runs, and verification
read-back still hashes the type.

Commit: `test: cover type update with unrelated compile errors`.

### Task 12 — live gate A (needs the owner's authorization)

Repeat the #261 reproduction on the authorized disposable project through a locally built
server:

- break an unrelated FC;
- `update_type_content` (comment-only), in XML and in source, followed by a second item;
- record the item status, `importOutcome`, the next item and a `get_type_content` re-read hash;
- also run one native type rejection (`engineeringError`).

Raw responses go to `priv/`. The report goes to `docs/superpowers/acceptance/reports/`.

### Task 13 — PR A docs

AGENTS.md (failure-categories sentences on type verification and type `Import`/`Generate`),
`docs/ARCHITECTURE.md` (the type verifier paragraph), `docs/IMPROVEMENT_LOG.md` (remove the type
half of the native-rejection follow-up and the type/coordinator part of the Portal-loss catch
follow-up), `PLC_OPERATIONS_SUMMARY.md` (type verification paragraph; independence from
compilation), `IMPORT_EXPORT_OPTIONS_SUMMARY.md` (outcome evidence covers `update_type_content`;
the new capability; the D1 scope split documented).

Run: the docs check and the full suite. Commit: `docs: describe type update outcome evidence`.
Then the final review, and a prune of the transient docs before merge.
