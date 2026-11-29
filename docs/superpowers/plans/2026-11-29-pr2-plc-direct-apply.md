# PR2: PLC direct apply and execution-derived verification

## Conceptual changes

1. All 15 `plc_write` operations execute without a descriptive plan or replan. Preview remains a separate read-only path.
2. Prepare each item against current state immediately before its mutation. Later items can use earlier creations; a later failure leaves the successful prefix applied and skips the remainder.
3. Derive verification identity, possible mutation and supersession from the execution attempt, replacing their dependency on planned effects and simulated state.
4. Remove unsupported singleton-OB vetoes and descriptive old-value/descendant-read requirements from both host and worker apply paths. Preserve request, access, binding, selected-target, stale-content, representation and cleanup protections.
5. Preserve patch normalization/audit, source staging, compilation policy, fatal-loss handling, content hashes and read-back comparisons. `compile_check` remains direct and gains no preview behavior.
6. Publish PLC write contract `3.0`: actual apply has no descriptive effects, and current-state failures occur at their ordered item rather than during an upfront whole-call plan.
7. Qualify this candidate independently. Reuse native evidence for guard policy; PR1's live results do not qualify PR2.

## Scope, provenance and review boundary

The user approved this focused plan on 2026-11-29 and authorized implementation, the planned offline/live verification, acceptance of Openness dialogs, pushing and opening PR2. The previously approved seven-PR rollout remains the scope authority. After PR2 delivery, prepare a general design document in `priv` explaining what each remaining PR will bring; keep that private document local.

Baseline: `e887d355866b5a59ec10a9d3085bf5e78d0d99e0` on `main`, including merged PR #245 (`48c4f804`) and PR #246. Owning branch: `feat/plc-direct-apply`. PR #245's final reviewed source (`de6998b9`) includes cleanup-residue handling added after its qualified live candidate (`653e5b42`); preserve those follow-ups. ADR-0022's Windows engineering-path semantics, including required-location null failures, also apply.

Recover the approved rollout with:

```powershell
git show 4fa0eab1:docs/superpowers/plans/2026-11-28-write-execution-pr-rework.md
```

The retained local copy is `TestResults/write-execution-rollout/approved-plan-4fa0eab1.md`, SHA-256 `ba5994b9501adb581dc60c36bdf8425d89e615ae309f6c1754ceb7102ba9697d`. PR2 implements its PLC section. PRs 3–6 still own Network, HMI, VCI, lifecycle/Library and the all-operation milestone. Preview references remain PR7, after milestone review. No `previewId`, token, retained preview snapshot or automatic replay enters PR2.

### Current code findings

- `PlcWriteDomain` inherits `PlansBeforeApply=true`. `PlanAsync` initializes `_items`, `_resolved` and `_effects`; `VerifyAsync` and `PlcVerificationPolicy.ObjectKeys` depend on them. A flag change alone breaks patches and verification.
- `WriteRun.RunLeasedAsync` already supports the opt-out used by Library. PLC needs no second pipeline or target-inspection RPC.
- `PlcWorkingState` mixes descriptive inventories, simulation, content preparation and target keys. Actual apply must stop using it; preview still needs it.
- Current mutation DTOs omit some owner identity or echo caller aliases/paths. Failed non-content attempts generally lack typed target/outcome evidence.
- Shared partial-write/supersession logic infers possible mutation from categories/result presence. An exception category alone does not prove whether mutation began.
- Worker `RequireReadableDescendants` and `RequireReadableValue` are additional descriptive gates; bypassing host planning does not remove them.
- Current PLC write contract is `2.1`; read is `1.0`. Recheck publication at implementation start and make the approved single change to `3.0`, without intermediate bumps.

## Complete operation coverage

The no-plan theory must enumerate `PlcOperationCatalog.WriteOperationNames` exactly, making an omitted/new operation fail coverage.

