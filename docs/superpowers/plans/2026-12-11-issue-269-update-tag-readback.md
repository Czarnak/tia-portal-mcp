# Issue #269: update_tag property read-back

Branch `feat/update-tag-readback-269`, base `main` @ `6b90a98e`.

## Goal

A completed `update_tag` reports what Portal actually kept. The worker reads the tag's six
properties before and after its setters, in the same call, and the host reports the differences
from the request as a new observational verification check `tagState`. This makes silent Portal
side effects visible, for example `externalAccessible` becoming `true` when only
`externalWritable` was requested.

## Decisions (owner, 2026-12-11)

| #   | Decision                                                                                                                                                                                                                                                                                                                |
| --- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| D1  | Observational only. Differences never change item status, `verification.success` or root success, the same rule as the content read-back diff.                                                                                                                                                                          |
| D2  | Scope is `update_tag` only. The tag-state type is reusable; other operations adopt it later with their own live evidence.                                                                                                                                                                                               |
| D3  | Success path only. A failed `update_tag` keeps no verification entry. Failure-path read-back becomes an `IMPROVEMENT_LOG` follow-up.                                                                                                                                                                                    |
| D4  | New check value `tagState` replaces `trusted` for a completed, non-superseded `update_tag`. The plc_write contract goes from `3.0` to `3.1`.                                                                                                                                                                            |
| D5  | Data type and logical address compare case-insensitively. Names compare ordinally, as the existing rename postcondition does. The observed spelling is always reported.                                                                                                                                                 |
| D6  | A failed read-back never fails the item. If the after-read throws a recoverable exception once the setters completed, the item still succeeds and the call records success; the verification entry stays `trusted` and says the tag could not be read back. Non-recoverable exceptions and Portal loss still propagate. |

## Cost budget

- No new worker request, export, table listing or `plc_read`. The read-back costs 12 property
  gets on the `PlcTag` the worker already holds: 6 before the first setter and 6 after the last.
- Host work per `update_tag` item: one typed decode of two small objects that are already in the
  item result, plus a comparison of six fields. No host work for other operations.
- The live task measures the added time with `scripts/timing/measure_write_timing.py`. The report
  states the measured per-item delta. There is no pass/fail threshold, but a delta above 50 ms per
  item is raised with the owner before the docs task.

## Data flow

```text
worker UpdateTag: resolve -> before = read(tag) -> [rename + postcondition] -> setters
                  -> observed = read(tag), or ReadBackError on a recoverable read failure
                  -> TagMutationResultInfo { ..., Before, Observed | ReadBackError }
host DecodeWrite: update_tag payload carries Before and exactly one of Observed / ReadBackError,
                  else protocol_error
host VerifyAsync: shared TrustedWriteVerifier -> for each "trusted" entry of an update_tag item:
                  Observed present -> PlcTagStateComparison
                                   -> "tagState" entry { success: true, differences: [...] }
                  ReadBackError    -> stays "trusted", success: true, message names the error
```

Superseded `update_tag` items stay `superseded`. Failed items stay without a verification entry
(D3). `HasReadBack` is not changed. It keeps meaning "a failed item is still read back", so the
superseded message for a failed later `update_tag` correctly says that its state is not verified.

## Global constraints (copied into every task)

- Follow `AGENTS.md`: build with `-m:1`, use `WindowsPath` for engineering paths, never absorb
  `NonRecoverableException`, keep typed worker payloads (`WorkerJson.SerializePayload` /
  `CanonicalJson.DeserializeWorkerPayload`), and register every new `WhenWritingNull` member in
  `ConditionalMemberRegisterTests` with a description.
- No new native-behavior guard (ADR-0012, ADR-0021). Data type versus address width stays Portal's call.
- No method bodies were planned. Implementers write the code. Name tests by behavior.
- Commit after each task once build and focused tests pass. Use one-line conventional messages
  with no body. Never push.
