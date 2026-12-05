# PR6 write milestone acceptance

The matrix covers 63 operations across 11 tools. It distinguishes PR6 offline contract evidence from
prior V21 candidate observations. Live qualification of the PR6 artifacts is unexecuted, pending
authorization and confirmation of disposable fixtures and destinations. No Portal operation,
source-project observation, artifact comparison, or fixture restoration was performed for this report.

## Candidate and catalog checks

- The implementation workspace started clean on `main` at reviewed baseline `cc60592c`. The latest
  local release tag was `v4.5.0`. Lifecycle moves to contract `2.0`. Library stays on `2.0` and
  PLC, Network, HMI and VCI stay on `3.0`.
- The row keys match [Project tool registrations](../../../../TiaMcpServer/Tools/ProjectWriteTools.cs),
  [Library write methods](../../../../TiaMcpServer.Contracts/Library/LibraryWriteMethods.cs),
  [PLC operations](../../../../TiaMcpServer/Plc/PlcOperationCatalog.cs),
  [Network operations](../../../../TiaMcpServer/Network/NetworkOperationCatalog.cs),
  [HMI operations](../../../../TiaMcpServer/Hmi/HmiWriteCatalog.cs) and
  [VCI operations](../../../../TiaMcpServer/Vci/VciWriteCatalog.cs). The counts are 6, 22, 15, 5, 9 and 6.
  Twelve rows independently trigger a read-write confirmation. The other 51 do not. A Library
  batch inherits the confirmation policy of its global lifecycle items. Every row has a descriptive
  preview and a full-mode direct path.
- The frozen PLC candidate precedes the occupied singleton OB preview advisory in `7e1f1389`.
  The frozen Network candidate precedes the recovery reserve and nested identity key changes in
  `e6ea60e6`, and apply-shape admission in `5ba69161`. HMI and VCI domain code match their frozen
  candidate baselines. The shared pipeline changed during the Network and VCI rollouts, including
  preview/apply budget handling and an early bound-validation return. PR6 adds direct admission after
  bound validation. Lifecycle alone supplies admission observations through that hook. Current offline
  regressions exercise the integrated paths, including the four domains with earlier native evidence.
- `compile_check` remains outside the 63 rows. `StandaloneCompileToolTests.BoundCompile_DispatchesOnlyCompileCheck`
  exercises direct dispatch in both writable modes and `CompilationOutcome_RetainsTheTypedReport`
  checks the typed result. Preview references are outside PR6.

### Offline execution

- Candidate implementation `f7272124` was built with .NET SDK `10.0.404` and V21 reference stubs.
  The default restore exited without diagnostics in this workspace. The serialized restore
  (`dotnet restore TiaMcpServer.slnx -m:1 --disable-parallel`) succeeded, and the serialized stub
  build succeeded with zero errors and nine existing nullable warnings.
- The focused run passed 1,921 tests with zero failures or skips. It covers the named lifecycle,
  binding, Library, direct execution, partial outcome and compilation cases below.
- `dotnet test TiaMcpServer.Tests --no-build --filter 'Category!=Packaging'` passed 9,852 tests
  with zero failures or skips. The repository documentation verifier and `git diff --check`
  passed. The host assembly and deployed worker executable were hashed for the offline stub
  build. The installed-reference artifact freeze belongs to the pending live run.

### Reading the matrix

Each row uses the preview, execution, runtime verification and audit contract described for its
domain. A prior candidate cell names the source and the case or recorded case title. Operations
sharing a case were exercised in the same recorded scenario. Those observations qualify only the
named artifact and fixture. Fresh native observation is separate from product runtime verification.

All domains audit the delivered canonical response text and its SHA-256, with actual item disposition.
Preview and pre-admission refusal use `none/not_requested`. An accepted full apply uses
`policy/not_requested`. A read-write apply without a confirmation uses `none/not_requested`. A
prompting call records `client` and the observed confirmation outcome. Guard satisfaction is recorded
independently. A delivery omission can fail delivery while preserving known execution and verification.

## Project lifecycle (6)

