# plc_write create_type / delete_type (issue #271) — design

Status: draft for review, 2026-12-11. Branch `feat/plc-type-create-delete-271`.

## Goal

A client can author a new PLC data type (UDT) with its members and delete one, through `plc_write`,
without a pre-existing library type or master copy. `plc_write` grows from 15 to 17 write operations.

## Decisions taken

| ID  | Decision                                                                                                                                                                                                                                                                                      |
| --- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| D1  | `create_type` is content-based: `typePath` + `content`, `format` `source` (default) or `xml`. One native call.                                                                                                                                                                                |
| D2  | The `delete_type` dry run lists where the type is used (cross-references). Other deletes get the same later: logged in `docs/IMPROVEMENT_LOG.md`.                                                                                                                                             |
| D3  | The dry run reaches cross-references through a new worker read that takes the caller's `typePath`, finds the type with the resolver `delete_type` uses at apply, and queries that object's `CrossReferenceService`. Library UDTs can only use the tree-selector route; logged for the future. |

## Non-goals

- Type folders (`create_type_group` / `delete_type_group`): `create_type` requires an existing
  folder, as `create_block` requires an existing block group.
- Usage evidence for other deletes, and for library UDTs (improvement log).
- A whole-PLC compile gate (#261 stays: compile is evidence only).
- Host-side reference analysis: Portal decides whether a referenced type may be deleted.

## Public contract

| Operation     | Required              | Optional | Preview reads               | Apply worker calls |
| ------------- | --------------------- | -------- | --------------------------- | ------------------ |
| `create_type` | `typePath`, `content` | `format` | none                        | 1 (`create_type`)  |
| `delete_type` | `typePath`            | —        | 1 `get_type_usage` per item | 1 (`delete_type`)  |

Rules shared by both:

- `typePath` must be deterministic: `PLC/Types/[folder/...]/Name` or
  `PLC/Units/Unit/Types/[folder/...]/Name`. A bare name is a `validation_error` for `create_type`
  (there is nothing to find yet); `delete_type` accepts the legacy bare name like
  `update_type_content` does, resolved by the same resolver.
- Collisions, references and library linkage are Portal's call ([ADR-0012](../../adr/0012-portal-as-rejection-authority.md),
  [ADR-0021](../../adr/0021-native-evidence-before-write-guards.md)). A native refusal surfaces as
  the usual attempted failure (`engineering_rejected` with `engineeringError`, ADR-0029).

`create_type`:

- The folder must exist; a missing folder is `target_not_found`.
- The document must declare one type whose name equals the path leaf, ordinal compare (existing
  `PlcTypeSourcePreflight.TryReadDeclaredName`, which already refuses a source declaring more than
  one object). A mismatch is `validation_error`.
- A type already at the requested path is refused before mutation, `validation_error`. This is a
  target-identity protection (AGENTS.md: shared write contract), not a native-behavior guard.
  Source generation has no target and replaces an existing type of the declared name; that is
  exactly how `update_type_content` updates today. Without the refusal a create would quietly
  become an update. Probe P2 records the native behavior for the create path.
- No `expectedContentHash`: there is no prior content to be stale against.

`delete_type`:

- A missing type is `target_not_found`, in the preview and at apply.
- Preview fires the new info guard `plc_deletes_type` and lists the type's users in the effect.

## Worker design

### create_type — `PlcTypeImporter` gains a mode