- Run `dotnet csharpier format .` before each commit.
- Do not run the full suite inside a task. The orchestrator runs it after Task 4.
- Never write TIA project names or paths into repository files or commits.
- Docs are edited only in Task 6. Live evidence goes only to the acceptance report (Task 5).

## After the tasks (orchestrator and maintainer gates)

- After Task 4, the orchestrator runs
  `dotnet build TiaMcpServer.slnx -m:1 /p:UseTiaPortalReferenceStubs=true` and
  `dotnet test TiaMcpServer.Tests --filter "Category!=Packaging"`. Expected: both succeed.
- Task 5 is live and needs the owner's explicit authorization, a disposable project and a rebuilt
  local server. The installed plugin binary does not reflect local rebuilds.
- Task 6 starts only after the Task 5 report exists and the owner has accepted it.
- Before the PR merges, prune `docs/superpowers/` (`docs: prune working files`).

---

### Task 1: Tag-state contract types

**Files**

- Create `TiaMcpServer.Contracts/Plc/PlcTagStateInfo.cs`.
- Modify `TiaMcpServer.Contracts/Plc/TagMutationResultInfo.cs`.
- Modify `TiaMcpServer.Tests/Json/ConditionalMemberRegisterTests.cs`.

**Interfaces**

- Produces `public class PlcTagStateInfo` with these required members: `string Name`,
  `string DataTypeName`, `string LogicalAddress`, `bool ExternalAccessible`,
  `bool ExternalVisible`, `bool ExternalWritable`. `LogicalAddress` is `""` when the tag has none.
- Produces `TagMutationResultInfo.Before` and `TagMutationResultInfo.Observed`, both of type
  `PlcTagStateInfo?`. Both carry `[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]`.
  Their register descriptions say they are present only for `update_tag`.
- Produces `TagMutationResultInfo.ReadBackError` of type `string?`, `WhenWritingNull`, registered
  with a description: present only for an `update_tag` whose setters completed but whose after-read
  failed (D6); `Observed` is then null.

**Tests**

- `ConditionalMemberRegisterTests` lists all three new members. The register test fails if any is
  missing.
- Round trip: a `TagMutationResultInfo` with both states serializes via
  `WorkerJson.SerializePayload` and deserializes via `CanonicalJson.DeserializeWorkerPayload` to
  equal values. When the states are null, they are omitted, not written as `null`.

**Task test command**

Run: `dotnet test TiaMcpServer.Tests --filter "FullyQualifiedName~ConditionalMemberRegister|FullyQualifiedName~TagMutationResult"`
Expected: all pass.

### Task 2: Worker reads the tag before and after

**Files**

- Modify `TiaMcpServer.OpennessWorker/Openness/Plc/TagMutationService.cs`. Change only
  `UpdateTag` and add one private reader.
- Modify `TiaMcpServer.Tests/Worker/PlcWriteServicesSourceContractTests.cs` only if it pins
  `UpdateTag` source. Use `SourcePins`.

**Interfaces**

- Consumes `PlcTagStateInfo` from Task 1.
- Produces `private static PlcTagStateInfo ReadTagState(PlcTag tag)`. It reads `Name`,
  `DataTypeName`, `LogicalAddress` (null becomes `""`) and the three external flags. It performs
  no setter, create, delete or other native mutating call.
- `UpdateTag` reads `before` after `Capture` and before `MarkPossible`. A failing read is
  therefore a clean pre-mutation failure. It reads `observed` after the last setter, sets both on
  the returned `TagMutationResultInfo`, and changes nothing else. The rename postcondition and
  its message stay unchanged.
- The `observed` read must not fail a completed update (D6). Catch only exceptions for which
  `OpennessExceptions.IsRecoverable` is true: return the normal success result with `Before` set,
  `Observed` null and `ReadBackError` set to the exception type and message (sanitized as other
  worker messages are). Non-recoverable exceptions propagate untouched, so Portal-loss
  classification keeps precedence. Exceptions from the setters themselves are not caught; they
  fail the item exactly as today. Other tag and constant operations keep all three members null
  (D2).