| Operation | Required execution behavior |
| --- | --- |
| `update_block_logic` | Existing target, declared content target and same-format fresh whole-export hash; existing native import/generation and cleanup. |
| `patch_block_logic` | Fresh export/hash and anchors; resolve once to internal replacement, retaining public identity and exact resolved audit input. |
| `update_type_content` | Existing type, declared target/scope and fresh hash; preserve import/generation and postcondition compilation. |
| `create_tag_table` | Resolve current PLC/folder and invoke native creation, without collision inventory. |
| `delete_tag_table` | Resolve current table and invoke native deletion, without member/consequence inventory. |
| `create_tag` | Resolve current table and invoke native creation. |
| `update_tag` | Resolve current tag; preserve rename-first/read-Name before other properties; retain old/requested names for supersession. |
| `delete_tag` | Resolve current tag and invoke native deletion. |
| `create_user_constant` | Resolve current table and invoke native creation. |
| `update_user_constant` | Resolve current constant and set requested fields without demanding its old value. |
| `delete_user_constant` | Resolve current constant and invoke native deletion. |
| `create_block` | Resolve current owner/group; retain functional number allocation and native creation/import; occupied singleton numbers reach Portal. |
| `delete_block` | Resolve current block and invoke native deletion with target/owner checks. |
| `create_block_group` | Resolve current parent and invoke native creation. |
| `delete_block_group` | Resolve the selected group and invoke native deletion without enumerating descendant consequences. |

Every row retains shared shape/access/capability/binding checks, ordered execution, the 50-item limit, stop-on-first-failure, no rollback and no retry. This is operation coverage, not live qualification for every CPU, format or container.

## Read and guard classification

| Existing check/work | PR2 treatment | Basis |
| --- | --- | --- |
| Shape, operation/access policy, protected response admission | Retain before worker activity. | Shared contract; invalid later request shapes still reject before any execution. |
| Verified binding, owner/target uniqueness, adjacent retained-handle checks | Retain at required boundaries. | Selected-target identity; a lease does not freeze native contents. |
| Whole-export format/hash, XML/source/bundle representation | Retain immediately before protected work. | Concurrency and target/representation contracts, independent of planning. |
| Patch anchors, XML selection, newline/overlap rules, create-then-content-update prohibition | Retain using fresh execution input. | Existing patch contract. |
| Whole tag inventory, old values, diffs, deletion counts/references, simulation | Preview only. | Descriptive; an unreadable unrelated item cannot veto actual apply. |
| Worker `RequireReadableValue`/`RequireReadableDescendants` | Remove calls and unused helpers. | Their purpose is old-value/consequence evidence; no matching crash/silent-nonperformance evidence. |
| Host `plc_ob_singleton_exists` and worker occupied-singleton refusal | Remove guard, worker veto and stale expectations. | October 8 T4b imported occupied OB82 using `ImportOptions.None`, explicit Number, no AutoNumber; creation succeeded and full compile explicitly rejected multiplicity. |
| Non-singleton free-number selection | Retain current allocation preparation. | Implements automatic selection; retain neither a singleton veto nor unrelated completeness gate. |
| `update_tag` rename-first Name read-back | Retain unchanged. | October 26 L7 demonstrated silently ignored colliding rename; stop before later properties. |
| Source cleanup, cleanup-residue classification, fatal handling | Retain existing detail. | Execution integrity; target commit and source-registration mutation differ. |
| Informational deletion/overlap guards | Preview only; retain shared partial-write reporting on apply. | Actual apply generates no descriptive consequence inventory. |
| Descriptive `plc_state_unverifiable` cases | Preview only. | Required target/hash failures still fail their execution item through contract categories. |

Evidence: [October 8 native OB spike](../acceptance/reports/2026-10-08-ob-creation-spike.md), [October 9 candidate OB acceptance](../acceptance/reports/2026-10-09-ob-creation-live-acceptance.md), [October 26 PLC native rejections](../acceptance/reports/2026-10-26-plc-write-native-rejections-live-verification.md), [November 28 raw native matrix](../acceptance/reports/2026-11-28-plc-native-write-behavior.md), [PR1 candidate acceptance](../acceptance/reports/2026-11-28-plc-native-authority-candidate-verification.md).

