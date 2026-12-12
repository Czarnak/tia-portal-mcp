# plc_write create_type / delete_type (issue #271) — design

Status: draft for review, 2026-12-11. Task 0 native probes run 2026-12-12 (results below).
Branch `feat/plc-type-create-delete-271`.

## Goal

A client can author a new PLC data type (UDT) with its members and delete one, through `plc_write`,
without a pre-existing library type or master copy. `plc_write` grows from 15 to 17 write operations.

## Decisions taken

| ID  | Decision                                                                                                                                                                                                                                                                |
| --- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| D1  | `create_type` is content-based: `typePath` + `content`, `format` `source` (default) or `xml`. One native call.                                                                                                                                                          |
| D2  | The `delete_type` dry run lists where the type is used (cross-references). Other deletes get the same later: logged in `docs/IMPROVEMENT_LOG.md`.                                                                                                                       |
| D3  | The dry run reaches cross-references with the caller's `typePath`: the worker finds the type with the resolver `delete_type` uses at apply and queries that object's `CrossReferenceService`. Library UDTs can only use the tree-selector route; logged for the future. |
| D5  | No new worker method: the existing `read_cross_references` worker method gains a `PlcType { TypePath }` target variant beside `Hmi`, so dispatch, capability, policy, client, budgets and payload decoding are reused.                                                  |
| D6  | The type target form reads the type's own source only: the worker skips member child sources, so member accesses are never serialized, sent or decoded. No flag; the form is internal.                                                                                  |
| D7  | Every reference on the type's own source counts as a user, listed with its reference types. Nothing is dropped silently.                                                                                                                                                |
| D8  | The existence and scope checks on `create_type` apply to the source route only. XML goes straight to `Types.Import(None)`, and Portal's refusal surfaces as `engineering_rejected` (P3, P4).                                                                            |

## Non-goals

- Type folders (`create_type_group` / `delete_type_group`): `create_type` requires an existing
  folder, as `create_block` requires an existing block group.
