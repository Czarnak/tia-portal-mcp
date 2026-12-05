# PR6 write milestone acceptance

The matrix covers 63 operations across 11 tools. On authorized disposable fixtures, the frozen
PR6 candidate passed all six standalone lifecycle tools in each writable mode, the recorded
local-session cases, and all 22 Library writes in full mode. The report distinguishes these
scoped live observations from PR6 offline evidence and earlier candidate observations.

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
  build. The standalone run used the separate installed-reference freeze documented below.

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

### PR6 live standalone lifecycle

The candidate was frozen at `723f2a00`, a documentation-only change after the offline implementation
commit. The product stdio host and adjacent worker were built with installed V21 Openness
`2100.0.121.1` (assembly `21.0.0.0`). The running V21 Portal executable also reported
`2100.0.121.1`. The SHA-256 values were
`97f720ea6106f97035add7830b914b48d8c8d0051183ce6f218cfd2c16f9e077` for the host DLL and
`e70880da1e3c23c87aa244f64b7fdf3d1c7d69b0a4ede64f8709cb69f228e526` for the worker executable.
The initial named disposable project was clean and used as a SaveAs source. Project changes and
marker checks used the isolated scratch Portal, the resulting two-PLC project copies, and projects
created at unused destinations. Reads checked the exact authorized PID and owner before dispatch,
including the retained Portal attachment with no project before unbound opens and creates.

| Mode | Functional cases | Audit and form checks |
| --- | --- | --- |
| Full | 17 successful applies across all six tools, six previews, four blocks | Zero MCP forms. Applies recorded `policy/not_requested`. Previews and blocks recorded `none/not_requested`. |
| Read-write | Eight successful applies across all six tools and one declined save | Exactly one MCP form per call. The harness answered eight with `accept` and boolean `confirm:true`, and one with `decline`. Audit recorded `client/confirmed` or `client/declined` respectively. |

All 36 receipts used contract `2.0` and had exactly one corresponding audit v2 record. The
delivered text matched both the structured result and the audit text, and its freshly computed
UTF-8 SHA-256 matched the audit hash. Every full apply and block had `effects:null`. The six
previews and read-write confirmation cases retained descriptive effects. Successful applies had
typed success and runtime verification. Blocked attempts had skipped audit items. Offline tests
establish the fresh post-acceptance comparison and its refusal on drift.

The sanitized case IDs below use S for setup, F and T for the two full-mode sequences, and R for
the read-write sequence.

| Operation | Full and read-write live cases | Fresh observation |
| --- | --- | --- |
| `open_project` | F18, F35, F44, T33, R10, R41 | Same-path open preserved dirty state. Unbound open on the retained scratch Portal and clean cross-project rebind reached the requested owner. A dirty worker-owned cross-project open hit `discards_unsaved_source_changes` and left the source marker present. Read-write same-path and unbound opens were accepted. |
| `create_project` | T39, T41, T45, R34 | The full preview and both applies started with a proved empty attachment. Successful paths existed in the intended directories and fresh status matched. The occupied-directory attempt blocked with `target_exists`. |
| `save_project` | F25, F37, R17, R23 | Full save made the copy clean and the saved marker survived reopen. Declining read-write save returned `access_denied` and left its copy dirty with the marker present. Accepted save made that copy clean. |
| `save_project_as` | S10, F04, F08, R06 | Both modes rebound to the actual new copy path and confirmed it with independent status. The occupied directory blocked full apply with `target_exists`. |
| `archive_project` | T10, T13, T17, R27 | Full compressed archive with and without save first and accepted read-write compressed archive produced separate nonempty `.zap21` files. Every archive source was already clean and remained bound. The contained-output request hit `archive_inside_project_folder` and produced no file. |
| `close_project` | F49, F52, T25, T28, R31, R38 | Dirty no-save close acknowledged `discards_unsaved_changes` with audit satisfaction by policy. Reopen found the discarded marker absent and the earlier saved marker present. Save-before-close made a different dirty marker persist across reopen. Independent inventory verified closed cases with a retained empty attachment. |

