# plc_write create_type / delete_type (issue #271) — implementation plan

Spec: `docs/superpowers/specs/2026-12-11-plc-type-create-delete-design.md` (decisions D1–D5, native
evidence P1–P8). Branch `feat/plc-type-create-delete-271`. This plan names files, signatures and
test cases; implementers write the bodies.

## Global constraints

- Never run Openness code in the host. Worker code compiles against `ref/` stubs in CI.
- Build with `-m:1`. Use PowerShell (not Git Bash) for any `dotnet` command with `/p:` flags.
- Failure category comes from exception type (`WorkerExecution.Classify`), never message text.
- Worker payloads: `WorkerJson.SerializePayload`; every nullable `WhenWritingNull` member is added
  to `ConditionalMemberRegisterTests` with a description.
- Tests pinning production source go through `SourcePins`. New host files under
  `TiaMcpServer/CrossReferences`, `Plc` or `Hmi` need a `<Compile Include>` in
  `TiaMcpServer.Tests.csproj` unless a glob already covers them: check before assuming.
- TDD: write the named tests, watch them fail, implement, watch them pass.
- Commit after each task once its build and task tests pass: one-line conventional message, no
  body. Never push.
- No README, AGENTS.md, `docs/` or spec edits before Task 9.
- No TIA project names or paths in any repository file.

## After the tasks (orchestrator and maintainer gates)

- The orchestrator runs the full suite serially after each task:
  `dotnet test TiaMcpServer.Tests --filter "Category!=Packaging"`; implementers run only their task
  test command. `dotnet csharpier check .` must pass before each commit.
- Task 8 (live acceptance) needs the user's authorization and a disposable project they name.
- Task 9 (documentation and prune) runs only after Task 8 is accepted.

---

## Task 1: Cross-reference type target

Give the existing `read_cross_references` worker method a third target form, a PLC type found by
`typePath`, beside the path and HMI forms (D5).

**Files**

- `TiaMcpServer.Contracts/CrossReferences/CrossReferenceSelectorInfo.cs`
- `TiaMcpServer.OpennessWorker/Openness/CrossReferences/CrossReferenceTargetResolver.cs`
- `TiaMcpServer.OpennessWorker/Openness/Plc/PlcTypeTargetResolver.cs` (canonical path accessor only, if missing)
- Tests: `TiaMcpServer.Tests/Block/CrossReferenceTargetResolverTests.cs`,
  `TiaMcpServer.Tests/Json/ConditionalMemberRegisterTests.cs`

**Interfaces**

- Produces: `public class CrossReferencePlcTypeSelectorInfo { public string TypePath { get; set; } }`
- Produces: `CrossReferenceSelectorInfo.PlcType` of that type, `[JsonIgnore(Condition = WhenWritingNull)]`, like `Hmi`.
- Produces (worker, private): `ResolvePlcType(ProjectBase project, CrossReferenceSelectorInfo selector, CrossReferencePlcTypeSelectorInfo plcType) : ResolvedCrossReferenceTarget`.
- Consumes: `PlcTypeAddress.Parse`, `PlcTypeTargetResolver.ResolveForExport(ProjectBase, PlcTypeAddress)`.

**Behavior**

- `Resolve` checks `PlcType` first, as it checks `Hmi`. If `Path` is non-empty, or `Member` or
  `Hmi` is also set, it fails with `invalid_selector`.
- It resolves the type with `ResolveForExport`, the resolver `delete_type` uses at apply. A missing
  type stays `target_not_found`.
- It returns a leaf target: `LeafService` is the type's `CrossReferenceService`, and `Container` is
  null. A null service is `target_kind_unsupported`.
- `Canonical` is a selector with an empty `Path` and `PlcType.TypePath`, the resolved type's
  deterministic path, spelled as the project spells it.
- `CrossReferenceReader.Read` and `Program.ReadCrossReferences` stay unchanged.

**Tests**

- `PlcTypeSelector_WithPath_IsInvalidSelector`, `…WithMember_…`, `…WithHmi_…`
- `PlcTypeSelector_BlankTypePath_IsValidationError`
- `PlcTypeSelector_RoutesBeforePathResolution`: source pin that the `PlcType` branch precedes path
  validation and calls `PlcTypeTargetResolver.ResolveForExport`
- Register entry `CrossReferenceSelectorInfo.PlcType`

Run: `dotnet build TiaMcpServer.slnx -m:1 /p:UseTiaPortalReferenceStubs=true` (PowerShell). Expected: 0 errors.
Task test command: `dotnet test TiaMcpServer.Tests --filter "FullyQualifiedName~CrossReferenceTargetResolver|FullyQualifiedName~ConditionalMemberRegister"`. Expected: all pass.
Commit: `feat: add plc type target to cross-reference reads`