- Usage evidence for other deletes, and for library UDTs (improvement log).
- A whole-PLC compile gate (#261 stays: compile is evidence only).
- Host-side reference analysis: Portal decides whether a referenced type may be deleted.

## Public contract

| Operation     | Required              | Optional | Preview reads                      | Apply worker calls |
| ------------- | --------------------- | -------- | ---------------------------------- | ------------------ |
| `create_type` | `typePath`, `content` | `format` | none                               | 1 (`create_type`)  |
| `delete_type` | `typePath`            | —        | 1 `read_cross_references` per item | 1 (`delete_type`)  |

Rules shared by both:

- `typePath` must be deterministic: `PLC/Types/[folder/...]/Name` or
  `PLC/Units/Unit/Types/[folder/...]/Name`. A bare name is a `validation_error` for `create_type`
  (there is nothing to find yet); `delete_type` accepts the legacy bare name like
  `update_type_content` does, resolved by the same resolver.
- References and library linkage are Portal's call, and so are name collisions except the one
  source-generation case below ([ADR-0012](../../adr/0012-portal-as-rejection-authority.md),
  [ADR-0021](../../adr/0021-native-evidence-before-write-guards.md)). A native refusal surfaces as
  the usual attempted failure (`engineering_rejected` with `engineeringError`, ADR-0029).

`create_type`:

- The folder must exist; a missing folder is `target_not_found`.
- The document must declare one type whose name equals the path leaf, ordinal compare (existing
  `PlcTypeSourcePreflight.TryReadDeclaredName`, which already refuses a source declaring more than
  one object). A mismatch is `validation_error`.
- `format: source` only: a type of the declared name anywhere in the owning software scope (the
  PLC's own Types tree, or the unit's) is refused before mutation, `validation_error` naming the
  existing path. Source generation replaces that type in place, in whatever folder it sits, and
  creates nothing at the requested path (P2, P3): a silent failure to perform the requested
  operation that also rewrites an unrelated type. The check walks only the owning scope's type
  folders in the worker and compares names with `OrdinalIgnoreCase`, because Portal's case rule
  was not probed. A name in the other scope (PLC vs unit) is already refused natively (P3).
- `format: xml` gets no existence check: `Types.Import(file, ImportOptions.None)` refuses an
  existing name natively, at the same path and in any other folder of the CPU (P3, P4).
- No `expectedContentHash`: there is no prior content to be stale against.

`delete_type`:

- A missing type is `target_not_found`, in the preview and at apply.
- Preview fires the new info guard `plc_deletes_type` and lists the type's users in the effect.
- Portal deletes a used type and leaves its users inconsistent (P6); it deletes a Committed
  library-linked instance, leaving the library version with no instance, and refuses an InWork
  one natively (P7, `engineering_rejected`). No blocking guard.

## Worker design

### create_type — `PlcTypeImporter` gains a mode

`PlcTypeImporter.Import(project, typePath, content, format, expectedContentHash)` becomes
`Import(project, request: PlcTypeImportRequest)` with `Mode` `Update | Create`. Only the preflight
and the stale-target recheck differ; staging, `ExternalSourceScope`, the invocation boundary,
cleanup warnings, postcondition observation, shared compilation (#238) and the outcome decorator
are reused unchanged.

| Step                       | Update (today)                               | Create                                                                                      |
| -------------------------- | -------------------------------------------- | ------------------------------------------------------------------------------------------- |
| Resolve                    | `ResolveForImport`, type must exist          | `ResolveForImport` on a deterministic address; source only: name absent in the owning scope |
| Declared name              | equals existing type's name                  | equals `address.TypeName`                                                                   |
| Hash precondition          | `RequireContentHash`                         | skipped                                                                                     |
| Recheck before native call | same type, group, source group, name         | source: still absent in the scope, same group and source group                              |
| XML import                 | `Types.Import(file, ImportOptions.Override)` | `Types.Import(file, ImportOptions.None)`: Portal refuses an existing name (P3, P4)          |
| Source generation          | `GenerateBlocksFromSource(group, None)`      | same                                                                                        |
| Result `Operation`         | `update_type_content`                        | `create_type`                                                                               |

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

### Usage read — `read_cross_references` with a type target

The existing worker method is reused; only its target gains a third form, the way the HMI tag form
was added (`CrossReferenceSelectorInfo.Hmi`, `HmiWritePlanner.ReadReferences`).

- Contract: `CrossReferenceSelectorInfo.PlcType` (`CrossReferencePlcTypeSelectorInfo { TypePath }`),
  `[JsonIgnore(WhenWritingNull)]` like `Hmi`, registered in `ConditionalMemberRegisterTests`.
- Worker: `CrossReferenceTargetResolver.Resolve` checks `PlcType` first, as it checks `Hmi`:
  `PlcTypeAddress.Parse` → `PlcTypeTargetResolver.ResolveForExport` (the `delete_type` apply
  resolver, so preview and apply find the same object) → a leaf target with the type's
  `CrossReferenceService`. `CrossReferenceReader.Read` then runs its existing `QueryService` path.
  The target is marked top-level-only, so `ReadSource` skips the member child sources (D6). A
  selector carrying more than one target form is `invalid_selector`; a malformed path is
  `validation_error`; a type without the service is `target_kind_unsupported`; a missing type
  keeps `target_not_found`.
- `report.Target` echoes the caller's selector, as the HMI form does.
- Host: `PlcWritePlanner` calls `OpennessWorkerClient.ReadCrossReferencesAsync` with
  `filter: AllObjects`, `maxResults: null`, and decodes with `CrossReferencePayloadContract.Decode`.
- Public `read_cross_references` keeps its input schema: the type form is not exposed to callers.
  Its output schema gains an optional `target.plcType`, as it gained `hmi`.
- Shared helper: the report walk in `HmiWritePlanner.ReadReferences` moves to one host helper
  parameterized by which reference types count (HMI `UsedBy`; type: all, D7), used by both
  planners and by the logged follow-up deletes.

### Registration

`create_type` and `delete_type` (project mutations) are added to the `Program.cs` switch,
`ProjectCapabilityCatalog.OperationFor`, `OperationPolicyCatalog` and the PLC worker invoker. The
usage read needs no registration: `read_cross_references` is already mapped (`Observe`). `engineering_rejected` classification follows automatically from the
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
- `delete_type` resolution, in `PlcWritePlanner`: one `read_cross_references` per `delete_type` item.
  No cap is needed: a call holds at most 50 items. Failures follow `CheckExport`: `target_not_found`
  and `target_ambiguous` are the item's error; any other worker failure, or incomplete report
  counters, fires `plc_state_unverifiable`, as HMI does.
- A user is any reference under the type's own top-level source (D7), listed with the distinct
  reference types of its locations. P8 saw an FB interface member as `UsedBy` and a global DB
  member and a nested UDT member as `TypeInstance`; the HMI rule (`UsedBy` only) would have
  missed two of three, and unprobed shapes may use other types. `PlcRemoval` gains
  `Users: PlcTypeUsers?` (`Total`, `Complete`, `Listed`, at most 50 `PlcReference` entries of
  `Name`, `TypeName`, `Path`, `ReferenceTypes`). It is omitted when null, so other removals are
  unchanged, and the cap keeps the effect inside the response budget.
- Guard `plc_deletes_type`, `Info`: "Deleting type 'X' removes it; N objects reference it directly
  and are left inconsistent; the effect lists them." Incomplete evidence says "at least N". With
  zero users: "Deleting type 'X' removes it."
- In-call dependencies use the ledger's same-type rule: deterministic paths compare unit, folders
  and name; a bare name compares the leaf. A `delete_type` after a `create_type` of the same type
  carries `dependsOn` and makes no worker read, because the type is absent in the project and its
  usage is empty by construction. Catalog validation refuses, as it does for blocks, an
  `update_type_content` of a type created earlier in the call (no content hash can exist), a
  second create, and a second delete. The ledger refuses the update case at apply too, which
  catches aliases.
- Apply never plans (`PlansBeforeApply` is false), so the usage read is dry-run only.

### Verification and ledger

- `PlcVerificationPolicy.HasReadBack` includes `create_type`: the existing type re-export gives a
  fresh `contentHash` (same cost as `update_type_content`).
- `delete_type` is `Trusted`, like `delete_block`.
- `PlcExecutionLedger` matches `Type` targets for both operations by deterministic path (create) or
  path/name (delete), reusing the `typePath` owner match.

## Cost per call

| Path                  | Worker calls                       | Project tree | Export                   | Compile                        |
| --------------------- | ---------------------------------- | ------------ | ------------------------ | ------------------------------ |
| `create_type` dry run | 0 (inventory only)                 | no           | no                       | no                             |
| `create_type` apply   | 1 + 1 read-back export             | no           | 1 in worker, 1 read-back | shared per call, evidence only |
| `delete_type` dry run | 1 `read_cross_references` per item | no           | no                       | no                             |
| `delete_type` apply   | 1                                  | no           | no                       | no                             |

The usage read's payload grows with the number of objects that reference the type directly,
not with member accesses (D6). The host decodes it once and keeps at most 50 entries.

The double export on `create_type`/`update_type_content` (worker postcondition plus host
read-back) is pre-existing; removing it is out of scope and noted as a follow-up.

## Native evidence first (Task 0, ADR-0021)

Run 2026-12-12 on a disposable V21 project (S7-1500 PLC with one software unit) with the standalone
probe `scripts/probes/plc-type-create-delete/`: production-identical native calls, owned
`ZZ_P271_` objects, a refuse-all confirmation handler, cleanup in `finally`, never saved. Journal:
`docs/superpowers/evidence/2026-12-12-plc-type-create-delete/run2.jsonl`. Inventory was restored
exactly, no confirmation was raised, and every temporary external source node was removed.

| Probe | Native call                                                           | Native outcome                                                                      | Fresh postcondition                                                              |
| ----- | --------------------------------------------------------------------- | ----------------------------------------------------------------------------------- | -------------------------------------------------------------------------------- |
| P1    | Source and XML create: PLC Types root, a user folder, the unit root   | returned (6/6)                                                                      | each type in the requested folder, members as sent                               |
| P2    | Source over an existing name at the same path (root, user folder)     | returned (2/2)                                                                      | same type, content replaced: an update, not a create                             |
| P3    | Source, name exists in another folder of the PLC (both directions)    | returned (2/2)                                                                      | other folder's type replaced in place; nothing at the requested path             |
| P3    | XML `None`, name exists in another folder (both directions)           | `EngineeringTargetInvocationException`: name already exists in this CPU             | existing type unchanged                                                          |
| P3    | Source, name exists in the other scope (PLC ↔ unit)                   | `EngineeringTargetInvocationException`: already contained in another software unit  | existing type unchanged                                                          |
| P4    | XML `None` over an existing name at the same path (root, user folder) | `EngineeringTargetInvocationException`: composition already contains Name/Namespace | existing type unchanged                                                          |
| P5    | `PlcType.Delete()`, unused, unlinked                                  | returned                                                                            | absent                                                                           |
| P6    | `PlcType.Delete()`, used by a UDT member, a global DB, an FB input    | returned                                                                            | absent; all three users inconsistent, compile: data type no longer exists        |
| P7    | `PlcType.Delete()`, Committed library-linked instance                 | returned                                                                            | absent; library version 0.0.1 Committed stays with 0 instances                   |
| P7    | `PlcType.Delete()`, InWork library-linked instance                    | `EngineeringTargetInvocationException` (no detail text)                             | instance still present and linked InWork                                         |
| P8    | `CrossReferenceService.GetCrossReferences(AllObjects)` on the type    | returned, uncompiled and compiled alike                                             | 3 users: FB `UsedBy`; DB and nested UDT `TypeInstance`; members as child sources |

Conclusions: P2/P3 source is a demonstrated silent failure (the requested create does not happen
and an unrelated type is rewritten), so the scoped source-route check above is justified; the XML
route and the cross-scope case are refused natively and get nothing. P6/P7 add no blocking guard.
P8 makes cross-references usable on uncompiled projects and shows that `UsedBy` alone misses
users. D7 therefore counts every reference type. Side finding: an inconsistent UDT cannot be exported, so the probe compiled before
every member read; production already compiles before its postcondition export.

## Tests (offline)

- Catalog: fields, deterministic-path rule, format default, operation count 17.
- Policy and capability: both writes are project mutations in `read-write`/`full`, denied in
  `read-only`.
- Worker source contracts (`SourcePins`): source create refuses a name existing anywhere in the
  owning scope before the source node is registered, XML create has no existence check and uses
  `ImportOptions.None`; delete calls `MarkPossible` before `Delete`; the `PlcType` target form
  resolves through `PlcTypeTargetResolver.ResolveForExport`.
- Target resolver: `PlcType` alone resolves to a leaf; `PlcType` with `Path`, `Member` or `Hmi`
  is `invalid_selector`; conditional-member register lists `CrossReferenceSelectorInfo.PlcType`.
- Worker behaviour on the Siemens doubles: collision before and after source registration,
  case variants, `ImportOptions` per mode, refused and missing deletes.
- Planner: delete preview with 0, n and more than 50 users (list capped, effect kept); every
  reference type counts; incomplete report and other worker failures fire
  `plc_state_unverifiable`; `target_not_found` propagates; create-then-delete in one call makes no
  worker read and carries `dependsOn`; create-then-update, double create and double delete are
  `validation_error`.
- FakeWorker round trip for both operations and the type-target usage read; payload contract decode
  and reject.
- HMI planner behavior unchanged after the shared report-walk helper is extracted.
- Read-back: `create_type` gets a `contentHash`.

## Documentation (last task, after live acceptance)

`PLC_OPERATIONS_SUMMARY.md` (operation table, guard, preview reads), `plc_write` tool description,
operation counts in README/ARCHITECTURE where stated, acceptance report under
`docs/superpowers/acceptance/reports/`, probe inputs under `reports/inputs/`. Remove the
`delete_type` sentence from the new improvement-log entry once shipped wording is final.
