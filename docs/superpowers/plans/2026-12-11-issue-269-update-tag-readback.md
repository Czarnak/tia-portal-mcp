# Issue #269: update_tag property read-back

Branch `feat/update-tag-readback-269`, base `main` @ `6b90a98e`. Revised after an adversarial review.

## Goal

A completed `update_tag` reports what Portal actually kept. The worker reads the tag's six
properties before and after its setters, in the same call. The host reports differences from the
request as a new observational verification check, `tagState`. This makes silent Portal side
effects visible, for example `externalAccessible` becoming `true` when only `externalWritable`
was requested.

## Decisions (owner, 2026-12-11)

| #   | Decision                                                                                                                                                                                                                                                     |
| --- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| D1  | Observational only. Differences never change item status, `verification.success` or root success, as with the content read-back diff.                                                                                                                        |
| D2  | Scope is `update_tag` only. The tag-state type is reusable, and other operations adopt it later with their own live evidence.                                                                                                                                |
| D3  | Success path only. A failed `update_tag` keeps no verification entry. Read-back on the failure path becomes an `IMPROVEMENT_LOG` follow-up.                                                                                                                  |
| D4  | New check value `tagState` replaces `trusted` for a completed, non-superseded `update_tag`. The plc_write contract goes from `3.0` to `3.1`.                                                                                                                 |
| D5  | Names compare ordinally. Data types compare case-insensitively. Addresses compare after the repo's existing address normalization (whitespace removed, upper-cased), extracted to one shared helper.                                                         |
| D6  | A read-back problem never fails the item. A recoverable failure of either read leaves the item `succeeded` and the call successful, and the entry stays `trusted` with the error in its message. Non-recoverable exceptions and Portal loss still propagate. |
| D7  | `before`/`observed`/`readBackError` travel in the worker payload but are stripped from the client-visible item result. Verification reads the typed state from the raw payload the ledger already holds.                                                     |
| D8  | A new ADR narrows ADR-0012's "per-item read-back retired" clause for PLC `update_tag`. It is written in Task 5, after live acceptance.                                                                                                                       |

## Cost budget

- No new worker request, export, table listing or `plc_read`. The worker makes at most 12 property
  gets on the `PlcTag` it already holds; `Name` is already read today.
- The host does one extra small JSON decode per `update_tag` item (from the ledger), a six-field
  comparison, and re-emits the stripped item result. Other operations get no extra host work.
- Response size grows only by the difference entries (at most 6 short entries per item). Item
  results stay as they are today (D7).
- Task 4 measures the per-item delta. A delta above 50 ms per item is raised with the owner
  before the docs task.

## Data flow

```text
worker UpdateTag: resolve -> before = ReadTagState(tag) -> rename + postcondition -> setters
                  -> observed = ReadTagState(tag)
                  a recoverable read failure (Portal not disposed) -> that state null + ReadBackError
                  -> TagMutationResultInfo { ..., Before, Observed, ReadBackError }
host DecodeWrite: update_tag: both states, or ReadBackError with a missing state; else protocol_error
                  other tag ops: all three null, else protocol_error
                  client-visible item result = payload with the three members removed
host VerifyAsync: shared TrustedWriteVerifier -> each "trusted" update_tag entry:
                  ledger.UpdateTagState(item) -> both states -> "tagState" + differences
                                              -> otherwise   -> "trusted", message names the error
```

`superseded` entries, failed items (D3) and `HasReadBack` are unchanged.

## After the tasks (orchestrator and maintainer gates)

- After Task 3, the orchestrator runs
  `dotnet build TiaMcpServer.slnx -m:1 /p:UseTiaPortalReferenceStubs=true` and
  `dotnet test TiaMcpServer.Tests --filter "Category!=Packaging"` in PowerShell. Expected: both
  succeed.
- Task 4 is live. It needs the owner's explicit authorization, a disposable project and two local
  builds (`main` and this branch). The installed plugin binary does not reflect local rebuilds.