`PlcTypeImporter.Import(project, typePath, content, format, expectedContentHash)` becomes
`Import(project, request: PlcTypeImportRequest)` with `Mode` `Update | Create`. Only the preflight
and the stale-target recheck differ; staging, `ExternalSourceScope`, the invocation boundary,
cleanup warnings, postcondition observation, shared compilation (#238) and the outcome decorator
are reused unchanged.

| Step                       | Update (today)                               | Create                                                             |
| -------------------------- | -------------------------------------------- | ------------------------------------------------------------------ |
| Resolve                    | `ResolveForImport`, type must exist          | `ResolveForImport` on a deterministic address, type must be absent |
| Declared name              | equals existing type's name                  | equals `address.TypeName`                                          |
| Hash precondition          | `RequireContentHash`                         | skipped                                                            |
| Recheck before native call | same type, group, source group, name         | still absent, same group and source group                          |
| XML import                 | `Types.Import(file, ImportOptions.Override)` | `Types.Import(file, ImportOptions.None)` (P4)                      |
| Source generation          | `GenerateBlocksFromSource(group, None)`      | same                                                               |
| Result `Operation`         | `update_type_content`                        | `create_type`                                                      |

`RequireCurrentTarget` splits into `RequireExistingTarget` / `RequireAbsentTarget`; both keep
`StateChanged` for a moved or appeared target. `CaptureExecutionTarget` is unchanged (it records
the requested name).

Worker dispatch: `Program.PlcDispatch.CreateType(request)` mirrors `UpdateTypeContent` without the
hash. Its default format is `source`.

### delete_type — `PlcTypeMutationService.DeleteType`

New `Openness/Plc/PlcTypeMutationService.cs`, shaped like `BlockMutationService.DeleteBlock`:
`ResolveForExport` (throws `target_not_found`), `Capture` the execution target,
`PlcWriteExecutionScope.MarkPossible()`, `type.Delete()`. Returns a `PlcTypeMutationResultInfo`
(`operation`, `typePath`, `typeName`, `plcName`). No postcondition beyond the native return, like
`delete_block`.

### get_type_usage — preview read

- Request: `typePath`, `filter` fixed to `AllObjects`, `maxResults` from the call budget.
- Worker: `PlcTypeTargetResolver.ResolveForExport` → the `PlcType` object →
  `CrossReferenceReader.ReadOwner(project, owner, filter, maxResults)`, a new entry point beside
  `Read(selector, …)` that skips `CrossReferenceTargetResolver` and runs the existing
  `QueryOwner` path. `report.Target` is filled from the resolved type, not a selector.
- Payload: the existing `CrossReferenceReport` contract (decoded with
  `CrossReferencePayloadContract`), so budgets and completeness counters are shared with
  `read_cross_references`.
- It is a worker method, not a public `plc_read` operation.

### Registration

`get_type_usage` (read), `create_type` and `delete_type` (project mutations) are added to the
`Program.cs` switch, `ProjectCapabilityCatalog.OperationFor`, `OperationPolicyCatalog` and the PLC
worker invoker. `engineering_rejected` classification follows automatically from the
`ProjectMutation` capability (`WorkerExecution.Classify`).

## Host design

### Catalog and request

`PlcOperationCatalog.Specs`:

- `["create_type"] = Write(new[] { "typePath", "content" }, new[] { "format" })`
- `["delete_type"] = Write(new[] { "typePath" }, Array.Empty<string>())`

`create_type` gets a deterministic `typePath` rule in `ValidatePaths`, the type counterpart of
the `ValidateGroupPath` check `GroupPathOperations` applies to `create_block`.
`PlcFormatNames.Normalize` gives `create_type` the `source` default. `PlcOperationRequest`,
`PlcWorkerInvoker`, `OpennessWorkerClient.Plc` and `PlcPayloadContract` gain the two operations;
`PlcTypeMutationResultInfo` is one typed payload, `create_type` reuses `PlcTypeImportResultInfo`.

### Preview (planner and working state)

- `PlcWorkingState.NeedsTree` is unchanged: neither operation reads the project tree.
- `create_type` effect: target `Type` at the planned path, changes `name: null → leaf` and
  `format`. No export read, no content diff.
- `delete_type` resolution, in `PlcWritePlanner`: one `get_type_usage` per `delete_type` item,
  at most `MaxReferenceQueries` per call (shared constant with `HmiWritePlanner`, 200). Over the cap,
  or with incomplete report counters, the evidence is incomplete and `plc_state_unverifiable` fires,
  as HMI does. `target_not_found` from the worker is the item's error.
- Only locations with `ReferenceType == "UsedBy"` count. `PlcRemoval` gains
  `References: IReadOnlyList<PlcReference>` (`Name`, `TypeName`, `Path`), the HMI shape.
- Guard `plc_deletes_type`, `Info`: "Deleting type 'X' removes it; N objects use it and are left
  inconsistent; the effect lists them." With zero users: "Deleting type 'X' removes it."
- In-call dependencies: `create_type` then `update_type_content`/`delete_type` on the same path
  carry `dependsOn`, and the delete preview does not call the worker for a type created earlier in
  the same call (it is absent in the project; its usage is empty by construction).

### Verification and ledger

- `PlcVerificationPolicy.HasReadBack` includes `create_type`: the existing type re-export gives a
  fresh `contentHash` (same cost as `update_type_content`).
- `delete_type` is `Trusted`, like `delete_block`.
- `PlcExecutionLedger` matches `Type` targets for both operations by deterministic path (create) or
  path/name (delete), reusing the `typePath` owner match.

## Cost per call

| Path                  | Worker calls                         | Project tree | Export                   | Compile                        |
| --------------------- | ------------------------------------ | ------------ | ------------------------ | ------------------------------ |
| `create_type` dry run | 0 (inventory only)                   | no           | no                       | no                             |
| `create_type` apply   | 1 + 1 read-back export               | no           | 1 in worker, 1 read-back | shared per call, evidence only |
| `delete_type` dry run | 1 `get_type_usage` per item (capped) | no           | no                       | no                             |
| `delete_type` apply   | 1                                    | no           | no                       | no                             |

The double export on `create_type`/`update_type_content` (worker postcondition plus host
read-back) is pre-existing; removing it is out of scope and noted as a follow-up.

## Native evidence first (Task 0, ADR-0021)

Run against a disposable project before implementation is accepted. Record native return or
exception separately from fresh postconditions.

| Probe | Question                                                                                                             |
| ----- | -------------------------------------------------------------------------------------------------------------------- |
| P1    | Source and XML create into the Types root, a subfolder and a software unit: type lands in the named folder?          |
| P2    | Source generation of a name that already exists at that path: silent replace? (confirms the target-identity refusal) |
| P3    | Same name exists in a different folder of the same PLC: Portal rejects, moves or replaces? Source and XML.           |
| P4    | XML `ImportOptions.None` against an existing name: does Portal throw?                                                |
| P5    | Delete a plain UDT: native return, then absent?                                                                      |
| P6    | Delete a UDT used by a GlobalDB, an FB interface and another UDT: allowed? State of the users afterwards.            |
| P7    | Delete a committed and an in-work library-linked UDT: native result and linkage afterwards.                          |
| P8    | `GetCrossReferences` on a UDT from P6, compiled and uncompiled: are all three users reported as `UsedBy`?            |

If P3 shows a silent replace or move, that is a demonstrated silent failure and justifies a scoped
guard on `create_type`; otherwise no guard. P6/P7 results only inform the guard text: no blocking
guard is added for references or linkage.

## Tests (offline)

- Catalog: fields, deterministic-path rule, format default, operation count 17.
- Policy and capability: both writes are project mutations in `read-write`/`full`, denied in
  `read-only`; `get_type_usage` is a read mapped through `OperationFor`.
- Worker source contracts (`SourcePins`): create preflight refuses an existing type before the
  importer is entered; XML create uses `ImportOptions.None`; delete calls `MarkPossible` before
  `Delete`; `get_type_usage` resolves through `PlcTypeTargetResolver`.
- Planner: delete preview with 0, n and capped references; incomplete report fires
  `plc_state_unverifiable`; `target_not_found` propagates; create-then-delete in one call makes no
  worker read.
- FakeWorker round trip for both operations and the usage read; payload contract decode and reject.
- Read-back: `create_type` gets a `contentHash`.

## Documentation (last task, after live acceptance)

`PLC_OPERATIONS_SUMMARY.md` (operation table, guard, preview reads), `plc_write` tool description,
operation counts in README/ARCHITECTURE where stated, acceptance report under
`docs/superpowers/acceptance/reports/`, probe inputs under `reports/inputs/`. Remove the
`delete_type` sentence from the new improvement-log entry once shipped wording is final.