**Tests** (only if the reference stubs allow constructing a `PlcTag`; otherwise state that in
the commit and rely on Tasks 4 and 5)

- `UpdateTag_ReportsBeforeAndObservedState`.
- `UpdateTag_ObservedReflectsValueKeptByPortal`: the stub setter for one flag also flips another,
  and `Observed` shows both.
- `CreateTag_LeavesTagStateNull`.
- `UpdateTag_RecoverableAfterReadFailure_SucceedsWithReadBackError`.
- `UpdateTag_NonRecoverableAfterReadFailure_Propagates`.
- `UpdateTag_SetterFailure_StillFailsItem`.

**Task test command**

Run: `dotnet build TiaMcpServer.slnx -m:1 /p:UseTiaPortalReferenceStubs=true` then
`dotnet test TiaMcpServer.Tests --filter "FullyQualifiedName~TagMutation|FullyQualifiedName~PlcWriteServicesSourceContract"`
Expected: build succeeds with no new warnings, and the tests pass.

### Task 3: Host comparison and `tagState` verification

**Files**

- Create `TiaMcpServer/Plc/PlcTagStateComparison.cs`.
- Modify `TiaMcpServer/Plc/PlcWriteModels.cs`, `TiaMcpServer/Plc/PlcVerificationPolicy.cs`,
  `TiaMcpServer/Plc/PlcPayloadContract.cs` and `TiaMcpServer/Plc/PlcContractVersion.cs`.
- Modify `TiaMcpServer.Tests/TiaMcpServer.Tests.csproj`: link `PlcTagStateComparison.cs` next to
  the other `Host\Plc` links.
- Create `TiaMcpServer.Tests/Plc/PlcTagStateComparisonTests.cs`.
- Modify the tests that pin the plc_write contract `"3.0"`: `PlcGuardedWriteMcpTests`,
  `PlcWriteBudgetTests`, `ToolOutputContractConformanceTests` and
  `WritePreviewOperationMatrixTests`. Change only plc_write pins; HMI, VCI and project-tree pins
  stay.

**Interfaces**

- Produces `public sealed record PlcTagStateDifference(string Property, string Kind, string? Requested, string Before, string Observed)`.
  - `Property` is the request field name: `newName`, `dataType`, `logicalAddress`,
    `externalAccessible`, `externalVisible` or `externalWritable`.
  - `Kind` is `"mismatch"` (requested, observed differs) or `"unrequestedChange"` (not requested,
    before differs from observed).
  - Bools are rendered `"true"`/`"false"`.
- Produces `internal static class PlcTagStateComparison` with
  `static IReadOnlyList<PlcTagStateDifference> Compare(PlcOperationRequest request, PlcTagStateInfo before, PlcTagStateInfo observed)`.
  - Differences follow the fixed property order above.
  - A field counts as requested when it is set on the request: a non-blank `NewName` or
    `DataType`, a non-null `LogicalAddress`, or a flag with `HasValue`.
  - Equality is ordinal for the name and `OrdinalIgnoreCase` for data type and address (D5).
    Flags compare by value.
- Produces `PlcOperationVerification.TagStateDifferences` of type
  `IReadOnlyList<PlcTagStateDifference>?`. It is `WhenWritingNull`, has a `[Description]`, is
  registered in `ConditionalMemberRegisterTests`, and is present only on `tagState` entries.
- Produces `const string TagState = "tagState"` beside the PLC check names. Do not add it to the
  shared `WriteVerificationChecks`.
- `PlcWriteContractVersion.Current` becomes `"3.1"`. Update its doc comment and the check list in
  the `PlcOperationVerification` doc comment.