- Task 5 starts only after the Task 4 report exists and the owner has accepted it.
- Before the PR merges, prune `docs/superpowers/` (`docs: prune working files`).

---

### Task 1: Tag-state contract types

**Constraints**

- Follow `AGENTS.md`.
- Register every new `WhenWritingNull` member in `ConditionalMemberRegisterTests`, with a
  description.
- Keep worker payloads typed.
- No method bodies are planned here.
- Run `dotnet csharpier format .`, then commit with a one-line conventional message and no body.
  Never push.
- Run only this task's test command; the full suite is the orchestrator's.
- No docs edits.
- Never write TIA project names or paths.

**Files**

- Create `TiaMcpServer.Contracts/Plc/PlcTagStateInfo.cs`.
- Modify `TiaMcpServer.Contracts/Plc/TagMutationResultInfo.cs`,
  `TiaMcpServer.Tests/Json/ConditionalMemberRegisterTests.cs` and
  `TiaMcpServer.Tests/Plc/PlcWritePayloadContractTests.cs`.

**Interfaces**

- `public class PlcTagStateInfo` has these members:
  - Required strings: `Name`, `DataTypeName`, `LogicalAddress` (`""` when the tag has none).
  - `bool? ExternalAccessible`, `bool? ExternalVisible`, `bool? ExternalWritable`. These are
    nullable because a flag can be unreadable, mirroring `TagInfo`. Each carries `WhenWritingNull`
    and is registered.
- `TagMutationResultInfo` gains `PlcTagStateInfo? Before`, `PlcTagStateInfo? Observed` and
  `string? ReadBackError`. All three carry `WhenWritingNull` and are registered. Their
  descriptions say they appear in the `update_tag` worker payload only.

**Tests**, in `PlcWritePayloadContractTests`:

- `TagMutationResult_WithTagState_RoundTrips`: `WorkerJson.SerializePayload` followed by
  `CanonicalJson.DeserializeWorkerPayload` gives equal values.
- `TagMutationResult_NullTagState_IsOmitted`.
- `TagState_NullFlag_IsOmitted`.

**Task test command**

Run: `dotnet test TiaMcpServer.Tests --filter "FullyQualifiedName~ConditionalMemberRegister|FullyQualifiedName~PlcWritePayloadContract"`
Expected: all pass.

### Task 2: Worker reads the tag before and after

**Constraints**

- Follow `AGENTS.md`. Never absorb `NonRecoverableException`. Portal-loss classification uses
  cached disposal evidence, never message text.
- Read paths call no native mutating member.
- No new native-behavior guard (ADR-0012, ADR-0021).
- Run `dotnet csharpier format .`, then commit with a one-line conventional message and no body.
  Never push.
- Run only this task's test command, in PowerShell.
- No docs edits.

**Files**

- Modify `TiaMcpServer.OpennessWorker/Openness/Plc/TagMutationService.cs`: change `UpdateTag`
  and add one private reader.
- Modify `TiaMcpServer.OpennessWorker/Openness/Plc/PlcWriteExecutionScope.cs` and
  `TiaMcpServer.OpennessWorker/Program.cs` (`HandleLine`).
- Modify `TiaMcpServer.Tests/TestSupport/TagSafetySiemensDoubles.cs` (the `PlcTag` double) and
  `TiaMcpServer.Tests/Worker/PlcWriteExecutionEvidenceTests.cs`.
- Modify `TiaMcpServer.Tests/Worker/PlcWriteServicesSourceContractTests.cs` only if a pin
  breaks. Use `SourcePins`.

**Interfaces**

- `PlcWriteExecutionScope` takes an optional `Func<long>` Portal-disposal revision.
  `Program.HandleLine` passes `_sharedSession.PortalDisposalRevision`, as it already does for
  `HmiWriteExecutionScope.Begin`.
