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
- No README, AGENTS.md, `docs/` or spec edits before Task 9. The one exception is the Task 8
  acceptance report.
- Worker code is compiled into the tests against `TestSupport/TagSafetySiemensDoubles.cs`, not
  against `reference-stubs`. Use only types and members both of them provide, for example
  `PlcTypeGroup`, never `PlcTypeSystemGroup`.
- Same-type matching (Tasks 5–7) uses one rule, the one in `PlcExecutionLedger.MatchesRequest`.
  If both addresses are deterministic, they are the same type when the unit, the folders and the
  name are all equal under `Names`. If either address is a bare name, only the leaf names are
  compared. A device-name or software-name alias of the PLC counts as a different PLC.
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
- `TiaMcpServer.OpennessWorker/Openness/CrossReferences/CrossReferenceReader.cs`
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
- `PlcTypeAddress.Parse` throws `ArgumentException` for a blank or malformed path. Wrap it as
  `validation_error`, following `BlockWritePreflight.ParseAddress`.
- It resolves the type with `ResolveForExport`, the resolver `delete_type` uses at apply. A missing
  type stays `target_not_found`.
- It returns a leaf target: `LeafService` is the type's `CrossReferenceService`, and `Container` is
  null. A null service is `target_kind_unsupported`.
- `Canonical` echoes the caller's selector, as the HMI form does (`CrossReferenceTargetResolver.cs:117`);
  `ResolveForExport` has no canonical path outside an execution scope.
- D6: `ResolvedCrossReferenceTarget` gains `bool TopLevelOnly`, set only by `ResolvePlcType`;
  `CrossReferenceReader.ReadSource` (:303-325) then skips `source.Children`. Other forms and
  `Program.ReadCrossReferences` are unchanged.
- The public input schema is unchanged: it uses the separate `CrossReferenceTargetSelector`. The
  output schema gains an optional `target.plcType` property, as it gained `hmi` earlier.

**Tests**

- `PlcTypeSelector_WithPath_IsInvalidSelector`, `…WithMember_…`, `…WithHmi_…`
- `PlcTypeSelector_BlankTypePath_IsValidationError`
- `PlcTypeSelector_RoutesBeforePathResolution`: source pin that the `PlcType` branch precedes path
  validation and calls `PlcTypeTargetResolver.ResolveForExport`
- `PlcTypeSelector_SetsTopLevelOnly`, and a reader test that a `TopLevelOnly` target emits no
  child sources while the path form still does
- Register entry `CrossReferenceSelectorInfo.PlcType`

Run: `dotnet build TiaMcpServer.slnx -m:1 /p:UseTiaPortalReferenceStubs=true` (PowerShell). Expected: 0 errors.
Task test command: `dotnet test TiaMcpServer.Tests --filter "FullyQualifiedName~CrossReferenceTargetResolver|FullyQualifiedName~CrossReferenceReader|FullyQualifiedName~ConditionalMemberRegister"`. Expected: all pass.
Commit: `feat: add plc type target to cross-reference reads`

## Task 2: Shared cross-reference user collection

Move the report walk out of `HmiWritePlanner.ReadReferences` into one host helper both planners use.
HMI behavior must not change.

**Files**

- New: `TiaMcpServer/CrossReferences/CrossReferenceUsers.cs` (+ `<Compile Include>` in the test csproj)
- `TiaMcpServer/Hmi/HmiWritePlanner.cs`
- New test: `TiaMcpServer.Tests/CrossReferences/CrossReferenceUsersTests.cs`

**Interfaces**

- `public sealed record CrossReferenceUser(string Name, string TypeName, string? Path, IReadOnlyList<string> ReferenceTypes);`
  `ReferenceTypes` holds the distinct location reference types, sorted ordinally.