- `PlcPayloadContract.DecodeWrite`: an `update_tag` payload must carry `Before` and exactly one of
  `Observed` / `ReadBackError`; otherwise it throws `JsonException`, so it becomes
  `protocol_error` and is never echoed. Other tag operations must carry none of the three.
- `PlcVerificationPolicy.VerifyAsync`: after the shared verifier, for each `trusted` entry whose
  item is `update_tag`:
  - With `Observed`: replace it with a `tagState` entry. `Success: true`, `Expected`/`Actual`
    null, `TagStateDifferences` from `Compare`, and `Message`
    `"Operation '<id>': the tag was read back after the update; <n> difference(s) from the request."`.
  - With `ReadBackError` (D6): keep `trusted`, `Success: true`, and replace the message with
    `"Operation '<id>': the Openness call completed without rejection; the tag could not be read back (<error>). Inspect it with plc_read."`.
    Item status, `verification.success` and root success are unaffected.
  - Decode `before`/`observed`/`readBackError` from that item's result element in `batch`.
  - `superseded` and `contentHash` entries are untouched, and `HasReadBack` is unchanged.

**Tests**

- `PlcTagStateComparisonTests`:
  - `NoDifferences_WhenEverythingRequestedWasKept`.
  - `UnrequestedFlagChange_IsReported`, the #269 case: `externalWritable` requested and
    `externalAccessible` flipped false→true.
  - `RequestedFlagNotKept_IsMismatch`.
  - `DataTypeCaseOnly_IsNotAMismatch`.
  - `AddressCaseOnly_IsNotAMismatch`.
  - `EmptyLogicalAddressRequest_IsRequested`.
  - `RenameIsComparedOrdinally`.
  - `UnrequestedFieldsUnchanged_ProduceNothing`.
  - `DifferencesFollowFixedPropertyOrder`.
- Verifier and decode tests, extending `PlcWriteVerifierTests` and `PlcPayloadContract` decode
  tests:
  - `UpdateTag_CompletedItem_GetsTagStateCheck`.
  - `UpdateTag_Superseded_StaysSuperseded`.
  - `UpdateTag_Failed_HasNoVerificationEntry`.
  - `TagStateDifferences_NeverChangeVerificationSuccess`.
  - `OtherNonContentOperations_StayTrusted`.
  - `UpdateTagPayloadWithoutState_IsProtocolError`.
  - `UpdateTagPayloadWithBothObservedAndReadBackError_IsProtocolError`.
  - `OtherTagOperationPayloadWithState_IsProtocolError`.
  - `UpdateTag_ReadBackError_StaysTrustedAndSucceeds`: item `succeeded`, entry `trusted` with
    the error in its message, `verification.success: true`, root success unchanged.
- `PlcWriteBudgetTests`: `TagStateDifferences_CountTowardVerificationSize`. A budget that omits
  verification checks omits them whole; there is no partial difference list.

**Task test command**

Run: `dotnet test TiaMcpServer.Tests --filter "FullyQualifiedName~PlcTagStateComparison|FullyQualifiedName~PlcWriteVerifier|FullyQualifiedName~PlcPayloadContract|FullyQualifiedName~PlcWriteBudget|FullyQualifiedName~ConditionalMemberRegister|FullyQualifiedName~ToolOutputContractConformance|FullyQualifiedName~PlcGuardedWriteMcp|FullyQualifiedName~WritePreviewOperationMatrix"`
Expected: all pass.

### Task 4: FakeWorker round trip

**Files**

- Modify `TiaMcpServer.FakeWorker/Plc/PlcWriteRoundtripScenario.cs`, the `update_tag` case.
- Modify the IPC test that drives that scenario. Locate it with jCodemunch
  `find_references PlcWriteRoundtripScenario`.

**Interfaces**

- The scripted `update_tag` emits `Before`/`Observed`. When `externalWritable: true` is requested
  on a tag whose `externalAccessible` is false, the scenario sets `externalAccessible` true in
  `Observed`, mirroring the #269 observation.