- `PlcWriteExecutionScope` gets `internal static bool IsRecoverable(Exception)`, built the same
  way as `HmiWriteExecutionScope.IsRecoverable`. It is true only when
  `OpennessExceptions.IsRecoverable` is true and, for an `EngineeringException`, the disposal
  revision is unchanged since the scope began.
- `TagMutationService` gets `private static PlcTagStateInfo ReadTagState(PlcTag tag)`:
  - Each external flag is read on its own. A flag failure for which
    `OpennessExceptions.IsRecoverablePropertyFailure` is true (and the Portal is not disposed)
    gives a null flag, as in `TagTableReader`.
  - A failing `Name`, `DataTypeName` or `LogicalAddress` read throws to the caller.
  - The reader calls no setters.
- `UpdateTag` reads:
  - `before` after `Capture` and before the first `MarkPossible`.
  - `observed` after the last setter.
- When either read throws and `PlcWriteExecutionScope.IsRecoverable` is true:
  - That state is null, and `ReadBackError` holds the exception type and message, truncated to
    `EngineeringErrorInfo.MaxMessageChars`.
  - The update itself proceeds or completes normally (D6).
  - Any other exception propagates unchanged.
- Setter exceptions are not caught; they fail the item exactly as today.
- The rename postcondition and its message are unchanged.
- Other tag and constant operations leave all three members null.
- The `PlcTag` double gains:
  - a hook that fails a getter only after any setter has run;
  - a setter side effect that sets `ExternalAccessible` true when `ExternalWritable` is set true.

**Tests**, in `PlcWriteExecutionEvidenceTests`:

- `UpdateTag_ReportsBeforeAndObservedState`.
- `UpdateTag_ObservedShowsPortalSideEffect`.
- `UpdateTag_UnreadableFlag_IsNullNotFailure`.
- `UpdateTag_RecoverableBeforeReadFailure_StillUpdatesWithReadBackError`.
- `UpdateTag_RecoverableAfterReadFailure_SucceedsWithReadBackError`.
- `UpdateTag_AfterReadFailureAfterPortalDisposal_Propagates`.
- `UpdateTag_NonRecoverableAfterReadFailure_Propagates`.
- `UpdateTag_SetterFailure_StillFailsItem`.
- `CreateTag_LeavesTagStateNull`.

**Task test command**

Run, in PowerShell: `dotnet build TiaMcpServer.slnx -m:1 /p:UseTiaPortalReferenceStubs=true`,
then `dotnet test TiaMcpServer.Tests --filter "FullyQualifiedName~PlcWriteExecutionEvidence|FullyQualifiedName~PlcWriteServicesSourceContract"`.
Expected: the build succeeds with no new warnings, and the tests pass.

### Task 3: Host comparison, `tagState` verification and FakeWorker

**Constraints**

- Follow `AGENTS.md`. Build on `StructuredToolResult` and `StructuredOperationBatch`.
- Payloads that do not decode are `protocol_error` and are never echoed.
- Read response budgets from `StructuredOperationBatchPayloadBudget`, never a literal.
- Run `dotnet csharpier format .`, then commit with a one-line conventional message and no body.
  Never push.
- Run only this task's test command.
- No docs edits.

**Files**

- Create `TiaMcpServer/Plc/PlcTagStateComparison.cs`, `TiaMcpServer/Plc/PlcAddresses.cs` and
  `TiaMcpServer.Tests/Plc/PlcTagStateComparisonTests.cs`.
- Modify these host files:
  - `TiaMcpServer/Plc/PlcWriteModels.cs`
  - `TiaMcpServer/Plc/PlcVerificationPolicy.cs`
  - `TiaMcpServer/Plc/PlcPayloadContract.cs`
  - `TiaMcpServer/Plc/PlcExecutionLedger.cs`
  - `TiaMcpServer/Plc/PlcContractVersion.cs`
  - `TiaMcpServer/Plc/PlcWorkingState.cs`: use `PlcAddresses.Normalize` in place of its private
    `NormalizeAddress`.