Date case labels: October 9 L4 and October 26 L6 were host singleton refusals, not native qualification. October 9 L6 was a different unsupported-class native refusal. Current `GenerateObXml`/`ImportBlockFromXml` match the October 8 T4b route. No duplicate standalone OB probe is needed to decide policy. Block-only compilation does not detect the demonstrated multiplicity; do not introduce full-PLC compilation to recreate the removed veto.

## Execution design

### Preparation and request identity

`Validate` captures original items and initializes per-call state without native reads. `PlansBeforeApply` returns false. Under the existing pinned lease, `PlcWriteDomain.MutateAsync` performs only current-item preparation and dispatch. Keep preparation PLC-owned rather than adding a generic planning substitute.

Add `PlcPatchExecutionPreparation` for fresh patch exports, whole-export hashes, anchors and existing patch rules. Full replacement retains the worker's fresh export/hash and adjacent target checks. Do not add a host export solely to generate a diff or enforce a response-size editing limit; the confirmed large-content decision below preserves current valid-hash admission.

Preserve `PlcOperationCatalog.ValidateWriteCall`'s pure create-then-`update_block_logic`/patch check and existing short/root path normalization. If an additional alias-equivalent earlier creation is discovered during current preparation, refuse that item with `validation_error` before its content mutation, preserving the prefix. Do not regain whole-batch native reads to discover aliases earlier.

Normalize patches once during their execution preparation. The worker still rechecks the whole-export hash. Never reuse preview resolution. Audit keeps the public operation and exact full resolved request captured immediately before invocation, including a returned NotSent result; omit resolved input for preparation refusal, skipped item and preview.

### Typed identity and mutation provenance

Add conditional internal `PlcWriteExecutionInfo` to the existing worker response/host result, with nullable typed `Target` and `MutationState: "none" | "possible"`. This is neither a public result member nor a new RPC.

- Target contains resolved device/software identity, kind and canonical hierarchical path segments, including software-unit/group/table/member placement. Existing-target operations use resolved handles. Creates combine the canonical parent/owner with the actual native returned object's identity/name; rename uses its actual Name read-back. Retain before/after aliases in the ledger. Never substitute requested names or echoed caller spelling for returned identity.
- State starts `none`, becoming `possible` immediately before the first mutating native boundary, including external-source registration. It is monotonic: cleanup cannot erase side effects or the dirty flag.
- A pre-mutation hash/target/preparation refusal can report `none`; a native mutation exception cannot prove it. Existing `BlockImportOutcome.TargetMutationCommitted` remains separate target-commit evidence.
- Preserve evidence through partial failures, shared exception classification, already-classified `portal_lost` paths and post-call binding rejection. Add no native liveness calls or broad wrappers to obtain it. The known block/type import-observation catches that can hide fatal loss remain an explicit improvement-log follow-up; PR2 does not claim to repair or qualify every fatal path.
- Strictly validate the raw optional envelope before permissive decode: bad states/targets, duplicate/wrong-case/unknown members or inconsistent success evidence become `protocol_error`, never a normalized zero-change result.
- Successful mutation requires canonical target evidence. Missing/invalid evidence after Sent/Unknown, timeout or disconnect remains conservatively possible; only proved NotSent proves no dispatched mutation. Protocol failure retains dispatch provenance.

Use a PLC execution ledger for original/resolved input, dispatch state, validated target/provenance, result and content-verification eligibility. Prefer canonical identity. After uncertain dispatch without identity, conservatively compare original parsed selectors to prior canonical device/software aliases and possible name/subtree scopes; an omitted selector may match any eligible prior PLC. Preserve conservative short-path behavior without pretending such matches are canonical.

### Shared seams and verification

Add only two optional hooks: domain `MayHaveMutated(item, WorkerCallResult)` for partial-write wording and verification-policy `MayHaveChanged(item, StructuredOperationItem)` for supersession. Defaults preserve all other domains' behavior. Keep the conservative mutation mark before awaiting domain execution for unexpected exceptions; refine only after a returned result. Category-only logic must not override PLC provenance.