## Task 2: Shared cross-reference user collection

Move the report walk out of `HmiWritePlanner.ReadReferences` into one host helper both planners use.
HMI behavior must not change.

**Files**

- New: `TiaMcpServer/CrossReferences/CrossReferenceUsers.cs` (+ `<Compile Include>` in the test csproj)
- `TiaMcpServer/Hmi/HmiWritePlanner.cs`
- New test: `TiaMcpServer.Tests/CrossReferences/CrossReferenceUsersTests.cs`

**Interfaces**

- `public sealed record CrossReferenceUser(string Name, string TypeName, string? Path);`
- `public static class CrossReferenceUsers`, with:
  - `public const int MaxQueriesPerCall = 200;`
  - `public static IReadOnlySet<string> HmiTagUsers` (`UsedBy`)
  - `public static IReadOnlySet<string> TypeUsers` (`UsedBy`, `TypeInstance`)
  - `public static (IReadOnlyList<CrossReferenceUser> Users, bool Complete) Collect(CrossReferenceReport report, IReadOnlySet<string> referenceTypes, bool includeChildSources)`
- `Complete` uses today's HMI formula: `IsComplete && OmittedSourceCount == 0 && OwnerQueryCount == SuccessfulOwnerQueryCount`.
- `HmiWritePlanner`: `MaxReferenceQueries` becomes `CrossReferenceUsers.MaxQueriesPerCall`, and
  `ReadReferences` calls `Collect(report, HmiTagUsers, includeChildSources: true)` and maps each user to `HmiReference(tag, …)`.

**Tests**

- `Collect_CountsOnlyListedReferenceTypes`: a reference whose locations are only `Uses` is excluded.
- `Collect_TypeUsers_IncludeTypeInstance`: the P8 shape (one FB `UsedBy`, a DB and a UDT `TypeInstance`, two member child sources without references) gives 3 users.
- `Collect_WithoutChildSources_IgnoresChildReferences` and `Collect_WithChildSources_Descends`.
- `Collect_IncompleteCounters_ReportIncomplete` (each of the three conditions).
- The existing `HmiWritePlannerTests` pass unchanged.

Task test command: `dotnet test TiaMcpServer.Tests --filter "FullyQualifiedName~CrossReferenceUsers|FullyQualifiedName~HmiWritePlanner"`. Expected: all pass.
Commit: `refactor: share cross-reference user collection`

## Task 3: Worker create_type

`PlcTypeImporter` gains a create mode. Only the preflight, the stale recheck, the XML import option
and the result's operation name differ from an update.

**Files**

- `TiaMcpServer.OpennessWorker/Openness/Plc/PlcTypeImporter.cs`
- `TiaMcpServer.OpennessWorker/Openness/Plc/PlcTypeTargetResolver.cs` (`ResolvedTypeTarget.ScopeTypeGroup`)
- `TiaMcpServer.OpennessWorker/Program.PlcDispatch.cs`, `TiaMcpServer.OpennessWorker/Program.cs`
- `TiaMcpServer.Contracts/Safety/OperationPolicyCatalog.cs`, `TiaMcpServer.Contracts/Project/ProjectCapabilityCatalog.cs`, `TiaMcpServer.Contracts/Plc/PlcWriteExecutionInfo.cs`
- Tests: a new `TiaMcpServer.Tests/Worker/PlcTypeCreateDeleteSourceContractTests.cs`, plus the existing policy/capability tests and `BlockUpdateOutcomeDecoratorTests`

**Interfaces**

- `public enum PlcTypeImportMode { Update, Create }`
- `public sealed record PlcTypeImportRequest(string TypePath, string Content, string Format, string? ExpectedContentHash, PlcTypeImportMode Mode);`
- `PlcTypeImporter.Import(ProjectBase project, PlcTypeImportRequest request) : (PlcTypeImportResultInfo Info, BlockImportResult Result)`, which replaces the five-parameter overload. `UpdateTypeContent` dispatch moves to it with `Mode = Update`.
- `ResolvedTypeTarget.ScopeTypeGroup : PlcTypeSystemGroup` is the owning PLC's or unit's Types root, set by the resolver.
- `private static string? FindInScope(PlcTypeSystemGroup root, string name)` returns the existing type's path or null, using one `Types.Find` per folder.
- `PlcWorkerDispatch.CreateType(WorkerRequest request) : WorkerResponse`. It requires `TypePath` and `Content`; `Format` defaults to `source`.

**Behavior (Create)**