- Modify the FakeWorker: `TiaMcpServer.FakeWorker/Plc/PlcWriteRoundtripScenario.cs`, the
  `update_tag` case. It must emit the members, or every update_tag test fails the new decode.
- Modify these test files:
  - `TiaMcpServer.Tests/TiaMcpServer.Tests.csproj`: link the two new host files next to the
    `Host\Plc` links.
  - `ConditionalMemberRegisterTests`, `PlcWriteVerifierTests`, `PlcWritePayloadContractTests`,
    `PlcWriteBudgetTests` and `PlcGuardedWriteMcpTests`.
  - `TiaMcpServer.Tests/Tools/Snapshots/output-schemas.json`. Regenerate it the way
    `McpToolSchemaTests.OutputSchemasMatchMain` documents; the diff may contain only the new
    member.
  - The plc_write `"3.0"` pins in `PlcGuardedWriteMcpTests`, `PlcWriteBudgetTests`,
    `ToolOutputContractConformanceTests` and `WritePreviewOperationMatrixTests`. HMI, Network,
    VCI and project-tree pins stay.

**Interfaces**

- `internal static class PlcAddresses { static string Normalize(string? address); }` behaves
  exactly like today's `PlcWorkingState.NormalizeAddress`.
- `public sealed record PlcTagStateDifference(string Property, string Kind, string? Requested, string Before, string Observed)`:
  - `Property` is one of `newName`, `dataType`, `logicalAddress`, `externalAccessible`,
    `externalVisible`, `externalWritable`.
  - `Kind` is `"mismatch"` (the property was requested and the observed value differs) or
    `"unrequestedChange"` (not requested, and before differs from observed).
  - Bools are rendered `"true"`/`"false"`.
- `PlcTagStateComparison.Compare(PlcOperationRequest request, PlcTagStateInfo before, PlcTagStateInfo observed)`
  returns `(IReadOnlyList<PlcTagStateDifference> Differences, int UnreadableCount)`:
  - Properties are compared in the fixed order above.
  - A property counts as requested when it is set on the request: a non-blank `NewName` or
    `DataType`, a non-null `LogicalAddress`, or a flag with `HasValue`.
  - Equality follows D5.
  - A property whose needed side is null (an unreadable flag) is skipped and counted.
- `PlcExecutionLedger.UpdateTagState(PlcOperationRequest item)` returns `TagMutationResultInfo?`.
  It decodes the raw worker payload (`WorkerCallResult.Payload`) of a succeeded `update_tag`
  entry and returns null otherwise. It never throws.
- `PlcPayloadContract.DecodeWrite` applies the D7 rules from the data flow:
  - It validates the three members first: an invalid combination throws `JsonException`.
  - It then returns the element of a copy with the three members nulled.
  - Other tag operations' results are byte-identical to today.
- `PlcOperationVerification.TagStateDifferences` has type `IReadOnlyList<PlcTagStateDifference>?`.
  It carries `WhenWritingNull`, a `[Description]` and a register entry, and appears on `tagState`
  entries only.
- PLC check constant `TagState = "tagState"`. It is not added to the shared
  `WriteVerificationChecks`.
- `PlcWriteContractVersion.Current = "3.1"`. Update its doc comment and the check list in the
  `PlcOperationVerification` doc comment.
- `PlcVerificationPolicy.VerifyAsync` post-processes each `trusted` entry of an `update_tag`
  item:
  - When both states are present, the entry becomes `tagState`:
    - `Success: true`, with `Expected` and `Actual` null.
    - The differences are attached.
    - The message is `"Operation '<id>': the tag was read back after the update; <n> difference(s) from the request<; k property(ies) unreadable>."`.
  - Otherwise the entry stays `trusted` with `Success: true`. Its message is
    `"Operation '<id>': the Openness call completed without rejection; the tag could not be read back (<ReadBackError or 'no read-back evidence'>). Inspect it with plc_read."`.
  - A missing or undecodable state never throws.