- `public static class CrossReferenceUsers`, with:
  - `public static IReadOnlySet<string> HmiTagUsers` (`UsedBy`)
  - `public static (IReadOnlyList<CrossReferenceUser> Users, bool Complete) Collect(CrossReferenceReport report, IReadOnlySet<string>? referenceTypes, bool includeChildSources)`
  - A null `referenceTypes` counts every reference type. Type deletes use it (D7): every
    reference on the type's own source is a user, and its reference types are shown.
- `Complete` uses today's HMI formula: `IsComplete && OmittedSourceCount == 0 && OwnerQueryCount == SuccessfulOwnerQueryCount`.
- `HmiWritePlanner` keeps `MaxReferenceQueries`; the PLC side needs no cap, because one call holds
  at most `OperationBatchRules.MaxItems` items, each with at most one read. `ReadReferences` calls `Collect(report, HmiTagUsers, includeChildSources: true)` and maps each user to `HmiReference(tag, …)`.

**Tests**

- `Collect_CountsOnlyListedReferenceTypes`: a reference whose locations are only `Uses` is excluded.
- `Collect_AllTypes_P8Shape`: the P8 shape (one FB `UsedBy`, a DB and a UDT `TypeInstance`) gives 3
  users with their reference types.
- `Collect_AllTypes_CountsUnlistedReferenceType`: an `Undefined` or `Assigns` location counts too.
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
- Tests: a new `TiaMcpServer.Tests/Worker/PlcTypeCreateDeleteSourceContractTests.cs`, a new
  behavioural `TiaMcpServer.Tests/Worker/PlcTypeCreateTests.cs` (on the Siemens doubles, like
  `PlcLibraryInstanceImporterTests`), `AccessModeTierTests`, `ReadOnlyModeTests`, the capability
  tests and `BlockUpdateOutcomeDecoratorTests`

**Interfaces**

- `public enum PlcTypeImportMode { Update, Create }`
- `public sealed record PlcTypeImportRequest(string TypePath, string Content, string Format, string? ExpectedContentHash, PlcTypeImportMode Mode);`
- `PlcTypeImporter.Import(ProjectBase project, PlcTypeImportRequest request) : (PlcTypeImportResultInfo Info, BlockImportResult Result)`, which replaces the five-parameter overload. `UpdateTypeContent` dispatch moves to it with `Mode = Update`.
- `ResolvedTypeTarget.ScopeTypeGroup : PlcTypeGroup` is the owning PLC's or unit's Types root (`TypeOwner.RootTypeGroup`), set by the resolver.
- `private static string? FindInScope(PlcTypeGroup root, string name)` returns the existing type's
  path or null. It walks every folder and compares type names with `OrdinalIgnoreCase`, not with
  `Types.Find`, whose case rule in Portal was never probed.
- `PlcWorkerDispatch.CreateType(WorkerRequest request) : WorkerResponse`. It requires `TypePath` and `Content`; `Format` defaults to `source`.

**Behavior (Create)**

- The address must be deterministic (`PlcTypeAddress.IsDeterministic`); otherwise
  `validation_error`.
- `ResolveForImport` must resolve the folder; a missing folder is `target_not_found`.
- The declared name must equal `address.TypeName` (ordinal), via `PlcTypeSourcePreflight.TryReadDeclaredName`.
- No hash check.
- Source format only (P2/P3 silent replacement):
  - `FindInScope(target.ScopeTypeGroup, name)` non-null is a `validation_error` naming the
    existing path. This also covers an existing type at the same path.
  - The check runs before `ExternalSourceScope.Create` and again inside
    `RecheckAfterRegistration`.
- XML (D8): no existence or scope check; `Types.Import(file, ImportOptions.None)`. Portal refuses a
  name that exists at the same path or elsewhere in the scope (P3/P4), and that refusal surfaces
  as `engineering_rejected`.
- `RequireCurrentTarget` splits into `RequireExistingTarget` (update, unchanged) and
  `RequireAbsentTarget` (source create: same group and source group, still absent; `state_changed` otherwise).