**Modes and checks.** All tools are available in full and read-write. Preview retains typed effects
and guard descriptions, including a successful preview that exposes a block guard. Read-write makes
one elicitation request, requires `accept` with boolean `confirm:true`, then compares fresh
consequences and guards before dispatch. Direct full apply returns `effects:null` and runs only
the admission observations in the rows. Full admission block and protocol refusals also return
`effects:null`. The worker retains its adjacent owner and capability checks. A successful typed
projection triggers one fresh basic status verification. An attempted failure, including a dispatch
that returns `NotSent` or a sent worker refusal before native mutation, remains a typed applied
failure. The audit for a refused direct admission contains a skipped item without duration,
planning target, preconditions or resolved operation.

**Offline evidence for all rows.** `LifecycleGuardedContractTests.Full_Lifecycle_RejectsPlannerEntry`
excludes both planner hooks independently. `LifecycleMcpProtocolTests.Full_Lifecycle_MutatesWithoutElicitationAndVerifiesAfterMutation`
covers the full policy, exact mutation and verification read. `ReadWrite_LifecycleAccept_Mutates`
checks one prompt and the fresh comparison path. The lifecycle protocol and preview suites cover
decline, cancel, unsupported elicitation and mutation-free previews.

`LifecycleIdentityContinuityTests.RebindingLifecycle_CoherentWrongDestinationFailsBeforeBindingPublication`
exercises internally consistent wrong open, create and save-as envelopes and former-binding
invalidation. `RebindingLifecycle_CoherentRequestedDestinationPublishesActualPath` is the coherent
positive control. `WrongDestination_IsTypedAppliedFailureWithoutVerificationRead` checks the MCP
failure form. `LocalSessionLifecycleProtocolTests.VerifiedSameAlsReuse_PreservesOwnerBindingAndProvenance`
checks the local positive control. `WriteExecutionTests.FullDirectApply_PreparationRunsInsideLeaseAndControlsAdmission`
and `FullDirectApply_CancelledPreparationIsAuditedWithoutDispatch` exercise shared admission and
refused audit disposition independently of the project rules.

The lifecycle protocol adds `BoundLifecycleOpener_UsesModeSpecificPreparation`,
`ReadWrite_AcceptedConfirmation_RefusesChangedConsequences` and
`ReadWrite_ConfirmationRequiresLiteralTrueBoolean`. `Full_StaleOwnerRefusal_ReflectsWhetherMutationWasDispatched`
distinguishes a no-save archive preparation refusal from an identity refusal at dispatch.
`Full_CreateNotSent_StillReportsAnAttemptedResult` checks the other attempted-failure path.
`OccupiedLifecycleDestination_PreviewsBlockButFullApplyDoesNotDispatch` tests both occupied
destination shapes and `Full_NoSave_UnknownDirtyStateFailsInDirectPreparation` pins fail-closed
admission. `Full_ArchiveInsideSourceFolder_BlocksBeforeSaveOrArchive` and
`Full_CloseWithoutSaveModified_ExecutesWithPolicyGuard` cover source preservation and explicit
discard. `LargeResponse_PreservesExecutionTruthAndDisclosesAnyOmission` checks bounded delivery.
`LocalSessionCapabilityTests.LocalSave_ConfirmsByModeAndVerifiesSameOwner` and
`WriteSafetyLeaseConcurrencyTests.ConcurrentLifecycleCalls_SecondObservesTheFirstVerifiedStateInsideTheLease`
cover local save and lease continuity.

The six full protocol contract tests failed on `1.0` on the unchanged lifecycle baseline. The three
wrong-destination tests also failed before the client fix because the worker client accepted the
coherent success envelope. The shipped acceptance tests protect both regressions independently.