- The address must be deterministic (`PlcTypeAddress.IsDeterministic`); otherwise
  `validation_error`.
- `ResolveForImport` must resolve the folder; a missing folder is `target_not_found`.
- `target.Type` must be null; otherwise `validation_error`.
- The declared name must equal `address.TypeName` (ordinal), via `PlcTypeSourcePreflight.TryReadDeclaredName`.
- No hash check.
- Source format only: `FindInScope(target.ScopeTypeGroup, name)` non-null is `validation_error` naming
  the existing path. This check runs before `ExternalSourceScope.Create` and again inside
  `RecheckAfterRegistration` (P2/P3 evidence).
- XML: `Types.Import(file, ImportOptions.None)`, with no scope check (Portal refuses, P3/P4).
- `RequireCurrentTarget` splits into `RequireExistingTarget` (update, unchanged) and
  `RequireAbsentTarget` (create: same group and source group, still absent; `state_changed` otherwise).
- `PlcTypeImportResultInfo.Operation = "create_type"`; execution target kind `Type`.
- `Program.cs`: add the `"create_type"` case, and decorate the access-denial branch exactly like
  `update_type_content` (default format `source`).
- Registration: `["create_type"] = ProjectMutation`; add it to `ProjectCapabilityCatalog`'s
  mutation list and to `PlcWriteExecutionMethods`.

**Tests**

- Source pins:
  - Create refuses an existing target before the importer boundary.
  - The scope check precedes `ExternalSourceScope.Create` and repeats in the recheck.
  - XML create uses `ImportOptions.None` and has no scope check.
  - The update path still uses `ImportOptions.Override` and `RequireContentHash`.
- Policy: `create_type` is allowed in `read-write`/`full` and denied in `read-only`, and maps
  through `OperationFor`.
- Decorator: a `create_type` denial carries a not-started import outcome with format `source`.

Task test command: `dotnet test TiaMcpServer.Tests --filter "FullyQualifiedName~PlcTypeCreateDelete|FullyQualifiedName~OperationPolicy|FullyQualifiedName~ProjectCapability|FullyQualifiedName~BlockUpdateOutcomeDecorator|FullyQualifiedName~PlcWriteServicesSourceContract"`. Expected: all pass.
Commit: `feat: add worker create_type`

## Task 4: Worker delete_type

**Files**

- New: `TiaMcpServer.OpennessWorker/Openness/Plc/PlcTypeMutationService.cs`
- New: `TiaMcpServer.Contracts/Plc/PlcTypeMutationResultInfo.cs`
- `Program.PlcDispatch.cs`, `Program.cs`, `OperationPolicyCatalog.cs`, `ProjectCapabilityCatalog.cs`, `PlcWriteExecutionInfo.cs`
- Tests: `PlcTypeCreateDeleteSourceContractTests.cs`, `PlcNativeDeletionTests.cs` (if it enumerates delete methods), and the policy tests

**Interfaces**

- `public class PlcTypeMutationResultInfo { bool Success; string Operation; string PlcName; string TypePath; string TypeName; }` (no nullable members)
- `public static class PlcTypeMutationService { public static PlcTypeMutationResultInfo DeleteType(ProjectBase project, string typePath); }`
- `PlcWorkerDispatch.DeleteType(WorkerRequest request) : WorkerResponse`

**Behavior**

- `DeleteType` mirrors `BlockMutationService.DeleteBlock`. It parses the address (a legacy bare
  name is accepted) and calls `ResolveForExport` (`target_not_found`). It then captures the
  execution target (kind `Type`), calls `PlcWriteExecutionScope.MarkPossible()` and then
  `type.Delete()`.
- No postcondition. Native refusals (an InWork-linked type, P7) surface as `engineering_rejected`
  through the existing classifier.
- Registration is the same as in Task 3, for `delete_type`.

**Tests**

- Source pin: `MarkPossible` precedes `Delete` and resolution uses `ResolveForExport`.
- Policy and capability, as in Task 3.
- `delete_type` is in `PlcWriteExecutionMethods`.

Task test command: same filter as Task 3. Expected: all pass.
Commit: `feat: add worker delete_type`

## Task 5: Host contract, client and invoker

**Files**

- `TiaMcpServer/Plc/PlcOperationCatalog.cs`, `PlcFormatNames.cs`, `PlcWorkerInvoker.cs`,
  `PlcPayloadContract.cs`, `PlcWriteExecutionContract.cs`, `PlcOperationRequest` (wherever it is declared)
- `TiaMcpServer/Worker/OpennessWorkerClient.Plc.cs`
- Tests: `PlcOperationCatalogTests`, `PlcWriteInvokerTests`, `PlcWritePayloadContractTests`, `PlcWriteExecutionContractTests`