PLC verification consumes its ledger, not `PlcWriteEffect`. Keys cover owner aliases, tag old/new names, nested groups and units. A later possible mutation can supersede success even with a precondition-like failure category. Confirmed preparation/no-dispatch refusals cannot supersede it. Failed/skipped non-content items gain no trusted verification entry.

After current shared compilation, re-export attempted content that may have changed and preserve fresh reusable hashes and submitted-versus-observed comparisons. Preparation refusals trigger no read-back; superseded successes avoid stale read-back. Preserve failure detail, effective budgets, omission priority and separate execution/verification/delivery truth. Apply consumes no planning diff allowance.

Keep shared compilation grouping per parsed PLC selector, including committed-then-failed work from existing target-commit outcomes. Preserve type-content compilation and fatal-finalization suppression. Alias deduplication, broader compile scope and `compile_check` changes are outside this PR.

### Public and audit contract

Preview still plans, describes effects/dependencies and reports descriptive evidence limits without mutation or elicitation. Preview and apply use write `3.0`; read remains `1.0`.

Actual apply returns `effects: []` through the existing no-plan path. Descriptive deletion/overlap guards are absent; shared partial-write reporting remains. Raw-shape, access and initial binding denials remain canonical root rejections. During execution, target/hash/anchor preparation refusal becomes a failed item in an `applied` batch (`success:false`, root `error:null`, MCP `isError:false`), preserving the prefix and skipping later items. This intentionally replaces upfront current-state planner rejection.

Keep one audit v2 record per entered call, exact canonical text/structured identity and delivered-document hash. PLC read-write still has no elicitation (`none` confirmation); full mode keeps policy attribution. Internal evidence is not arbitrary public JSON. Item/verification/omission distinctions remain intact.

## Implementation steps

Each step includes meaningful red/green tests, scoped review and a conventional commit. Build/test serially. Preserve unrelated work, including the existing Linux-support plan.

### 1. Pin the behavior in regressions

Files: new `TiaMcpServer.Tests/Plc/PlcDirectApplyTests.cs`; existing PLC fixture/domain/patch/verification and generic pipeline tests.

- Inject a planner/replanner that throws exactly `descriptive planner called during apply`. Cover all 15 catalog operations with valid requests and typed responses, asserting zero descriptive calls and ordered mutation dispatch.
- Add preview control with effects/dependencies, and raw-shape/access/unbound controls with no dispatch.
- Pin first-item preparation refusal and later refusal after a success: no own mutation, later skipped, prefix retained and one exact audit.
- Run `dotnet test TiaMcpServer.Tests --filter "FullyQualifiedName~PlcDirectApplyTests"`; observe failure caused by actual planning, not fixture errors.
- Commit reviewed red regressions: `test: define PLC direct apply behavior`.

### 2. Carry typed execution evidence through IPC

Files: new `TiaMcpServer.Contracts/Plc/PlcWriteExecutionInfo.cs`, PLC-owned worker mutation scope and `TiaMcpServer/Plc/PlcWriteExecutionContract.cs`; existing `WorkerResponse.cs`, `WorkerCallResult.cs`, `PersistentWorkerTransport.cs`, client Invocation/Binding/PLC projections, worker execution/exception projection, mutation services/importers, FakeWorker and wire tests.

- Capture existing targets from resolvers and created targets from native returned objects plus canonical parent/owner; retain actual post-rename names and before/after aliases. Stamp the first mutating boundary without a separate inspection RPC or inventory. Preserve current native methods/result DTOs.
- Propagate evidence across success, classified failure, already-classified fatal outcomes, protocol rejection and host identity refusal. Validate raw envelope before `WorkerJson.Envelope` decode. Preserve the separately logged import-observation Portal-loss gap rather than silently broadening this task.
- Test requested/alias identity differing from actual returned create/rename identity, unit placement, pre-mutation hash/target refusal, setter exception, source registration plus clean cleanup, residue, partial target commit, classified Portal loss, Sent/Unknown/NotSent and post-call binding failure.
- Send malformed/duplicate/wrong-case/unknown/missing evidence members and inconsistent states. Assert protocol failure, no rejected-data echo and conservative possible-change truth. Register conditional members and update scripted FakeWorker payloads.
- Run affected worker/importer/transport/serialization tests, preserving existing fatal/cleanup regressions. Commit: `feat: carry typed PLC execution evidence`.