- `PlcTypeImportResultInfo.Operation = "create_type"`; execution target kind `Type`.
- `Program.cs`: add the `"create_type"` case, and decorate the access-denial branch exactly like
  `update_type_content` (default format `source`).
- Registration: `["create_type"] = ProjectMutation`; add it to `ProjectCapabilityCatalog`'s
  mutation list. `PlcWriteExecutionMethods` waits for Task 5, because
  `ExecutionMethodsAreExactlyThePublicPlcWritesAfterPatchResolution` needs it to match the catalog.

**Tests**

- Source pins:
  - The source scope check precedes `ExternalSourceScope.Create` and repeats in the recheck.
  - XML create uses `ImportOptions.None` and has no existence or scope check.
  - The update path still uses `ImportOptions.Override` and `RequireContentHash`.
- Policy: `create_type` is allowed in `read-write`/`full` and denied in `read-only`, and maps
  through `OperationFor`.
- Decorator: a `create_type` denial carries a not-started import outcome with format `source`.
- Behavioural (`PlcTypeCreateTests`):
  - A source collision anywhere in the scope, including a case variant, is refused before the
    source is registered; the mutation state is `none`.
  - A collision that appears after registration is refused, the source node is removed, and the
    mutation state is `possible`.
  - XML create records `ImportCalls == [None]`, also over an existing same-path type; update
    still records `[Override]`.
  - Creates into the root, a folder and a unit land at the requested path; a missing folder is
    `target_not_found`; a declared-name mismatch is `validation_error`.

Task test command: `dotnet test TiaMcpServer.Tests --filter "FullyQualifiedName~PlcTypeCreate|FullyQualifiedName~AccessModeTier|FullyQualifiedName~ReadOnlyMode|FullyQualifiedName~ProjectCapability|FullyQualifiedName~BlockUpdateOutcomeDecorator|FullyQualifiedName~PlcWriteServicesSourceContract"`. Expected: all pass.
Commit: `feat: add worker create_type`

## Task 4: Worker delete_type

**Files**

- New: `TiaMcpServer.OpennessWorker/Openness/Plc/PlcTypeMutationService.cs`
- New: `TiaMcpServer.Contracts/Plc/PlcTypeMutationResultInfo.cs`
- `Program.PlcDispatch.cs`, `Program.cs`, `OperationPolicyCatalog.cs`, `ProjectCapabilityCatalog.cs`, `PlcWriteExecutionInfo.cs`
- `TiaMcpServer.Tests.csproj`: `<Compile Include>` for the new worker file
- Tests: `PlcTypeCreateDeleteSourceContractTests.cs`, a new behavioural `PlcTypeDeleteTests.cs` (doubles), and the policy tests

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
- Registration is the same as in Task 3, for `delete_type`, again without `PlcWriteExecutionMethods`.

**Tests**

- Source pin: `MarkPossible` precedes `Delete` and resolution uses `ResolveForExport`.
- Behavioural (`PlcTypeDeleteTests`):
  - A refused `Delete` (`DeleteAction` throws) still leaves the mutation state `possible` and
    propagates the exception.
  - A missing type makes no `Delete` call.
  - Resolution works for a bare name and for a unit-scoped type.
- Policy and capability, as in Task 3.

Task test command: `dotnet test TiaMcpServer.Tests --filter "FullyQualifiedName~PlcTypeCreate|FullyQualifiedName~PlcTypeDelete|FullyQualifiedName~AccessModeTier|FullyQualifiedName~ReadOnlyMode|FullyQualifiedName~ProjectCapability"`. Expected: all pass.
Commit: `feat: add worker delete_type`

## Task 5: Host contract, client and invoker

**Files**

- `TiaMcpServer/Plc/PlcOperationCatalog.cs`, `PlcFormatNames.cs`, `PlcWorkerInvoker.cs`,
  `PlcPayloadContract.cs`, `PlcWriteExecutionContract.cs`, `PlcOperationRequest` (wherever it is declared)