Additional full-mode controls blocked create and save-as on a preexisting file, preserving its
bytes. A forced open from a clean borrowed source reached native `Open` and returned
`worker_operation_failed` because another project was open. Fresh status and saved-file metadata
showed the borrowed source remained in place and clean. Native archive without save on a dirty
copy also returned `worker_operation_failed`. Fresh status and a tag-table read confirmed the
marker remained dirty and no archive file was created. Archive restoration and dirty
borrowed-source replacement remain outside the exercised scope. Prompting drift is covered offline.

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

## PR6 live Library cases

All 22 operations completed through the installed-reference candidate in full mode. The cases
used newly created user libraries and a generated standalone copy with two PLCs. Content
mutations used synthetic objects. Each write had one matching canonical audit v2 record and
zero MCP forms. Independent inspections used exact returned library, type, version, and PLC
identities.

| Case | Library operation | Independent observation |
| --- | --- | --- |
| L01 | `create_global` | Exact new user-library file and creation author observed. |
| L02 | `create_folder` | The requested folder appeared in the exact composition. |
| L03 | `set_languages` | Activation and editing-language change read back. Repeating the request activated no additional language. |
| L04 | `set_comments` | Exact comment text, clearing, and restoration read back. |
| L05 | `save_global` | Library became clean. Saved folder and comment survived reopen. |
| L06 | `archive_global` | Nonempty new archive, with contents independently checked through retrieval. |
| L07 | `close_global` | Discard closed the handle. The unsaved marker was absent on reopen. |
| L08 | `open_global` | Exact original library reopened editable with the saved marker. |
| L09 | `retrieve_global` | Distinct retrieved library retained the saved folder and comment. The original handle stayed open. |
| L10 | `delete_folder` | A disposable nonempty folder disappeared and a sibling remained. |
| L11 | `create_master_copy` | Copy in the project library and preserved source block read back. |
| L12 | `copy_master_copy` | Destination global copy appeared and the project copy remained. |
| L13 | `instantiate_master_copy` | A plain block appeared on the second PLC. Occupied placement was refused and its content remained the same. |
| L14 | `delete_master_copy` | The selected global copy disappeared. Its project counterpart and placed block remained. |
| L15 | `create_type` | The project type, in-work version, and linked instance were observed. |
| L16 | `release_type_version` | Fresh version inventory showed the committed version and default. |
| L17 | `synchronize_type` | The global version appeared and the project version remained. |
| L18 | `delete_type_version` | The sole unused global version and its containing type disappeared. The project version remained. |
| L19 | `create_type_version` | A new in-work version and its test instance were observed. Separate compile and export found the edited interface marker. |
| L20 | `set_default_type_version` | Fresh version inventory showed a different exact committed default. |
| L21 | `instantiate_type_version` | A compiled and exported instance on the second PLC contained the selected released marker. |
| L22 | `delete_type` | The exact unused global type was absent. Its project type, versions, and PLC instance remained readable. |

For L19 the linked export served a `.s7dcl` bundle without an XML document. The test edited
the retained authoritative XML extracted from the same synthetic LAD block before conversion
and supplied the SHA-256 of the freshly exported whole linked bundle as `expectedContentHash`.
The receipt, independent version observation and test instance qualified that supported input
pair. Native release returned a committed version GUID distinct from its in-work GUID, so
subsequent selectors used the freshly observed committed GUID.

The read-write content-only comment produced zero forms and audit `none/not_requested`.
An accepted mixed batch saved one already-open user library, archived another clean one, and
changed its comment with one form and `client/confirmed`. Independent status, archive bytes, and
comment read-back confirmed the effects. Declining a later close produced one form, audit
`client/declined`, and the same open handle, dirty state, and comments.

## Installed-artifact measurements