### 3. Execute current items and verify from a ledger

Files: `PlcWriteDomain.cs`, new `PlcPatchExecutionPreparation.cs`/`PlcExecutionLedger.cs`, `PlcVerificationPolicy.cs`, shared compilation and patch/audit code; optional hooks in `IWriteDomain`, `WriteRun`, `IWriteVerificationPolicy` and `TrustedWriteVerifier`.

- Snapshot original items in validation; prepare inside `MutateAsync`, then enable `PlansBeforeApply=false`. Keep planner/replanner preview-only; do not hide planning behind a renamed preparer.
- Convert expected host preparation refusals through `PlcWriteExecutionContract` into a failed `WorkerCallResult` with `DispatchState.NotSent`, mutation state `none` and a known target if available. Project it as the original operation's failed item, without native dispatch, resolved audit input or read-back. Do not throw an expected hash/target/anchor refusal into `WriteRun`'s unexpected-exception path. Test first-item and later-item refusals through the actual pipeline, including prefix retention and canonical audit.
- Test fresh same-format whole-export patch hashes, authoritative XML, overlapping anchors/spans, no cascade, CRLF/LF/lone-CR, empty replacement and bundle delimiter refusal. Preserve pure create-then-content validation and add alias-equivalent ordered refusal.
- Capture exact resolved audit input at invocation; retain public patch names and use resolved content for importer, compilation and read-back.
- Move keys/provenance/content eligibility to the ledger and add shared hooks with unchanged legacy defaults.
- Test alternate owner aliases, separate PLCs, omitted selectors, rename→update/delete, content→delete, nested group/unit deletion and uncertain identity; distinguish partial mutation from no-change refusal.
- Test table→tag and group→block dependencies without replan; generation failure after a committed source prefix; shared compilation order/grouping; failed-content observations; supersession and read-back omissions retaining hashes/truth.
- Run direct-apply, patch, verification, shared compilation, read-back, audit, Library no-plan and generic pipeline suites. Commit: `feat: execute PLC writes without descriptive planning`.

### 4. Remove unsupported worker/host gates

Files: `PlcWorkingState.cs`, `PlcWritePlanner.cs`, `PlcGuardDefinitions.cs`, `ObNumberRules.cs`, `BlockMutationService.cs`, `PlcWritePreconditions.cs`, `TagMutationService.cs` and associated tests.

- Remove singleton host guard and occupied-singleton worker refusal; keep event-class shape and non-singleton allocation. Singleton uses its class base number even when occupied; native identity stays authoritative.
- Remove old-value/descendant readability calls/dead helpers. Keep selected-target uniqueness, content hashes, importer name/scope/identity checks and rename read-back.
- Replace old refusal expectations with fault-injection tests proving descriptive getters are not touched. Selected-target/owner unreadability and ambiguity must still fail, not become absence.
- Prove occupied OB82 reaches `ImportOptions.None`; non-singleton allocation skips current occupied numbers across relevant scopes; unsupported CPU class reaches native refusal. Preview no longer blocks singleton creation and makes no number reservation.
- Classify every remaining `plc_state_unverifiable` use; unsupported gates cannot survive in a worker helper. Run precondition/number-rule/native-dispatch/planner/no-plan suites.
- Commit: `fix: leave PLC semantic acceptance to Portal`.

### 5. Publish 3.0 and qualify offline

Files: `PlcContractVersion.cs`, PLC tool description, `TiaMcpServer.Tests/Tools/Snapshots/output-schemas.json`, schema/conformance/version/budget/audit tests and explicit test-project source links; PLC reference, architecture, improvement log and current agent instructions.