- `TiaMcpServer/Worker/OpennessWorkerClient.Plc.cs`
- `TiaMcpServer.Contracts/Plc/PlcWriteExecutionInfo.cs` (`PlcWriteExecutionMethods`, both operations)
- New: `TiaMcpServer/Plc/PlcTypeKey.cs` (+ `<Compile Include>` if not globbed)
- Tests: `PlcOperationCatalogTests`, `PlcWriteInvokerTests`, `PlcWritePayloadContractTests`, `PlcWriteExecutionContractTests`, a new `PlcTypeKeyTests`

**Interfaces**

- `Specs["create_type"] = Write(new[] { "typePath", "content" }, new[] { "format" })`
- `Specs["delete_type"] = Write(new[] { "typePath" }, Array.Empty<string>())`
- `OpennessWorkerClient.CreateTypeAsync(string typePath, string content, string? format) : Task<WorkerCallResult>`
- `OpennessWorkerClient.DeleteTypeAsync(string typePath) : Task<WorkerCallResult>`
- `PlcWriteExecutionContract`: both operations map to kind `Type`.
- `PlcPayloadContract.DecodeWrite`:
  - `create_type` decodes like `update_type_content`: it requires `BlockImportOutcome` and gives a `PlcTypeImportResult`.
  - `delete_type` decodes `PlcTypeMutationResultInfo`.
- `public static class PlcTypeKey { public static bool SameType(string earlierTypePath, string laterTypePath); }`
  applies the same-type rule from the global constraints, with the PLC segment compared under `Names`.

**Behavior**

- `ValidatePaths` gives `create_type` a deterministic `typePath` rule (a bare name is
  `validation_error`). `delete_type` keeps the plain parse.