Prior candidate references are [standalone lifecycle `3bb504b4`](2026-10-03-lifecycle-tiers-bind-project-live-validation.md#full-mode-lifecycle-matrix),
[local open `3772edad`](2026-10-08-multiuser-pr4-live-verification.md) and
[local save `52e2c49`](2026-10-09-multiuser-pr6-live-verification.md#results).

| Tool | Operation | Scope and read-write confirmation | Direct admission and representative refusal | Runtime verification | Prior candidate |
| --- | --- | --- | --- | --- | --- |
| `open_project` | `open_project` | Standalone or supported ALS destination, one confirmation | Exact existing file, force-rebind permission and source continuity. A cross-destination open uses `probe_open_project_rebind` to protect dirty owned or unpreservable borrowed sources. Wrong returned destination fails before binding publication. | Fresh exact AP21 or AMC21 owner. ALS also requires exact provenance and worker ownership, with continuous owner for same-ALS reuse. | `3bb504b4` open row, clean owned rebind. `3772edad` L01/L03/L07/L12, scoped local opens and reuse. |
| `create_project` | `create_project` | Standalone destination, one confirmation | Exact parent/name and context. Existing file or directory blocks with `target_exists` before dispatch. A coherent success outside the requested directory is rejected. | Actual created AP21 lies within requested directory and fresh bound status matches the typed owner. | `3bb504b4` create row, after owned close. |
| `save_project` | `save_project` | Bound standalone or local, one confirmation | No descriptive source read in full. Adjacent identity check can reject a stale owner before Save. For local, invokes `LocalSession.Save()` with no Project Server update or check-in. | Same owner remains open and clean. | `3bb504b4` save row. `52e2c49` save row on cold-adopted Multiuser and Exclusive sessions. |
| `save_project_as` | `save_project_as` | Bound standalone, one confirmation | Requires `rebind:true`. Occupied target blocks. Outside-directory success is rejected before adopting the returned binding. | Fresh owner matches the accepted actual copy within the requested directory. | `3bb504b4` save-as row, verified copy binding. |
| `archive_project` | `archive_project` | Bound standalone, one confirmation | Normalize path/mode and protect the source tree through `ArchiveDirectoryGuard`. Strict dirty-state probe only without save first. Worker rechecks containment before Save and owner again before Archive. | Typed archive result and same open owner. Archive bytes are independent evidence. | `3bb504b4` archive row, clean compressed archive with data discard. |
| `close_project` | `close_project` | Bound standalone, one confirmation | No-save branch verifies dirty state and acknowledges `discards_unsaved_changes` by policy in full. Unknown state fails closed. Adjacent checks precede Close, including a new identity check after any Save. | Fresh status confirms the owner is closed and no project is bound. | `3bb504b4` close row, clean and dirty discard. |

## Library (22)

**Modes and checks.** `Global` uses an exact Portal-scope target under verified standalone or
local-session binding. `Project` requires standalone binding. Any project Library side or PLC
operation uses the project route. Preview retains planned typed effects and guards. Full and
read-write content-only apply return `effects:[]`. Read-write batches with a global lifecycle item
plan, ask once, and compare the fresh plan after acceptance. A newly opened, created or retrieved
global handle can be used by a later item in direct apply. The planned path requires another call for
that handle. The current Library contract describes an earlier folder creation through
`createdByItem` and resolves the dependency beside native mutation. The private implementation plan's
assumption of a host replan for dependent folders differs from that established behavior. The
offline test exercises the existing worker-side check and a late block that preserves the completed
prefix, skips the suffix and issues no further prompt. [Library staging decision](../../../adr/0017-library-writes-apply-without-planning.md)

**Runtime verification and offline evidence.** Completed items use `trusted` or `superseded` from
typed receipts and failure evidence, with existing selector fallbacks. A failed or skipped item gets
no entry. An earlier success can be superseded by later possible mutation. There is no verification
read-back RPC. All rows use `LibraryWriteMcpTests.Apply_UsesCatalogOrderWithoutPlanningOrVerificationRpc`
and `LibraryGuardedWriteDomainTests.Apply_AllRowsRejectPlannerEntry`. The former checks exact worker
dispatch and the latter rejects either planning hook. Both groups cover full mode for 22 rows and
read-write content-only for 16. `Preview_AllCatalogRowsDescribeEffectsWithoutPromptOrMutation`
checks all 22 previews. `ReadWrite_LifecycleCall_PromptsOnce_AuditUser` and
`ReadWrite_MixedLifecycleAndContent_PromptsOnce` cover individual and mixed confirmations.
`ReadWrite_PlannedFolderDependency_LateGuardStopsRemainingItems` and
`ReadWrite_ChangedConsequencesOrGuards_RefusesBeforeLibraryMutation` cover late refusal and pre-dispatch
drift. `Apply_TypedFailureKeepsCompletedPrefixAndSkipsSuffix` checks ordered partial progress,
verification and canonical audit. `CapabilityOperations_ProjectItemOnLocalSession_RefusedBeforeAnyMutation`
pins initial capability denial. `LibraryWriteBudgetTests.ResultOmissionPreservesExecutionAndVerificationTruth`
covers delivery omission. Runtime stages validate the exact Library identity and selected target
as specified by the [Library reference](../../../SupportedOperations/LIBRARY_OPERATIONS_SUMMARY.md#writes-library_write).

The established fatal release case is `77c25089` T7Z in the
[native write probes](2026-11-06-library-write-native-probes.md). Creation-author admission has
separate provenance in `2d2f7125` A4 and the attached repeat from
[native metadata probes](2026-11-08-library-metadata-native-probes.md). Offline
`LibraryTypeContractTests.VersionRules_Rejects000AndNonNumeric`,
`LibraryWriteMethodsTests.AuthorAdmission_SharedHostAndWorkerRules` and
`LibraryWriterTests.AuthorAdmission_RefusesUnsafeValuesBeforeNativeCalls` cover those boundaries.
No native crash case was repeated.

Prior candidate references are [original writes `e1a6daa8`](2026-11-07-library-write-live-verification.md#verdicts),
[type writes `38bee830`](2026-11-08-library-types-live-verification.md#operation-and-selector-cases)
with later global preview cases at `d7b89c50),
[metadata author `3a9f437c`](2026-11-09-library-metadata-pr-a-live-verification.md#live-matrix) and
[metadata writes `8bb495f1`](2026-11-09-library-metadata-pr-b-live-verification.md#acceptance-matrix).

| Tool | Operation | Scope and read-write confirmation | Retained execution check and representative failure or partial state | Prior candidate |
| --- | --- | --- | --- | --- |
| `library_write` | `create_global` | Global, one confirmation | Directory/name and bounded explicit creation author. Invalid author is refused before dispatch. A post-create metadata failure can retain the created library identity. | `e1a6daa8` G6, actual chosen path. `3a9f437c` full-live/005–007, exact author and fresh inspection. |
| `library_write` | `open_global` | Global, one confirmation | Exact AL21 path and requested mode. Native determines reopen behavior. Ambiguous later name lookup requires a path. | `e1a6daa8` O1/G13/SEL, open, same-mode reopen and ambiguous-name control. |
| `library_write` | `retrieve_global` | Global, one confirmation | Exact ZAL21 source, requested destination and mode. Invalid input stops before attempting retrieval. | `e1a6daa8` G6, read-only archive retrieval and actual library path. |
| `library_write` | `save_global` | Global, one confirmation | Exact user library. Decline preserves dirty state and skips dispatch. | `e1a6daa8` G13/DE, successful save and decline. `8bb495f1` save-close-reopen and persistence inspection. |
| `library_write` | `close_global` | Global, one confirmation | Explicit save or discard. Save only when dirty. `LibraryWriterTests.CloseSave_CloseThrowsAfterSave_OutcomeSavedTrue` pins the typed partial failure. | `e1a6daa8` G9/G8/CS/FM, discard, clean read-only and dirty save cases. |
| `library_write` | `archive_global` | Global, one confirmation | Exact user library and normalized ZAL21 destination. Ordered failure retains earlier completed items. | `e1a6daa8` G13/G6, archive file existence and later retrieval. |
| `library_write` | `create_folder` | Global or project, batch policy | Resolve current parent and kind. Call-level scope denial precedes any item dispatch. Earlier created folder is eligible for later item lookup. | `e1a6daa8` C1/LS, both scopes and local project-capability denial. |
| `library_write` | `delete_folder` | Global or project, batch policy | Resolve current folder. Planner inventories descendants and warns of deletion. Missing target refuses the item. | `e1a6daa8` F5/LS, recursive and local global-only delete. |
| `library_write` | `create_master_copy` | Project, batch policy | Exact PLC source and destination, case-insensitive collision and returned-name verification. A collision preserves the existing copy. | `e1a6daa8` C1/M1/M1c, both Library targets and case-only collision preview. |
| `library_write` | `copy_master_copy` | Global or project, batch policy | Resolve both copies and containers, reject collision and report native name drift. A failed copy can leave an applied prefix. | `e1a6daa8` CP, project/global copies. `38bee830` Master-copy collision after progress. |
| `library_write` | `instantiate_master_copy` | Project, batch policy | Exact source and PLC composition. Native `ThrowIfExists` refuses occupied placement. | `e1a6daa8` I1/M5, placed FC and duplicate native refusal. |
| `library_write` | `delete_master_copy` | Global or project, batch policy | Resolve exact current copy before native Delete. A missing copy fails the item. | `e1a6daa8` I1, deletion after placement. |
| `library_write` | `create_type` | Project, batch policy | Plain source, library-wide name and owned export. Transaction checks linkage and rolls back failed conversion. | `38bee830` Full mode, Create FB/FC/UDT, Linked source with different name. |
| `library_write` | `create_type_version` | Project, batch policy | Linked instance, fresh complete XML hash and explicit in-work replacement. Stale input prevents import. Report the test instance Portal actually chose. | `38bee830` Content-version and discard cases, stale hash and compilation/read-back. |
| `library_write` | `release_type_version` | Project, batch policy | Exact in-work version, increasing release number and scoped author rule. Native decides dependency refusal. The fatal reserved-number boundary is covered offline. | `38bee830` Release without number, Release checks and Release native refusal. `77c25089` T7Z native probe. |
| `library_write` | `set_default_type_version` | Global or project, batch policy | Exact version number or GUID and native `SetAsDefault`. Receipts retain both defaults. | `38bee830` Set default and Set default native refusal. |
| `library_write` | `synchronize_type` | Global or project, batch policy | Exact source/destination, native dependency and update choice. Self-sync refusal retains typed engineering evidence. | `38bee830` Synchronize and Synchronize native refusal. |
| `library_write` | `instantiate_type_version` | Project, batch policy | Resolve source version and PLC placement. Receipt uses actual instance path and may report a native suffix. | `38bee830` Instantiate and Instantiate native refusal. |
| `library_write` | `delete_type` | Global or project, batch policy | Exact type. Preview inventories dependencies. Native refusal can leave held dependencies. | `38bee830` Delete whole type, unused global type and instance/master-copy refusal. |
| `library_write` | `delete_type_version` | Global or project, batch policy | Exact version and committed delete or explicit in-work discard. Identify containing type deletion when it occurs. | `38bee830` Delete version, native refusals and in-work discard cases. |
| `library_write` | `set_comments` | Global, batch policy | Exact cultures, exclusive transaction and before/after state. Read-only refusal carries typed metadata. Commit or disposal failure can leave state unknown. | `8bb495f1` exact text, explicit clear, readonly-comment and readonly-after-comment. |
| `library_write` | `set_languages` | Global, batch policy | Exact cultures and transaction verification. Repeat activation is idempotent. Inspect before retry after unknown transaction outcome. | `8bb495f1` repeat-languages, readonly-language and readonly-after-language. |

## PLC (15)

**Modes and checks.** Bound standalone and local-session roots are eligible. Full and read-write
use direct apply and `effects:[]`. Preview retains effect, collision and deletion descriptions.
Apply observes exact current owner and target, original caller order, first-failure stop and no
rollback. Content verification uses fresh whole-export hash and optional bounded read-back after
applicable shared compilation. Completed non-content work uses `trusted` or `superseded`. Confirmed
no-mutation failures do not supersede earlier success. A failure with possible mutation can supersede
it. Patch audit records the original request and the exact attempted resolved input.

**Offline evidence for all rows.** `PlcDirectApplyTests.EveryWriteOperation_AppliesWithoutDescriptivePlanning`
uses independent forbidden planner and replanner hooks in both writable modes.
`PatchPreparationRefusal_IsOrderedItemFailureAndRetainsAppliedPrefix` and
`LiveL10_SecondItemCollides_FirstAppliedSecondRejectedThirdSkipped` pin representative ordered
failure behavior. Tests with `Live` in their name replay scripted outcomes offline.

The prior candidate is [PLC `09a280f8`](2026-11-29-plc-direct-apply-live-verification.md#scoped-live-results).
It exercised positive controls for all 15 operations on the recorded standalone target.

| Tool | Operation | Scope and read-write confirmation | Retained execution check and representative failure or partial state | Prior candidate |
| --- | --- | --- | --- | --- |
| `plc_write` | `update_block_logic` | Standalone or local, none | Resolve the exact block and verify a fresh complete same-format hash. Import or generation failure can leave typed partial work, with fresh export used when eligible. | `09a280f8` Block content, Later stale hash and Source-generation failure after a committed prefix. |
| `plc_write` | `patch_block_logic` | Standalone or local, none | Full-export hash precedes unique, nonoverlapping anchors. XML scope is the authoritative document. Refused preparation has no mutation dispatch or read-back. | `09a280f8` Block content and Later invalid patch anchor. |
| `plc_write` | `update_type_content` | Standalone or local, none | Exact type and fresh same-format hash. Type postcondition compiles the whole PLC before fresh export. Compile or re-export failure fails verification. | `09a280f8` PLC types, XML/source replacements and fresh member inspection. |
| `plc_write` | `create_block` | Standalone or local, none | Exact owner and observed native identity. Occupied singleton advisory is preview evidence. Whole-PLC compile owns multiplicity diagnostics. | `09a280f8` Blocks and groups and Occupied singleton, native OB creations followed by multiplicity error. |
| `plc_write` | `delete_block` | Standalone or local, none | Exact block identity. Preview describes consequences. A native refusal can leave the block linked while changing its export hash. | `09a280f8` Blocks and groups and InWork library-instance deletion. |
| `plc_write` | `create_block_group` | Standalone or local, none | Exact owner and parent hierarchy. Later item can resolve the created parent. Absent parent stops the item. | `09a280f8` Blocks and groups, nested group then child. |
| `plc_write` | `delete_block_group` | Standalone or local, none | Exact group hierarchy. Descendant inventory describes preview, and observed scope can supersede earlier content evidence. | `09a280f8` Blocks and groups, containing group delete superseded earlier content. |
| `plc_write` | `create_tag_table` | Standalone or local, none | Exact PLC and folder. Later items use the table returned by native creation. | `09a280f8` Tables, tags and constants, table then member. |
| `plc_write` | `delete_tag_table` | Standalone or local, none | Exact table. Descendant warning in preview and verification of prior item supersession when applicable. | `09a280f8` Tables, tags and constants, table delete and separate read-write sequence. |
| `plc_write` | `create_tag` | Standalone or local, none | Exact table, native type and address acceptance. Later refusal can leave possible mutation. | `09a280f8` Tables, tags and constants, created tag and later edits. |
| `plc_write` | `update_tag` | Standalone or local, none | Exact tag and rename read-back before further setters. An ignored rename returns `postcondition_failed`. | `09a280f8` Tables, tags and constants and Native rename refusal. |
| `plc_write` | `delete_tag` | Standalone or local, none | Exact table and tag. Missing target fails the item and stops later work. | `09a280f8` Tables, tags and constants, tag deletion. |
| `plc_write` | `create_user_constant` | Standalone or local, none | Exact table and native type/value checks. Native creation can leave partial work if later stages fail. | `09a280f8` Tables, tags and constants, created constant. |
| `plc_write` | `update_user_constant` | Standalone or local, none | Exact constant. Old value is descriptive. Applied change can survive later item failure. | `09a280f8` Later stale hash and Later invalid patch anchor, constant update retained. |
| `plc_write` | `delete_user_constant` | Standalone or local, none | Exact table and constant. Absent or ambiguous target stops the item. | `09a280f8` Tables, tags and constants, member deletion. |

## Network (5)

**Modes and checks.** Bound standalone and local-session roots are eligible. Preview uses one
hardware snapshot. Apply uses live target and dependency checks and `effects:[]`. The item outcome
can identify settings applied before refusal. Verification uses `trusted` or `superseded`, including
connection/subnet effects on earlier device work. Hardware compilation is separate evidence.

**Offline evidence for all rows.** `NetworkGuardedWriteMcpTests.Apply_AllFiveOperations_SkipsDescriptiveHardwareRead`
checks exact mutation trace in both writable modes.
`Preview_AllFiveOperations_UsesOneSnapshotWithoutMutation` pins the preview path.
`LiveL11c_RejectedSubnetConnection_StopsItemWithAppliedSubset` and
`LiveL13_SecondItemRejected_FirstAppliedSecondTypedThirdSkipped` test partial subsets and ordered
stop. `NetworkGuardedWriteBudgetTests` and `NetworkMutationVerificationTests` cover recovery reserve,
admission shape and nested supersession.

The prior candidate is [Network `ba7dbbbb`](2026-11-30-network-direct-apply-live-verification.md#direct-openness-and-mcp-replay).

| Tool | Operation | Scope and read-write confirmation | Retained execution check and representative failure or partial state | Prior candidate |
| --- | --- | --- | --- | --- |
| `network_write` | `add_network_device` | Standalone or local, none | Exact catalog ID and returned device identity. Native decides duplicate name. | `ba7dbbbb` L12, successful add. Direct native duplicate control. |
| `network_write` | `configure_network_device` | Standalone or local, none | Exact device, interface, node and dependencies. Typed partial outcome preserves earlier setters when a later connection fails. | `ba7dbbbb` L11c/L12/L13mini, applied address and mask before refused connection, and malformed address. |
| `network_write` | `create_subnet` | Standalone or local, none | Validate requested kind and observe native ID/name. Native decides duplicate name. | `ba7dbbbb` L12/L13mini, creation in order and preserved prefix. |
| `network_write` | `update_subnet` | Standalone or local, none | Exact raw ID. An ignored rename fails postcondition before commit. Later deletion can supersede successful rename. | `ba7dbbbb` L3/L12 and fresh name after native colliding rename. |
| `network_write` | `delete_subnet` | Standalone or local, none | Exact raw ID. Connected deletion is advisory in preview. Deletion invalidates applicable earlier connection evidence. | `ba7dbbbb` L12/L14, connected-delete preview and applied supersession. |

## HMI (9)

**Modes and checks.** Bound standalone and local-session roots with a supported Unified HMI are
eligible. Classic HMI is unsupported. Preview describes the initial evidence and advisory
consequences. Apply returns `effects:[]`, resolves current owner/target, invalidates the HMI read
snapshot and preserves completed stage receipts, including partial culture writes. Verification uses
`trusted` or `superseded`. Independent public read, named Validate and UI compilation each cover
different postconditions.

**Offline evidence for all rows.** `HmiGuardedWriteMcpTests.AllNineOperationsRoundtripWithRenamesAndDeletes`
uses the exact worker dispatch trace for both writable modes.
`LiveL2_MiddleRejection_EarlierAppliedRejectedTypedRestSkipped`,
`FailedCommentOnlySupersedesWhenAStageMayHaveChangedState` and
`TableDeleteSupersedesWritesToItsCurrentMembersOnly` check first failure, partial mutation and
precise supersession.

The prior candidate is [HMI `d7b8a8cf`](2026-12-01-hmi-direct-apply-live-verification.md#candidate-functional-checks).
L1 provides a standalone positive control for all nine rows.

| Tool | Operation | Scope and read-write confirmation | Retained execution check and representative failure or partial state | Prior candidate |
| --- | --- | --- | --- | --- |
| `hmi_write` | `create_tag_table` | Unified standalone or local, none | Exact owner and group. Native decides collision. Successful table becomes visible to later items. | `d7b8a8cf` L1 and Current owner and target. |
| `hmi_write` | `update_tag_table` | Unified standalone or local, none | Unique current table. Later items find the observed renamed identity. | `d7b8a8cf` L1, table rename followed by current-target writes. |
| `hmi_write` | `delete_tag_table` | Unified standalone or local, none | Exact table. Preview describes children and apply scopes supersession to affected earlier tags. | `d7b8a8cf` L1/L4/P14, deletion and built-in table refusal with preserved contents. |
| `hmi_write` | `create_tag` | Unified standalone or local, none | Exact owner, admitted table/binding shape and native setter acceptance. Failed create can attempt identity-checked cleanup. | `d7b8a8cf` L1/L2/P15-create, success, duplicate and bound setter failure with observed cleanup. |
| `hmi_write` | `update_tag` | Unified standalone or local, none | Exact current tag and ordered stages. A failed stage can have changed an earlier culture or name. | `d7b8a8cf` L1/R1, partial multilingual change after rename. |
| `hmi_write` | `delete_tag` | Unified standalone or local, none | Exact selected tag. Preview describes references. A surviving alarm may fail its independent Validate after deletion. | `d7b8a8cf` L1/L4, absence and fresh alarm checks. |
| `hmi_write` | `create_alarm` | Unified standalone or local, none | Exact owner, kind-specific shape and native reference acceptance. An accepted missing class can be detected by Validate. | `d7b8a8cf` L1/P19, accepted unresolved reference and separate validation. |
| `hmi_write` | `update_alarm` | Unified standalone or local, none | Exact current kind and alarm. Ordered stages report completed properties on failure. | `d7b8a8cf` L1 and Analog, read-write control. |
| `hmi_write` | `delete_alarm` | Unified standalone or local, none | Exact current kind and alarm. Missing target refuses without changing a sibling. | `d7b8a8cf` L1 and Analog, read-write control. |

## VCI (6)

**Modes and checks.** Standalone binding is required. Preview describes dependencies without status
reads and apply returns `effects:[]`. Apply uses current workspace, scope and applicable status,
retains bounded typed leaf failures and stops at the first failed item. Runtime verification uses
`trusted` or `superseded` from workspace evidence without an extra verification RPC.

**Offline evidence for all rows.** `VciGuardedWriteMcpTests.SixOperationsOneWorkspace_LastTrustedEarlierSuperseded`
pins mutation-only dispatch in both writable modes. `PreviewApplySyncAndAudit` covers the preview
contrast and audit. `FailedLeavesStopLaterItemsWithTypedCounts`,
`PortalLostBeforeExpansionPreservesFailureAndSuppressesAllReads` and
`CreateSharedRoot_IsPreviewBlockGuardOrAnOrderedApplyFailure` cover partial failures, invalidation and
guard ordering.

The prior candidate is [VCI `6321a525`](2026-12-02-vci-direct-apply-native-evidence.md#live-mcp-candidate-acceptance).

| Tool | Operation | Scope and read-write confirmation | Retained execution check and representative failure or partial state | Prior candidate |
| --- | --- | --- | --- | --- |
| `vci_write` | `create_workspace` | Standalone, none | Pinned project boundary and exact shared-root checks. Native decides duplicate names at distinct roots. | `6321a525` create_workspace/delete_workspace and Ordered apply and native refusal. |
| `vci_write` | `delete_workspace` | Standalone, none | Resolve exact workspace. Deletion can supersede earlier workspace actions without removing retained files. | `6321a525` create_workspace/delete_workspace, file hashes retained. |
| `vci_write` | `export` | Standalone, none | Leaf scope and path checks, plus exact Safety-OB SimaticSD refusal before directory or mapping creation. Partial export retains landed leaves. | `6321a525` Safety guard, Partial export and import prefilter, and ordinary SimaticSD export. |
| `vci_write` | `sync_to_workspace` | Standalone, none | Exact owner and scope with adjacent status. Changed SimaticML bytes are independently inspected. | `6321a525` export/sync_to_workspace/sync_to_project/delete_mapping round trip. |
| `vci_write` | `sync_to_project` | Standalone, none | Fresh status and import prefilter before one transaction. Typed failure retains available leaf evidence. Separate compile after import. | `6321a525` changed-content SimaticML round trip and equal-leaf import prefilter. |
| `vci_write` | `delete_mapping` | Standalone, none | Exact workspace and mapped leaf scope. Mapping removal retains workspace file bytes. | `6321a525` round trip and Ordered apply and native refusal, unmapped files retained. |

## Pending PR6 native qualification

- **Lifecycle.** All six full applies, all six accepted read-write calls, all six previews, a
  declined confirmation and the ownership, destination and dirty-state controls still need the exact
  authorized disposable standalone fixture. Same-ALS reuse, verified AMC21 binding and local Save
  need a separately authorized local-session fixture. Use an isolated Portal whose empty attachment
  or current owner can be proved before dispatch. The existing modified source stays untouched.
- **Library.** All 22 full-mode positive cases, content-only and mixed confirmation samples,
  declined confirmation and independent read-back require owned user global libraries, a disposable
  standalone PLC copy and unused destinations. Forced close failure, extreme version components,
  mode changes, non-user libraries, certain master-copy selectors and Portal loss lack PR6 native
  evidence. An earlier historical refusal does not establish a general native guard.
- **Other write domains.** The listed PLC, Network, HMI and VCI cases retain their prior candidate
  scope. Local HMI acceptance, Network compilation/fatal paths, untested PLC combinations and
  wider VCI formats/import failure/restoration remain subject to the limits in the linked reports.
  PR6 does not claim another execution of those fixtures.
- **Installed-artifact measurement.** Ordinary save, same-path open, a required-probe path and
  prompted save still need matched baseline/candidate measurements with the same fixture state and
  serialized warm-up and reset. No PR6 native wall time or response-size comparison is recorded.