- Change PLC write once to `3.0`; regenerate only changed snapshot nodes through production `ListToolsAsync`, covering current and `2025-11-25` protocols. Internal evidence must not leak into public schemas.
- Document ordered preparation failures, empty apply effects, preview-only consequences, native singleton authority and block-only compile limits. Preserve historical reports and resolve large-content prose according to the decision below.
- Test root rejection versus item failure, omission versus execution truth, exact text/structured/audit identity, existing ID limits and effective raised/default budgets.
- Pin the confirmed large-content behavior: a valid fresh whole-export hash permits replacement/patch execution even when the current response budget cannot deliver that content. A stale hash still fails, execution never uses truncated content, and read/read-back delivery omissions retain truthful execution and verification summaries. Correct docs that incorrectly equate an omitted read hash with a server-enforced write prohibition.
- Run serial restore, stub solution build, full non-packaging suite with coverage, installed-reference build, docs and whitespace checks. Meet the current CI included-scope 80% line gate; measure materially changed worker logic separately where excluded from that report.
- Packaging runs only for repository-defined triggers; test `.csproj` links alone are not a product `.csproj` trigger. Obtain independent full-diff/operation/check review before freezing artifacts.
- Commit: `feat: publish PLC direct apply contract 3.0`.

Useful existing suites: `PlcGuardedWriteDomainTests`, `PlcGuardedWriteMcpTests`, `PlcWriteVerifierTests`, `PlcSharedCompilationTests`, `PlcSharedCompilationPipelineTests`, `PlcWriteBudgetTests`, `PlcLibraryInstanceImporterTests`, `PlcWritePreconditionsTests`, `WorkerExecutionTests`, `WorkerResponseJsonTests`, `WorkerCallResultTests`, `PersistentWorkerTransportLifetimeTests`, `WriteExecutionResolvedAuditTests`, `TrustedWriteVerifierTests`, `ToolOutputContractConformanceTests` and `McpToolSchemaTests.OutputSchemasMatchMain`.

Required serial commands:

```powershell
dotnet restore TiaMcpServer.slnx
dotnet build TiaMcpServer.slnx -m:1 /p:UseTiaPortalReferenceStubs=true
dotnet test TiaMcpServer.Tests --filter "Category!=Packaging"
dotnet build TiaMcpServer.slnx -m:1 /p:TiaPortalV21Dir="C:\Program Files\Siemens\Automation\Portal V21\PublicAPI\V21\net48"
python -I scripts/verify-docs.py --archive-tag docs-archive-2026-10-30
git diff --check
```

Use ignored process-local `TestResults` TEMP/TMP for coverage runs, and retain command, source and artifact provenance. Static/stub/installed-reference checks are not live acceptance.

### 6. Qualify the frozen candidate live

This is future acceptance, not planning activity. Use only the previously authorized disposable `MixOfEverything.ap21` project and `Library1.al21`; resolve exact session-authorized paths from the existing local ledger. Reinspect current Portal/project/library identity, dirty state and owned handles. Do not assume the old PID/hash/clean state persists.

Freeze source/build/manifest after offline review and serialize native work. Use the idle-safe helper: no Portal-wide confirmation handler while waiting for client input. Resolve normal Openness access without a new trust-registry change. A genuinely new target/destructive scope needs separate authority.

| Candidate cases | Required observations |
| --- | --- |
| Tables/tags/constants | All eight operations; table→member dependencies, rename→later item, native collision/silent-rename controls and fresh deletion checks. |
| Blocks/groups | All four create/delete operations, nested owned fixtures, group→block dependencies and content→group-delete supersession. |
| Content/patches | Remaining three operations; source/XML hashes, exact original/resolved audit, later stale hash/anchor refusal with retained prefix, reusable hashes equal to the next public read. |
| Compilation/partial outcomes | Two eligible source updates; generation failure after committed prefix; source cleanup, existing grouping and read-back order. |
| Linked representative controls | Selectively reuse PR1 fixture/probe to confirm changed preparation still reaches accepted replacement/unlinking or explicit refusal. No blanket guard returns. |
| Singleton candidate | On a supporting disposable PLC, prove occupied singleton creation reaches Portal; record creation separately from full `compile_check`, then remove only owned blocks. No repeated raw policy probe. |
| Preview/apply/audit | Preview effects without mutation; empty apply effects; one exact canonical audit per entered call and truthful failure/verification. |