- `PlcFormatNames` gives `create_type` the `source` default.
- Catalog sequence validation, next to the existing `create_block` check
  (`PlcOperationCatalog.cs:536-549`), uses `PlcTypeKey.SameType` and refuses with
  `validation_error`:
  - `update_type_content` of a type created earlier in the call, with the block wording ("no
    content hash can exist for it");
  - a second `create_type` of a type created earlier in the call and not deleted since;
  - a second `delete_type` of a type deleted earlier in the call and not created since.

**Tests**

- Operation count 17; required and optional fields.
- `CreateType_BareName_IsValidationError`; `DeleteType_BareName_IsAccepted`; `CreateType_DefaultFormatIsSource`.
- `UpdateType_AfterCreateSameCall_IsValidationError` (also through a bare-name alias),
  `CreateType_Twice_IsValidationError`, `DeleteType_Twice_IsValidationError`,
  `CreateDeleteCreate_SameType_IsAccepted`.
- `PlcTypeKey`: deterministic against deterministic, bare against deterministic, case variants,
  and different units.
- `ExecutionMethodsAreExactlyThePublicPlcWritesAfterPatchResolution` passes.
- Invoker dispatch for both operations.
- Payload contract decode and reject: wrong shape gives `protocol_error`, and nothing is echoed.

Task test command: `dotnet test TiaMcpServer.Tests --filter "FullyQualifiedName~PlcOperationCatalog|FullyQualifiedName~PlcWriteInvoker|FullyQualifiedName~PlcWritePayloadContract|FullyQualifiedName~PlcWriteExecutionContract|FullyQualifiedName~PlcTypeKey"`. Expected: all pass.
Commit: `feat: add create_type and delete_type to plc_write contract`

## Task 6: Preview (working state, planner, guard)

**Files**

- `TiaMcpServer/Plc/PlcWorkingState.cs`, `PlcWritePlanner.cs`, `PlcGuardDefinitions.cs`, `PlcWriteModels.cs`
- Tests: `PlcWorkingStateTests`, `PlcWritePlannerTests`, `PlcGuardDefinitionsTests`

**Interfaces**

- `public sealed record PlcReference(string Name, string TypeName, string? Path, IReadOnlyList<string> ReferenceTypes);`
- `public sealed record PlcTypeUsers(int Total, bool Complete, IReadOnlyList<PlcReference> Listed);`
  `Listed` holds at most `PlcTypeUsers.MaxListed = 50` entries. The omitted count is
  `Total - Listed.Count`.
- `PlcRemoval` gains a last member, `PlcTypeUsers? Users`, marked
  `[property: JsonIgnore(Condition = WhenWritingNull)]`. Other removals pass null, so
  `delete_block` and `delete_block_group` effects gain no key. Append `typeof(PlcRemoval)` to
  the host list in `ConditionalMemberRegisterTests` (:147-156) and add the entry.
- `PlcGuardDefinitions.DeletesType = "plc_deletes_type"` (Info).
- `PlcWorkingState`:
  - Type touches join the existing touch records: `create_type` and `delete_type` record their
    `typePath`. `LastTouchedBy` gains a `Type` arm that matches earlier type touches with
    `PlcTypeKey.SameType`. It must no longer fall through to `_ => Array.Empty<string>()`.
  - Public `bool CreatedInCall(string typePath)`: an earlier `create_type` of the same type with no
    `delete_type` since.
- `PlcWritePlanner`: `private async Task<ItemOutcome> ResolveTypeUsageAsync(PlcOperationRequest item, PlcWorkingState state, PlcWriteEffect effect, IReadOnlyList<FiredGuard> guards)`.

**Behavior**

- `NeedsTree` is unchanged.
- `create_type` effect: target `Type` at the planned deterministic path, changes `name: null → leaf`
  and `format`. No reads.
- `delete_type` effect from the working state: target `Type`, no guard yet. Its `dependsOn` comes
  from `LastTouchedBy`, so it names an earlier `create_type` of the same type.
- The planner calls `ResolveTypeUsageAsync` after `state.Resolve` for `delete_type`:
  - If the type was created in this call: no worker call, `Users = (0, true, [])`, and the
    guard with zero users.
  - Otherwise call `ReadCrossReferencesAsync(selector: { PlcType = { TypePath } }, AllObjects, null)`,
    decode it with `CrossReferencePayloadContract.Decode`, and run
    `CrossReferenceUsers.Collect(report, referenceTypes: null, includeChildSources: false)`.
  - Failures follow `CheckExport` (`PlcWritePlanner.cs:344-368`): `target_not_found` and
    `target_ambiguous` become the item's error, and any other worker failure fires
    `plc_state_unverifiable` with `Users` null. A decode failure is `protocol_error`.
  - Incomplete evidence fires `plc_state_unverifiable` alongside the info guard.
- Guard text with users: "Deleting type '{path}' removes it; {n} objects reference it directly
  and are left inconsistent; the effect lists them." With incomplete evidence: "at least {n}". With
  zero users: "Deleting type '{path}' removes it."
- Apply never plans (`PlansBeforeApply => false`): the usage read is dry-run only.

**Tests**

- `CreateType_Effect_PlannedPathNoReads`
- `DeleteType_NoUsers_InfoGuardOnly`, `DeleteType_ThreeUsers_ListedInRemoval` (P8 shape)
- `DeleteType_Incomplete_FiresStateUnverifiable_AtLeastWording`
- `DeleteType_TargetNotFound_IsItemError`, `DeleteType_OtherWorkerFailure_FiresStateUnverifiable`
- `CreateThenDelete_SameCall_NoWorkerRead_DependsOnCreate`, also with a full-path create and a
  bare-name delete
- `CreateDeleteCreateDelete_SecondDeleteReadsNoWorker`
- `DeleteType_ManyUsers_ListCapped_EffectKept`: 300 users give `Total = 300`, 50 listed, and
  `PlcWritePayloadBudget` keeps the effect.
- `DeleteBlock_Effect_HasNoUsersKey`

Task test command: `dotnet test TiaMcpServer.Tests --filter "FullyQualifiedName~PlcWorkingState|FullyQualifiedName~PlcWritePlanner|FullyQualifiedName~PlcGuardDefinitions|FullyQualifiedName~PlcWritePayloadBudget|FullyQualifiedName~ConditionalMemberRegister"`. Expected: all pass.
Commit: `feat: preview plc type create and delete`

## Task 7: Verification, ledger and FakeWorker round trip

**Files**

- `TiaMcpServer/Plc/PlcVerificationPolicy.cs`, `PlcExecutionLedger.cs`
- `TiaMcpServer.FakeWorker/Plc/PlcWriteRoundtripScenario.cs`: new cases in its method switch
  (~:775), including `read_cross_references`. The precedent is
  `TiaMcpServer.FakeWorker/Hmi/HmiWriteRoundtripScenario.cs:139`.
- `TiaMcpServer/Plc/PlcWriteDomain.cs` (apply refusal)
- Tests: `PlcWriteVerifierTests`, `PlcExecutionLedgerTests`, `PlcGuardedWriteMcpTests`, `PlcDirectApplyTests`

**Behavior**

- `HasReadBack` includes `create_type`, so the existing type re-export produces `contentHash`.
  `delete_type` is `Trusted`.
- The ledger matches `Type` targets for both operations through the existing `typePath` owner
  match. Add a case only if a test shows it is missing.
- `PlcExecutionLedger.EarlierCreatedType(PlcOperationRequest item) : PlcWriteExecutionTargetInfo?`
  mirrors `EarlierCreatedBlock` for `update_type_content`. `PlcWriteDomain.MutateAsync` refuses
  with it the way it does for blocks, which catches aliases the catalog check cannot see.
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
- `UpdateType_AfterCreateViaAlias_RefusedAtApply`
- An InWork-linked `delete_type` apply reaches the worker, with no library guard (pattern:
  `PlcLibraryInstancePreviewTests.InWorkDeletionApplyReachesWorkerInsteadOfLibraryGuard`).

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
  - the same name at the same path: source is refused before mutation, XML gives `engineering_rejected`;
  - a name that differs only in case, in another folder;
  - the same name in a second unit (unprobed; use a project with two units);
  - a missing folder; a declared name that does not match;
  - a bare name is `validation_error`.
- **Delete:**
  - unused: zero users;
  - used by a DB, an FB and a nested UDT: three users listed, each user inconsistent after apply;
  - used by a tag-table tag, an Array-of-UDT member and an FC parameter: each listed, and its
    reference type recorded;
  - a unit-scoped type with users;
  - by bare name; ambiguous across two PLCs: `target_ambiguous`;
  - Committed-linked: deleted;
  - InWork-linked: `engineering_rejected`;
  - missing: `target_not_found`.
- **In one call:** create then delete with no worker usage read.
- **Multiuser:** one create and one delete on a local session if provided; otherwise record it as unverified.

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
- the `plc_write` tool description; the sentence "Creates are not checked for collisions before
  mutation" gains the source `create_type` exception
- operation counts in README/ARCHITECTURE where stated
- `docs/IMPROVEMENT_LOG.md`: the `delete_type` line becomes "done", and add a follow-up to remove
  the double export on type create/update
- the run journal goes to `docs/superpowers/acceptance/reports/inputs/` and is listed in its README

Then delete the spec, this plan and the evidence directory in a final `docs: prune working files`
commit.

Run: `python -I scripts/verify-docs.py --archive-tag docs-archive-2026-10-30`. Expected: 0 errors, 0 warnings after the prune.
Task test command: `git ls-files docs/superpowers/specs docs/superpowers/plans docs/superpowers/evidence | wc -l`. Expected: 0.
Commit: `docs: document plc type create and delete` then `docs: prune working files`