- FakeWorker scripted `update_tag`:
  - It emits `Before` and `Observed`, applying the #269 side effect (`externalWritable: true`
    also sets `externalAccessible`).
  - A scenario switch makes it return `ReadBackError` with no `Observed`.

**Tests**

- `PlcTagStateComparisonTests`:
  - `NoDifferences_WhenEverythingRequestedWasKept`.
  - `UnrequestedFlagChange_IsReported`, the #269 case.
  - `RequestedFlagNotKept_IsMismatch`.
  - `DataTypeCaseOnly_IsNotAMismatch`.
  - `AddressCaseAndWhitespace_IsNotAMismatch`.
  - `EmptyLogicalAddressRequest_IsRequested`.
  - `RenameIsComparedOrdinally`.
  - `UnreadableFlag_IsSkippedAndCounted`.
  - `DifferencesFollowFixedPropertyOrder`.
- `PlcWritePayloadContractTests`:
  - `UpdateTagPayloadWithoutStateOrError_IsProtocolError`.
  - `UpdateTagPayloadWithBothStatesAndError_IsProtocolError`.
  - `OtherTagOperationPayloadWithState_IsProtocolError`.
  - `UpdateTagItemResult_OmitsTagState`.
  - `OtherTagOperationResults_AreUnchanged`.
- `PlcWriteVerifierTests`:
  - `UpdateTag_CompletedItem_GetsTagStateCheck`.
  - `UpdateTag_Superseded_StaysSuperseded`.
  - `UpdateTag_Failed_HasNoVerificationEntry`.
  - `TagStateDifferences_NeverChangeVerificationSuccess`.
  - `UpdateTag_ReadBackError_StaysTrustedAndSucceeds`.
  - `UpdateTag_MissingLedgerState_StaysTrusted`.
  - `OtherNonContentOperations_StayTrusted`.
- `PlcWriteBudgetTests`:
  - `FiftyUpdateTagsWithSixDifferences_FitDefaultBudget`: the verification checks are not
    omitted.
  - `OmittedChecks_DropTagStateWhole`.
- `PlcGuardedWriteMcpTests`, through the real host and the FakeWorker:
  - `PlcWrite_UpdateTag_ReportsUnrequestedChangeEndToEnd`: item `succeeded`, one
    `unrequestedChange` on `externalAccessible`, `verification.success` true, contract `3.1`, and
    no `before`/`observed` in the item result.
  - `PlcWrite_UpdateTag_ReadBackErrorStillSucceedsEndToEnd`.

**Task test command**

Run: `dotnet test TiaMcpServer.Tests --filter "FullyQualifiedName~PlcTagStateComparison|FullyQualifiedName~PlcWriteVerifier|FullyQualifiedName~PlcWritePayloadContract|FullyQualifiedName~PlcWriteBudget|FullyQualifiedName~ConditionalMemberRegister|FullyQualifiedName~ToolOutputContractConformance|FullyQualifiedName~PlcGuardedWriteMcp|FullyQualifiedName~WritePreviewOperationMatrix|FullyQualifiedName~McpToolSchema|FullyQualifiedName~PlcDirectApply|FullyQualifiedName~PlcSharedCompilationPipeline|FullyQualifiedName~PlcWorkingState"`
Expected: all pass.

### Task 4: Live acceptance (owner-authorized)

**Constraints**

- This task needs the owner's explicit authorization.
- Use a disposable project, run in `full` mode, and use local builds only.
- Never write TIA project names or paths.
- Edit no docs other than the report and the files listed below.

**Files**

- Create `docs/superpowers/acceptance/reports/2026-12-XX-issue-269-update-tag-readback-live-verification.md`.
- Add one index row in `docs/superpowers/README.md`.
- Create `scripts/timing/workloads/plc-update-tag.json`, a single-item `update_tag` workload.
- Raw Openness call/response files, if any, go in
  `docs/superpowers/acceptance/reports/inputs/` and are listed in its `README.md`.