**Interfaces**

- `Specs["create_type"] = Write(new[] { "typePath", "content" }, new[] { "format" })`
- `Specs["delete_type"] = Write(new[] { "typePath" }, Array.Empty<string>())`
- `OpennessWorkerClient.CreateTypeAsync(string typePath, string content, string? format) : Task<WorkerCallResult>`
- `OpennessWorkerClient.DeleteTypeAsync(string typePath) : Task<WorkerCallResult>`
- `PlcWriteExecutionContract`: both operations map to kind `Type`.
- `PlcPayloadContract.DecodeWrite`:
  - `create_type` decodes like `update_type_content`: it requires `BlockImportOutcome` and gives a `PlcTypeImportResult`.
  - `delete_type` decodes `PlcTypeMutationResultInfo`.

**Behavior**

- `ValidatePaths` gives `create_type` a deterministic `typePath` rule (a bare name is
  `validation_error`). `delete_type` keeps the plain parse.
- `PlcFormatNames` gives `create_type` the `source` default.

**Tests**

- Operation count 17; required and optional fields.
- `CreateType_BareName_IsValidationError`; `DeleteType_BareName_IsAccepted`; `CreateType_DefaultFormatIsSource`.
- Invoker dispatch for both operations.
- Payload contract decode and reject: wrong shape gives `protocol_error`, and nothing is echoed.

Task test command: `dotnet test TiaMcpServer.Tests --filter "FullyQualifiedName~PlcOperationCatalog|FullyQualifiedName~PlcWriteInvoker|FullyQualifiedName~PlcWritePayloadContract|FullyQualifiedName~PlcWriteExecutionContract"`. Expected: all pass.
Commit: `feat: add create_type and delete_type to plc_write contract`

## Task 6: Preview (working state, planner, guard)

**Files**

- `TiaMcpServer/Plc/PlcWorkingState.cs`, `PlcWritePlanner.cs`, `PlcGuardDefinitions.cs`, `PlcWriteModels.cs`
- Tests: `PlcWorkingStateTests`, `PlcWritePlannerTests`, `PlcGuardDefinitionsTests`

**Interfaces**

- `PlcRemoval` gains a last member, `IReadOnlyList<PlcReference>? References`. Existing
  constructions pass null; null is omitted from the JSON. Check whether the effect serializer
  needs a register entry.
- `public sealed record PlcReference(string Name, string TypeName, string? Path);`
- `PlcGuardDefinitions.DeletesType = "plc_deletes_type"` (Info).
- `PlcWorkingState`:
  - A private set of types created in this call, keyed by canonical type path.
  - `Apply` adds the path on `create_type` and removes it on `delete_type`.
  - Public `bool CreatedInCall(string typePath)`.
- `PlcWritePlanner.CallReads` gains `int ReferenceQueries`.
- `PlcWritePlanner`: `private async Task<ItemOutcome> ResolveTypeUsageAsync(PlcOperationRequest item, PlcWorkingState state, PlcWriteEffect effect, IReadOnlyList<FiredGuard> guards, CallReads reads)`.

**Behavior**

- `NeedsTree` is unchanged.
- `create_type` effect: target `Type` at the planned deterministic path, changes `name: null → leaf`
  and `format`. No reads.
- `delete_type` effect from the working state: target `Type`, no guard yet.
- The planner calls `ResolveTypeUsageAsync` after `state.Resolve` for `delete_type`:
  - If the type was created in this call: no worker call, an empty `References` list, and the
    guard with zero users.
  - If `ReferenceQueries` would exceed `CrossReferenceUsers.MaxQueriesPerCall`: fire
    `plc_state_unverifiable` and leave `References` null.
  - Otherwise call `ReadCrossReferencesAsync(selector: { PlcType = { TypePath } }, AllObjects, null)`,
    decode it with `CrossReferencePayloadContract.Decode`, and run
    `CrossReferenceUsers.Collect(report, TypeUsers, includeChildSources: false)`.
  - A worker failure becomes the item's error (`target_not_found` included). A decode failure is
    `protocol_error`.
  - Incomplete evidence fires `plc_state_unverifiable` alongside the info guard.
- Guard text with users: "Deleting type '{path}' removes it; {n} objects use it and are left
  inconsistent; the effect lists them." With zero users: "Deleting type '{path}' removes it."
- `ReplanAsync` goes through the same path.

**Tests**