**Tests**

- `PlcWrite_UpdateTag_ReportsUnrequestedChangeEndToEnd`: one `plc_write` call through the real
  host and the FakeWorker returns item `succeeded`, a `tagState` entry with one
  `unrequestedChange` on `externalAccessible`, `verification.success: true`, and contract `3.1`.
- `PlcWrite_UpdateTag_ReadBackErrorStillSucceedsEndToEnd`: a scripted `update_tag` that returns
  `ReadBackError` yields item `succeeded`, a `trusted` entry naming the error, and root success.

**Task test command**

Run: `dotnet test TiaMcpServer.Tests --filter "FullyQualifiedName~PlcWriteRoundtrip|FullyQualifiedName~PlcGuardedWriteMcp"`
Expected: all pass.

### Task 5: Live acceptance (owner-authorized)

**Files**

- Create `docs/superpowers/acceptance/reports/2026-12-XX-issue-269-update-tag-readback-live-verification.md`.
- Raw Openness call/response files, if any, go in `docs/superpowers/acceptance/reports/inputs/`
  and are listed in its `README.md`.

**Steps** (disposable project, read-write mode, a locally rebuilt server, project names never written)

1. Reproduce #269. Create a tag on a byte address with all three flags false, then run the
   issue's `update_tag` (rename, `Word`, `externalWritable: true`).
   Expected: `tagState` entry, item `succeeded`, a difference `externalAccessible` of kind
   `unrequestedChange` false→true, and no `mismatch`. `plc_read` `list_tag_tables` agrees with
   `Observed` on all six properties.
2. Case normalization: `update_tag` with `dataType: "word"` and a lower-case address.
   Expected: no `mismatch`. Record the observed spelling as Portal returned it.
3. Controls: a no-op-flag update (requesting the current value) reports no difference. A
   superseded `update_tag` stays `superseded`. A colliding rename still fails
   `postcondition_failed` with no verification entry.
4. Timing: run `scripts/timing/measure_write_timing.py` on a single-item `update_tag` workload,
   20 runs, on `main` @ `6b90a98e` and on this branch.
   Expected: report median and p90 per item and the delta.
5. Restore the inventory, and record what was restored and how it was checked.

**Task test command**

Run: `python -I scripts/verify-docs.py --archive-tag docs-archive-2026-10-30`
Expected: no errors.

### Task 6: Documentation (after the Task 5 report is accepted)

**Files**

- Modify `docs/SupportedOperations/PLC_OPERATIONS_SUMMARY.md`:
  - Update the verification section: write contract `3.1`, the `tagState` check, D1/D3/D5, and
    "reads back only content" becomes content plus `update_tag` properties.
  - Update the `update_tag` collision paragraph.
  - Link the Task 5 report.
- Modify `docs/ARCHITECTURE.md`, only where it names plc_write contract `3.0` or the PLC check list.
- Modify `docs/IMPROVEMENT_LOG.md`: add follow-up entries for read-back on failed `update_tag`
  (D3, the partial-update-without-rollback risk) and adoption by `create_tag` and user constants (D2).
- Modify `docs/superpowers/acceptance/reports/README.md` (or the current index): add one row for the report.
- No ADR is needed. No recorded decision is reversed: ADR-0023 keeps the read-back policy
  independent of planning, and the 3.0 "content only" rule lives in the operations summary. Re-check
  this before editing, and stop and ask if an ADR states otherwise.

**Task test command**

Run: `python -I scripts/verify-docs.py --archive-tag docs-archive-2026-10-30`, then
`git grep -n "3\.0" -- docs/SupportedOperations/PLC_OPERATIONS_SUMMARY.md`.
Expected: verify-docs passes, and the only remaining `3.0` mentions are historical (contract 1.0
to 3.0 notes) or refer to `plc_read`.