**Steps**

1. Reproduce #269: create a tag on a byte address with all three flags false, then run the
   issue's `update_tag` (rename, `Word`, `externalWritable: true`).
   Expected:
   - `tagState`, with the item `succeeded`.
   - A single `unrequestedChange`: `externalAccessible` false→true.
   - No `mismatch`.
   - The item result has no `before`/`observed`.
   - `plc_read` `list_tag_tables` agrees with the expected final state.
2. Spellings: run `update_tag` requests with:
   - `dataType: "word"`;
   - a UDT data type, with and without quotes;
   - an array type with and without spaces;
   - a lower-case address, and a spaced address.
     Expected: record each observed spelling and whether it produced a `mismatch`. Any mismatch
     caused only by normalization goes to the owner before Task 5.
3. Controls:
   - Requesting a flag's current value: no difference.
   - A superseded `update_tag`: stays `superseded`.
   - A colliding rename: still `postcondition_failed`, with no verification entry.
   - D6 read failures cannot be provoked live; say so, and cite the Task 2 and Task 3 tests.
4. Timing: run `scripts/timing/measure_write_timing.py` with the new workload, 20 runs per
   build. Use `--tool-path` set to each local build, `--contract-version 3.0` for `main`
   @ `6b90a98e` and `3.1` for this branch.
   Expected: median and p90 per item for each build, and the delta.
5. Restore the inventory.
   Expected: the report lists the restored objects, and a fresh `list_tag_tables` matches the
   pre-test inventory.

**Task test command**

Run: `python -I scripts/verify-docs.py --archive-tag docs-archive-2026-10-30`
Expected: no errors.

### Task 5: Documentation and ADR (after the Task 4 report is accepted)

**Constraints**

- Follow the `AGENTS.md` documentation rules:
  - `README.md` links must be absolute GitHub URLs.
  - A new document must be reachable from `docs/README.md`.
  - Never edit an old ADR's body.
  - Never link transient files from outside `docs/superpowers/`.
- Commit with a one-line conventional message. Never push.

**Files**

- Create `docs/adr/0031-plc-update-tag-property-read-back.md` from `docs/adr/TEMPLATE.md`:
  - It supersedes ADR-0012's "per-item read-back verification retired" and "completed item is
    `trusted`" clauses for PLC `update_tag` only.
  - It records D1–D8 and the rejected alternatives: a host follow-up read, and failing on
    mismatch.
  - Cite the evidence as "PR #N, commit `<sha>`" plus the accepted report once it has moved.
  - Add its row to `docs/adr/README.md`.
- Modify `docs/ARCHITECTURE.md`: §11 per its rules, and the plc_write contract and check-list
  spots (lines ~788 and ~1431).
- Modify `docs/SupportedOperations/PLC_OPERATIONS_SUMMARY.md`:
  - Contract `3.1` (lines ~183 and ~549).
  - The `tagState` check, D1/D3/D5/D6, and that the item result is unchanged.
  - The `update_tag` collision paragraph.
  - The existing rule that budget omission of the verification checks sets root
    `success:false`.
  - A link to the report.
- Modify `README.md` line ~64: "content only … contract `2.0`" becomes content plus `update_tag`
  `tagState`, contract `3.1`.
- Modify `CHANGELOG.md`: add an Unreleased entry for plc_write `3.1` and `tagState`.
- Modify `docs/IMPROVEMENT_LOG.md` with follow-ups:
  - read-back on the failure path (D3, the partial-update risk);
  - adoption by `create_tag` and user constants (D2).

**Task test command**

Run: `python -I scripts/verify-docs.py --archive-tag docs-archive-2026-10-30`, then
`git grep -n "write contract \`2.0\`\|plc_write.*3\.0" -- README.md docs/ARCHITECTURE.md docs/SupportedOperations/PLC_OPERATIONS_SUMMARY.md`.
Expected: verify-docs passes. Remaining matches are historical notes only.