- `CreateType_Effect_PlannedPathNoReads`
- `DeleteType_NoUsers_InfoGuardOnly`, `DeleteType_ThreeUsers_ListedInRemoval` (P8 shape)
- `DeleteType_Incomplete_FiresStateUnverifiable`, `DeleteType_OverCap_FiresStateUnverifiable_NoWorkerCall`
- `DeleteType_TargetNotFound_IsItemError`
- `CreateThenDelete_SameCall_NoWorkerRead_DependsOnCreate`
- `UpdateType_AfterCreate_DependsOnCreate`

Task test command: `dotnet test TiaMcpServer.Tests --filter "FullyQualifiedName~PlcWorkingState|FullyQualifiedName~PlcWritePlanner|FullyQualifiedName~PlcGuardDefinitions"`. Expected: all pass.
Commit: `feat: preview plc type create and delete`

## Task 7: Verification, ledger and FakeWorker round trip

**Files**

- `TiaMcpServer/Plc/PlcVerificationPolicy.cs`, `PlcExecutionLedger.cs`
- `TiaMcpServer.FakeWorker/Plc/PlcWriteRoundtripScenario.cs`, and the `read_cross_references`
  handling in `TiaMcpServer.FakeWorker/Program.cs`
- Tests: `PlcWriteVerifierTests`, `PlcExecutionLedgerTests`, `PlcGuardedWriteMcpTests`, `PlcDirectApplyTests`

**Behavior**

- `HasReadBack` includes `create_type`, so the existing type re-export produces `contentHash`.
  `delete_type` is `Trusted`.
- The ledger matches `Type` targets for both operations through the existing `typePath` owner
  match. Add a case only if a test shows it is missing.
- FakeWorker:
  - Keeps an in-memory type set.
  - `create_type` returns the import outcome envelope.
  - `delete_type` removes the type.
  - `read_cross_references` with a `PlcType` target returns a scripted report.

**Tests**

- MCP round trips: create apply gives `contentHash`; delete dry run lists users and the guard;
  delete apply succeeds; delete of a missing type gives `target_not_found`.
- `read-only` denies both operations.
- Apply stops at the first failed item.

Task test command: `dotnet test TiaMcpServer.Tests --filter "FullyQualifiedName~PlcWriteVerifier|FullyQualifiedName~PlcExecutionLedger|FullyQualifiedName~PlcGuardedWriteMcp|FullyQualifiedName~PlcDirectApply"`. Expected: all pass.
Commit: `test: cover plc type create and delete round trips`

## Task 8: Live acceptance (gated)

Requires the user's authorization and a disposable project they name. Install the local build with
`scripts/install-local-tool.ps1` and restart the MCP server, because the plugin binary does not
follow repository rebuilds.

Cases, through the public `plc_write` (dry run, then apply):

- **Create:**
  - source and XML into the root, a folder and a unit;
  - the same name in another folder: source is refused before mutation, XML is refused natively;
  - a bare name is `validation_error`.
- **Delete:**
  - unused: zero users;
  - used by a DB, an FB and a nested UDT: three users listed, each user inconsistent after apply;
  - Committed-linked: deleted;
  - InWork-linked: `engineering_rejected`;
  - missing: `target_not_found`.
- **In one call:** create then delete with no worker usage read.

Record native and public outcomes separately, and time the delete dry run against the
pre-change `delete_block` dry run on the same project (`scripts/timing/`). The report goes to
`docs/superpowers/acceptance/reports/2026-12-XX-plc-type-create-delete-live.md`.

Run: the cases above. Expected: every case matches; inventory restored; project not saved.
Task test command: `grep -c "| pass" docs/superpowers/acceptance/reports/*plc-type-create-delete-live.md`. Expected: equals the case count.
Commit: `docs: add plc type create and delete live acceptance`

## Task 9: Documentation and prune

**Files**

- `docs/SupportedOperations/PLC_OPERATIONS_SUMMARY.md`: operations, guard, preview read, the
  source-route name check and its evidence
- the `plc_write` tool description
- operation counts in README/ARCHITECTURE where stated
- `docs/IMPROVEMENT_LOG.md`: the `delete_type` line becomes "done", and add a follow-up to remove
  the double export on type create/update
- the run journal goes to `docs/superpowers/acceptance/reports/inputs/` and is listed in its README

Then delete the spec, this plan and the evidence directory in a final `docs: prune working files`
commit.

Run: `python -I scripts/verify-docs.py --archive-tag docs-archive-2026-10-30`. Expected: 0 errors, 0 warnings after the prune.
Task test command: `git ls-files docs/superpowers/specs docs/superpowers/plans docs/superpowers/evidence | wc -l`. Expected: 0.
Commit: `docs: document plc type create and delete` then `docs: prune working files`