The Release baseline from `cc60592c` and candidate from `723f2a00` were built with the same
installed references and run against the same clean generated standalone copy. Each scenario
had one excluded warm-up per artifact and three serialized measured pairs, alternating which
artifact ran first. Every sample had a fresh binding and clean-state check outside the timed call.
Archive used distinct unused names of the same length and nonempty output was observed after
each call. Prompted save used the same deterministic client response in both artifacts.

| Tool call | Baseline samples (ms) | Candidate samples (ms) | Baseline → candidate median (ms) | Canonical response bytes |
| --- | --- | --- | --- | --- |
| Full clean save | 104.2, 88.6, 89.2 | 59.9, 58.6, 60.2 | 89.2 → 59.9 | 1,959 → 1,213 |
| Full same-path open | 111.6, 129.4, 191.6 | 102.2, 85.5, 142.2 | 129.4 → 102.2 | 2,085 → 1,213 |
| Full clean archive without save | 4,467.2, 4,497.5, 3,873.4 | 4,214.4, 4,186.5, 4,146.6 | 4,467.2 → 4,186.5 | 2,085 → 1,219 |
| Read-write accepted clean save | 149.4, 130.0, 131.3 | 106.6, 147.5, 181.3 | 131.3 → 147.5 | 1,959 → 1,959 |

Elapsed time covers the whole MCP call, including required preparation, form response where
applicable, and verification. Sizes are exact UTF-8 bytes of the canonical text. The small
sample and the spread of the archive and prompted controls limit interpretation of timing
differences.

The separate `Pr6TimingWorkerTraceTests` passed four cases against each source snapshot with
FakeWorker. The per-call traces exclude binding and independent observation. Full clean save
and full same-path open each went from three worker requests to two by removing
`probe_project_status_for_lifecycle`. Full clean no-save archive retained one probe, the mutation,
and `get_basic_project_status` (three requests). Accepted read-write save retained two probes,
the mutation, and verification (four requests), with the MCP form between the probes. The
counts describe the tested FakeWorker calls. The live comparison captures elapsed time and
response size separately.

## PR6 live local-session cases

The full-mode opener used the authorized file-only ALS21 after confirming the retained Portal
attachment was empty. The returned and independently observed engineering owner was AMC21,
with the exact ALS21 provenance and worker ownership. Same-ALS reuse retained this owner.
Full-mode local Save verified the same clean owner. A separate read-write client adopted the
exact AMC21 owner and saved it after one accepted form. The form identified the local save
and explicitly said it would not check in to the Project Server. The run issued no Project
Server update or check-in call.

A full-mode attempt to force-open a different standalone copy from the worker-owned local
session was blocked by `local_session_requires_terminal_operation`. The bound local owner
remained clean and kept its provenance. Once the qualification clients detached, a fresh
read-only observation still found the disposable local owner open and clean. Native ALS
open and same-container reuse were exercised in full mode. Local Save was exercised in
both writable modes.

## Fixture end state

The named standalone project was observed clean before the first SaveAs. Its file length
and modification time matched the pre-run values. The open file could not be hashed before
SaveAs, so there is no before/after digest claim for that project. The named Library fixture
and the ALS21 container file kept their original SHA-256 values. Project markers and generated
Library objects were confined to the authorized scratch copies. The generated user libraries
were explicitly closed and their closed state was checked. The disposable local session stayed
open and clean. The separate protected source project received no calls and its in-memory
state was outside the observation scope.

## Remaining native evidence

- **Lifecycle limits.** Archive restoration, dirty borrowed-source replacement, and an accepted
  read-write ALS opener remain outside this run. The same-container and local-save evidence
  covers the specific authorized local owner on the installed V21 build.
- **Library limits.** Forced close failure, extreme version components, mode changes, non-user
  libraries, certain master-copy selectors, and Portal loss were outside this live run.
- **Other write domains.** The listed PLC, Network, HMI and VCI cases retain their prior candidate
  scope. Local HMI acceptance, Network compilation/fatal paths, untested PLC combinations and
  wider VCI formats/import failure/restoration remain subject to the limits in the linked reports.
  PR6 does not claim another execution of those fixtures.