Unreadable getters, race windows, malformed worker evidence and fatal interruption remain offline unless a specific live test is justified. Standalone acceptance does not qualify every graphical/SimaticSD path, CPU, unit/container or local session. Cover local-session capability/lease behavior offline; real local-session acceptance needs a suitable authorized target.

Record native return/exception separately from fresh content/existence, linkage, partial change and observation limits. An exception/cleanup does not establish zero changes. Re-read after uncertain outcomes; never replay automatically. Restore owned fixtures and scoped structural/file baselines, preserving pre-existing unsaved work. Close only helper-owned handles; do not save, close or discard the borrowed project for cleanup.

Measure baseline/candidate through `scripts/timing/` with matching fixture, mode and budgets: a repeatable non-content workload and a fresh-hash content workload, refreshing input outside timed mutation. Use one warm-up and at least three measured samples per repeatable case. Record canonical output size and actual worker work; retain compile-dominated/regressing results. Do not promise a uniform percentage. Offline assertions prove zero planner/replanner calls; timing supplements them.

### 7. Deliver and retain durable conclusions

- Write a dated scoped acceptance report with exact qualified source/artifact, offline/live distinction, operation results, timing limits and restoration. Preserve eligible raw native inputs through the existing inputs index; keep MCP/restoration/timing runs transient under `TestResults`.
- Update current durable behavior/follow-ups. ADR-0021 remains guard-policy authority; record only a genuinely new lasting execution decision through the existing ADR process.
- Release-note sentence: **"PLC apply now prepares and verifies current operations directly without building a descriptive preview."**
- Prune only PR2-added transient plans/specs/evidence in a final `docs: prune working files` commit, after moving lasting conclusions. Preserve unrelated files, including the existing Linux-support plan.
- Run docs/whitespace checks; reuse valid source verification for documentation-only follow-ups. Deliver PR2 under the approved rollout's push/open authorization, include independent review and precise live limits, and inspect CI. Do not merge or start PR3 implicitly.

## Large-content admission decision

Current planner/worker fresh-export hash checks do not enforce the public read value budget. `plc_read` can omit oversized content/hash while a caller with a valid hash obtained another way can currently write it. Documentation describes a stronger write prohibition than implementation supplies.

For example, a caller can obtain a complete export/hash using a higher configured response budget, then submit it to a writable server with a lower response budget. Current apply still checks that hash against a fresh same-format export. Preserving this behavior makes the budget a delivery limit; enforcing the documented prohibition additionally makes it an editing limit and adds a host export/size check before full replacements. Neither option permits stale hashes or execution using truncated content.

**User decision, confirmed 2026-11-29:** keep valid-hash writes and correct the documentation. Response budgets govern delivery and do not impose an additional editing limit. Replacement and patch execution still require complete usable content and all same-format fresh-hash, target and anchor checks. Add no full-replacement host export/size admission check. Test this distinction explicitly; an omitted public-read hash is not a worker write prohibition when the caller already has a valid hash.

## Review completion criteria

- All 15 operations have direct paths and meaningful no-planner tests.
- Every retained apply read/check is classified, including worker-only gates; native evidence is dated/scoped.
- Typed identity/provenance and conservative transport behavior replace planned effects while preserving audit, partial-write, supersession and verification truth.
- Ordered failure and empty effects in `3.0`, preview behavior and compilation policy are explicit.
- Large-content admission has a recorded decision; no implementation placeholders remain.
- Offline verification, scoped candidate acceptance, measurement and restoration are concrete. PR3–7 remain outside implementation.
