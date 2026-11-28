# Write execution and preview references: PR rework plan

## Conceptual changes

1. **Let TIA decide native semantics.** An explicit native refusal, including a modal refusal, does not justify a host block. A successful requested edit that removes library linkage also does not justify one. A native-behavior guard needs evidence of a Portal crash or silent failure to perform the requested operation, scoped to the demonstrated condition.
2. **Rework PR #245 instead of extending its guard design.** Remove the broad linked-instance edit and InWork deletion guards and their inspection plumbing. Preserve the independent importer, cleanup, fatal-error and target-resolution fixes that do not depend on those guards.
3. **Use one apply rule across all 63 mutation/lifecycle operations.** Nonprompting apply executes ordered items with current execution checks, without generating a descriptive preview first. Classify existing checks by purpose and evidence; their presence in old code is not sufficient justification to keep a semantic block.
4. **Derive execution evidence from the attempt.** Target identities, possible changes, partial failures, supersession and verification must come from current preparation and execution, rather than a preview plan. Preserve fresh hashes, patch resolution, required transactions, cleanup, shared compilation and read-back reporting.
5. **Preserve confirmation behavior.** Read-write lifecycle calls, including Library batches that currently require confirmation, keep their detailed consequences, prompt counts and post-acceptance rechecks. Full-mode and other nonprompting calls skip descriptive work. Library already has this distinction; qualify it rather than rewriting it for symmetry.
6. **Keep compilation direct.** `compile_check` never plans and receives neither preview nor `previewId` support. Compilation already required inside a PLC write remains part of that write's execution behavior.
7. **Finish standardization before references.** PRs 1-6 establish and qualify the common apply rule across every operation. PR 7 then adds exact-request preview references across all 11 mutation/lifecycle tools together, through the same execution pipeline.
8. **Keep qualification honest.** Reuse existing native evidence, probe only unresolved native behavior, and distinguish raw native results from candidate public-tool acceptance. An untested combination is unqualified; that alone is not a reason to block it in production.

## Review boundary and baseline

**Status: approved by the user on 2026-11-28; standardization implementation authorized.** This document changes no product behavior. PRs 1-6 are the current implementation phase; preview references remain a later phase after its completion and review.

The inspected checkout is `a4222b89` on `test/plc-native-library-instance-behavior`. Existing PR #245 is draft at `8ccc1848`, against base `049100a3`. The probe branch includes that old product candidate; it must not be presented as an already-reworked product PR.

This plan revises the all-operation design and rollout recorded at commit `af47bbe6`, specifically its unsupported PLC guard requirement and its automatic retention of existing semantic guards. It preserves the previously agreed apply ordering, confirmation behavior and preview-reference rules below. No substitute PLC-only rollout is proposed.

## What the live verification changes

The [completed native report](../acceptance/reports/2026-11-28-plc-native-write-behavior.md) records 28 unique cases on the installed V21 setup:

| Observation | Consequence for the rework |
| --- | --- |
| Six plain and six committed FB/FC/UDT XML/source content changes applied; the committed cases lost their library linkage | Remove the blanket linked-content block. Preserve the requested content outcome; where linkage observations are independently available, do not treat unlinking as failed execution. This does not require a new per-write linkage inspection or public result field. |
| Six InWork content replacements, two direct deletions and two mixed nested-group deletions refused explicitly with `EngineeringTargetInvocationException` | Allow these requests to reach TIA. Preserve the failed attempt and its native evidence; do not convert a modal refusal into a guard requirement. |
| Four plain/committed direct deletions and two plain/committed nested-group deletions applied | Preserve these workflows and their controls. |
| No Portal crash or silent requested-operation nonperformance was observed | The matrix supplies no justification for either broad PR #245 guard. |
| Some content read-back followed exact-target diagnostic or source post-processing compilation | Keep native return/error and immediate/post-compile observations separate. Do not infer that a later successful read makes an earlier native exception a successful attempt. |

These are SCL FB/FC and UDT, standalone-project observations. They do not qualify graphical languages, SimaticSD, edited InWork variants, local sessions, races, fatal interruption, or the modified MCP tool itself. The original structural inventories and owned namespaces were restored; that restoration is separate from the candidate outcomes.

Historical reports remain relevant for other operations. In particular, preserve the distinction between proven ignored renames, specific native crash cases, recoverable refusals and cases stopped by a host guard before native execution. The [PLC native-rejection report](../acceptance/reports/2026-10-26-plc-write-native-rejections-live-verification.md) labels singleton-OB case L6 as host-blocked; it is not native proof for retaining that guard.

## Complete operation scope

The production catalogs and actual tool discovery are the authority. The following baseline inventory must become an executable coverage check, so an added operation cannot silently escape the policy.

| Tool/surface | Count | Operations |
| --- | ---: | --- |
| `plc_write` | 15 | `update_block_logic`, `patch_block_logic`, `update_type_content`, `create_tag_table`, `delete_tag_table`, `create_tag`, `update_tag`, `delete_tag`, `create_user_constant`, `update_user_constant`, `delete_user_constant`, `create_block`, `delete_block`, `create_block_group`, `delete_block_group` |
| `network_write` | 5 | `add_network_device`, `configure_network_device`, `create_subnet`, `update_subnet`, `delete_subnet` |
| `hmi_write` | 9 | `create_tag_table`, `update_tag_table`, `delete_tag_table`, `create_tag`, `update_tag`, `delete_tag`, `create_alarm`, `update_alarm`, `delete_alarm` |
| `vci_write` | 6 | `create_workspace`, `delete_workspace`, `export`, `sync_to_workspace`, `sync_to_project`, `delete_mapping` |
| `library_write` | 22 | `create_global`, `open_global`, `retrieve_global`, `save_global`, `close_global`, `archive_global`, `create_folder`, `delete_folder`, `create_master_copy`, `copy_master_copy`, `instantiate_master_copy`, `delete_master_copy`, `create_type`, `create_type_version`, `release_type_version`, `set_default_type_version`, `synchronize_type`, `instantiate_type_version`, `delete_type`, `delete_type_version`, `set_comments`, `set_languages` |
| Project lifecycle: six scalar tools | 6 | `open_project`, `create_project`, `save_project`, `save_project_as`, `archive_project`, `close_project` |
| Explicit exclusion | - | `compile_check`: direct compilation, outside descriptive planning and preview references |

The eight Library type operations are part of `library_write`, not a separate execution surface. Its current `PlansBeforeApply=false` covers them. PLC, Network, HMI and VCI still use an initial descriptive planner on admitted apply calls; VCI's dependent-workspace shortcut is not a general apply bypass. Lifecycle also uses planning, including the required prompting path.

## Check classification required in every owning PR

Each PR records every apply-time read/check it retains or removes, its purpose, the owning symbol, and native evidence where native semantics are the reason. Use these dispositions:

| Kind | Apply treatment |
| --- | --- |
| Public request shape, access/capability, verified binding, target/owner identity, stale-content protection, supported input representation and filesystem confinement | Retain the contract protection. Keep it adjacent to the work it protects where freshness matters. Do not describe it as native crash evidence. |
| Demonstrated native crash or silent requested-operation nonperformance | Retain a narrowly scoped precondition or truthful postcondition check, supported by the exact existing report or a separate missing-case native probe. |
| Explicit native semantic refusal | Defer acceptance to TIA and retain truthful failure/partial-outcome reporting. A sent exception alone does not prove zero changes. |
| Inventory, simulation, diff, old values, deletion counts or references used only to describe effects | Keep for preview and required confirmation; remove from nonprompting apply. Failure to obtain purely descriptive evidence must not block that apply. |
| Existing semantic block with no sufficient native evidence | Resolve in the owning PR: inspect the existing report, probe the exact missing behavior where necessary, then remove the unsupported block or retain only a demonstrated hazard predicate. Do not keep it merely because it exists or because a combination is untested. |

This explicitly revisits singleton checks, incomplete deletion/consequence inventories, Library type/version/source restrictions and VCI conflict/length/format checks. It does not authorize disabling target identity, path containment/ADS checks, valid input-shape rules, or fresh content hashes.

Examples of evidence that must retain their exact scope are PLC tag rename and Network subnet rename postconditions, Library master-copy automatic renaming, the specific Library `0.0.0` release crash path, and the long-author `create_global` crash. Later non-crashing release probes used an omitted number, `1.0.0` or `0.1.0`; they did not repeat the fatal `0.0.0` value. Neither one crashing input nor those controls establish a universal threshold. Document the existing owner-approved 255-UTF-16-unit author admission bound separately from any claimed native threshold; release-author admission has historical approval but not equivalent native crash proof. Do not extrapolate the PLC matrix to these operations or deliberately repeat an already documented fatal input just to refresh evidence.

## PR sequence

All PRs use the existing host/worker split, `Safety/Pipeline`, canonical typed results, pinned binding lease and audit v2. They preserve access modes, container eligibility, caller order, batch limits, stop-at-first-failure, no batch rollback and no automatic replay. The sequence is linear: **1 -> 2 -> 3 -> 4 -> 5 -> 6 -> review of the standardization milestone -> 7**.

Apply remains the default and never requires a prior preview. Nonprompting batch apply returns `effects:[]`; nonprompting scalar lifecycle apply returns `effects:null`. Prompting calls retain current consequences. Never echo stored preview effects as current state. Validate the whole request's shape/admission first, then prepare current execution per item: a later target/native failure can follow earlier successful mutations and skips the remainder without rollback.

### PR 1 - rework existing PR #245 around native PLC behavior

**Deliverable:** remove unsupported library-instance blocks while preserving the independently useful fixes. Rewrite PR #245's title, description and release note around the resulting behavior; keep it draft until its replacement candidate is qualified.

**Owned changes:**

- Remove `PlcLibraryInstanceGuard`, `PlcWriteTargetInspector`, `PlcWriteGuardInfo` and the closed inspection request/operation family; remove `inspect_plc_write_target` from worker/client dispatch, operation/capability catalogs, FakeWorker and inspection-only tests.
- Remove `plc_library_instance_edit` and `plc_library_test_instance_delete`, their planner inspection/decode path, execution call sites, and simulated-creation provenance used only to defer those inspections. Remove linkage/version inspection contributions to `plc_state_unverifiable`; leave its other existing predicates for PR 2's explicit classification instead of expanding PR 1 into a general state-guard redesign.
- Preserve `BlockImporter`'s late missing-target refusal, `BlockImportCoordinator`'s original fatal-exception propagation and cleanup, and the extracted `BlockTargetResolver.ResolveDeleteBlockGroup` path/alias behavior used by `BlockMutationService`. Do not claim that the resolver now guarantees stronger child uniqueness or race isolation.
- Preserve update-only targeting, current owner checks, full-export expected hashes, patch admission/resolution, import/source cleanup and transaction behavior. Do not replace removed guards with a fresh all-descendant linkage inventory.
- Add narrowly scoped fresh path/target/owner checks where source-block and type importers currently carry an earlier target across staging: before temporary source registration and immediately before Import/Generate. Reuse current resolver and native equality semantics, without linkage/version inspection or stronger child-folder uniqueness claims. This is an explicit update-only contract-preservation delta, not functionality extracted from the retired library inspector. Keep the existing XML/SimaticSD block late-null refusal.
- Preserve failed native import/generation as a failed attempt even if a later export contains the requested marker. Existing PLC failure-category enrichment is a separate follow-up unless a concrete success-reporting defect is found.
- Supersede ADR-0020 through the next unused ADR documenting the native-evidence rule; keep its historical reasoning visible. Correct the PLC reference, architecture and improvement log. Carry the standalone probe/source/evidence commits into the reworked PR without treating the inherited old guard candidate as approved.

**Regression and acceptance:** first make a formerly host-blocked linked/InWork apply test fail because no native attempt is reached; after removal it must reach the native stub and preserve its success or explicit refusal. Add import/generation-throws-after-observable-change regressions that remain failed and retain available outcome evidence. Keep late-null, fatal propagation, cleanup, patch/hash and target-resolution regressions. Remove inspection-only source links/stubs when unused, retaining real-importer test wiring needed by the preserved fixes.

Replace `PlcLibraryInstancePreviewTests` and guard-only tests with no-inspection/native-dispatch assertions; retarget `PlcLibraryImporterGuardTests` to the preserved importer contract. Keep and extend `BlockImportCoordinatorTests` for native exceptions despite successful final read-back. Add late-disappearance/owner-drift regressions before staging and Import/Generate, asserting no unintended create or native generation. Move device-alias/Software Unit group-path cases from inspector tests into actual deletion/resolution coverage.

Use the 28-case raw-native matrix as the behavior oracle, then qualify the changed public routes with plain/committed/InWork content controls, patch mapping, direct deletion and nested-group controls. Record actual tested rows and modal acknowledgements. Native-probe qualification alone is not public-tool acceptance, and no new guard is justified merely to avoid a native modal refusal.

**Release note:** "PLC writes now defer library-instance acceptance and InWork refusals to TIA Portal while retaining update-only targeting and cleanup protections."

### PR 2 - PLC direct apply and execution-derived verification

**Deliverable:** all 15 PLC operations apply without descriptive planning or replanning.

**Owned files/seams:** `PlcWriteDomain`, `PlcWritePlanner`, `PlcWorkingState`, `PlcVerificationPolicy`, `PlcSharedCompilation`, `PlcPatchExecutionPreparation`, `PlcWriteExecutionContract`, the affected worker mutation results, and shared verification seams under `Safety/Pipeline`. Add explicit test-project links for new host source files when required.

- Set the nonprompting apply path to `PlansBeforeApply=false`. Prepare each item from the current bound target immediately before its mutation. Keep preview planning as a separate consumer.
- Resolve public patches once against a fresh same-format whole-export hash and current anchors during execution preparation; do not reuse a preview's resolved content. Preserve audit of original and resolved requests, create-then-patch restrictions and current XML/source bundle rules.
- Derive canonical verification keys and possible-change/commit evidence from preparation and typed execution outcomes. Do not recreate `PlcWriteGuardInfo` or its inspection RPC inside a new execution envelope.
- Replace apply-time batch simulation/replanning with an execution ledger that supports later items referring to earlier creations and truthful supersession after partial failure.
- Preserve source staging/cleanup, shared-per-PLC compilation of committed work, fatal-finalization suppression, independent content hash/read-back reporting and effective budgets.
- Resolve the singleton-OB evidence gap and every remaining inventory/state block by the classification above. L6's old host refusal is not a passing native probe.

**Regression and acceptance:** `PlcDirectApplyTests` must reject any actual apply call to the descriptive planner/replanner with `descriptive planner called during apply`. Cover all 15 operations, later-item failure after earlier success, dependent creates, repeated targets, stale hashes/anchors, source partial commit, shared compilation and read-back omissions. Preview still produces the expected effects. Candidate live checks cover changed execution paths and identified native evidence gaps; untested formats/containers stay labelled.

**Release note:** "PLC apply now prepares and verifies current operations directly without building a descriptive preview."

### PR 3 - Network direct apply

**Deliverable:** all five Network operations prepare current execution state without a whole-call effect snapshot.

**Owned files/seams:** `NetworkWriteDomain`, `NetworkWritePlanner`, `NetworkExecutionPreparation`, `NetworkWriteExecutionContract`, `NetworkIdentityResolver`, `NetworkVerificationPolicy`, response/budget code and affected worker mutation results.

- Resolve current device/interface/subnet owners per item; derive verification keys and supersession from execution, including earlier successful settings in a failed configure.
- Preserve setter ordering, stop-at-first-native-refusal, typed `configureNetworkDeviceOutcome` validation and ignored-subnet-rename postconditions.
- Move planner-owned prepared recovery-budget admission into current execution preparation. Reserve/validate the protected partial-failure evidence before that item's native dispatch, retaining whole-request protected-summary admission. An oversized first item's prepared evidence sends no mutation; a later admission failure preserves any earlier successful items.
- Remove configuration/deletion consequence reads used only for descriptions. Incomplete consequence inventory cannot remain a block solely because the old planner required it; separate any actual identity or demonstrated native-hazard dependency.

**Regression and acceptance:** `NetworkDirectApplyTests` use the same forbidden-planner sentinel for all five operations. Cover oversized prepared evidence with zero native dispatch, create/configure/rename/delete chains, current target drift, silent rename failure, typed partial settings, malformed recovery evidence and supersession after possible mutation. Qualify connected deletion and partial configure through the candidate, preserving explicit native failures and collateral observations.

**Release note:** "Network apply now executes from current targets without collecting descriptive configuration and deletion plans."

### PR 4 - HMI direct apply

**Deliverable:** all nine HMI operations resolve owners and verify execution without public-read planning inventories.

**Owned files/seams:** `HmiWriteDomain`, `HmiWritePlanner`, `HmiExecutionPreparation`, `HmiWriteExecutionContract`, `HmiWriteCatalog`, `HmiVerificationPolicy`, response/budget code and worker outcome handling.

- Resolve the eligible HMI owner and actual item identity independently of `_planner.ResolvedHmiName` and presented effects.
- Retain fresh ownership/uniqueness checks, failure cleanup, partial `appliedProperties`, fatal precedence and attempted-item supersession.
- Keep content/reference descriptions for previews; remove apply dependence on the initial evidence set and cross-reference consequence inventory unless a specific retained check is independently justified. Do not add automatic Validate or compilation.

**Regression and acceptance:** `HmiDirectApplyTests` forbid descriptive planning for all nine operations and cover standalone/local-session eligibility, owner drift, create cleanup, partial updates, deleted references, ignored/failed property outcomes and cache invalidation. Candidate live checks inspect changed items and separate native write outcomes from subsequent Validate/UI compilation observations.

**Release note:** "HMI apply now resolves and verifies current targets without collecting descriptive preview inventories."

### PR 5 - VCI direct apply

**Deliverable:** all six VCI operations retain required scope/path/owner preparation without invoking descriptive workspace planning.

**Owned files/seams:** `VciWriteDomain`, `VciWritePlanner`, `VciExecutionPreparation`, `VciVerificationPolicy`, `VciWriteCatalog`, `VciGuardDefinitions`, and worker `VciDispatch`, `VciPlanner`, `VciScopeResolver`, `VciWriter`.

- Share the required native-adjacent scope expansion, leaf/path confinement, import filtering and owner rechecks directly with execution. Keep existing workspace-dependent ordering, without initial or dependent descriptive planning.
- Preserve native-only leaf invocation, sync status/adjacent checks, import transaction boundaries, partial outcome/leaf-failure reporting and Portal-loss breadcrumb/context invalidation.
- Classify exact-root conflicts, path-length/format rules and other semantic prefilters individually. Retain authorization/path-boundary checks; remove unsupported semantic convenience blocks. Known SimaticSD crashes require their exact observed predicate, not a blanket format claim based on one fixture.

**Regression and acceptance:** `VciDirectApplyTests` forbid all initial/dependent descriptive planner calls for the six operations. Cover dependent workspaces, native duplicate refusal, exact/nested root handling, path escape/ADS denial, partial leaves, malformed evidence and Portal loss without replay. Reuse documented fatal evidence; qualify changed safe candidate routes without deliberately recreating a known crash.

**Release note:** "VCI apply now performs required scope checks directly without descriptive workspace planning."

### PR 6 - lifecycle separation, Library qualification and the all-operation milestone

**Deliverable:** all 63 operations satisfy the common apply policy, with current confirmations retained and compilation explicitly excluded.

**Owned files/seams:** `LifecycleWriteDomain`, `LifecycleExecutionPreparation`, `LifecycleBindingStrategy`, `LifecycleEffects`, lifecycle client/worker preparation, `WriteRun`, plus `LibraryWriteDomain`/`LibraryVerificationPolicy` only where the audit identifies a real gap. Add `AllMutationApplyPolicyTests` and lifecycle/direct-Library regression coverage.

- Extract source/destination, ownership, dirty-state and binding-transition checks required for execution from descriptive lifecycle effects. Full-mode lifecycle skips descriptive planning.
- Keep all six read-write project lifecycle confirmations, Library's current one-confirmation batch behavior for its six global lifecycle operations, and post-acceptance consequence comparison. A changed consequence still requires the existing refusal/reconfirmation behavior; do not replace the detailed prompt with a minimal prompt.
- Qualify all 22 Library operations, including all eight type operations and both metadata operations, on its existing direct execution path. Do not add planning, duplicate native checks or refactor correct code simply to resemble another domain.
- Revisit Library semantic gates using its native reports: distinguish known silent renaming/crash protections, documented admission choices, explicit native refusals and unsupported restrictions.
- Add an exhaustive operation/discovery matrix that fails with `Unclassified mutation operation` if any writable operation lacks a policy row. Test modes, available container kinds, direct/preview behavior and confirmation counts. Assert `compile_check` has no descriptive planner, dry-run preview or reference registration.
- Measure representative direct and preview-then-direct workflows: argument/response bytes, worker calls and elapsed time. State actual conditions; byte counts are not model token counts.

**Regression and acceptance:** all 63 catalog rows pass the offline apply-policy matrix; preview still describes; prompting calls still plan/recheck; nonprompting calls never call a descriptive planner/replanner. Live qualification targets changed lifecycle paths and Library gaps, using owned disposable copies/destinations where save/close would otherwise affect the already-modified source project. The native work must stay within the reviewed target/operation authorization. Record unsupported/unexecuted rows instead of claiming all-container acceptance.

**Milestone gate:** independent review accepts the complete operation matrix, check/evidence inventory, candidate verification, response/audit contracts and actual work measurements before reference implementation starts. Publish the resulting common-execution decision in the existing durable documentation structure.

**Release note:** "All mutation tools now separate descriptive preview from nonprompting apply while retaining lifecycle confirmation and required execution checks."

### PR 7 - exact preview references across all 11 mutation/lifecycle tools

**Deliverable:** one shared host-session reference mechanism on the entire 63-operation surface, after the standardization milestone. A reference is saved input, not permission and not an executable saved plan.

**Owned files/seams:** proposed `WritePreviewStore`, `WritePreviewModels`, `WriteMutationDisposition`, existing `WriteRecords`, `IWriteDomain`, `WriteExecution`, `WriteRun`, audit/DI, binding/runtime epoch handling, closed argument decoration, all five batch tool registrations, all six scalar lifecycle tool registrations, and their schemas/contracts/tests.

Implement and review in these internal steps within this one PR:

1. Immutable canonical request snapshots and bounded storage; exclusive attempt ownership; expiry/context invalidation and retirement.
2. Integrate reference resolution with the same direct execution path, confirmations, budgets, canonical delivery and audit correlation. Current preparation and execution checks run again.
3. Expose mutually exclusive complete-request/reference sources across all 11 tools. Batch calls accept `operations` or `previewId`; scalar lifecycle calls retain their existing command form, including valid empty direct arguments, or accept ID-only input. Reference apply permits omitted/false `dryRun` only.
4. Qualify every operation, all context/retirement/budget branches, actual discovered schemas, and representative direct versus preview-reference workflows. Publish durable contracts and keep compilation outside the feature.

Carry forward these agreed rules:

- One session store, 16 entries and 16,777,216 combined canonical UTF-8 request bytes, including reservations and in-flight entries. No eviction of unexpired entries, persistence or result cache. IDs use `wp1_` plus 43 base64url characters from 32 random bytes; absolute monotonic lifetime is 10 minutes and is never renewed.
- Reserve and deep-snapshot before asynchronous preview work, and use that restored immutable request for the preview itself. Ground the worker generation without changing Portal attachment solely to publish a reference.
- Bind a reference to its original tool, exact binding snapshot and session runtime/context epoch, including the original unbound context for open/create. Switching away and back, worker/Portal restart/loss/recovery or server restart invalidates it. Ground the worker generation without opening a project; intended binding changes made by an admitted lifecycle command remain legitimate execution.
- During reference apply, reject configured-to-verified promotion or recovery that changes the saved source context; do not migrate the reference into the new context. Distinguish this from the intended native attachment/binding transition performed by the admitted lifecycle command itself.
- Publish `previewId`/`previewExpiresAt` together only when the complete request, required evidence and protected summaries survive budgeting. Shortened diagnostic excerpts alone do not prevent publication. Missing required evidence does; never publish an unexplained failed preview as executable.
- Apply restores exact original items, including order, IDs, selectors, hashes and patch edits. Do not store a native handle, reuse a descriptive plan as authority, or reuse a preview-resolved patch in place of fresh hash/anchor resolution.
- Claim the ID exclusively before asynchronous preparation/confirmation; concurrent losers get `preview_in_use` without prompts or failure-count changes. Recheck expiry/context through preparation and immediately before first dispatch. Expiry prevents first dispatch but does not independently interrupt a batch whose mutation has already begun.
- Retire after success, including no-op success, or any partial/possible/unknown mutation. A first failed attempt with affirmative whole-attempt zero-change proof may retry; the next such failure retires it. Pre-dispatch decline/cancel neither increments nor resets that failure count. Native exception type alone does not prove zero change.
- Initially allow failed-attempt reuse only when authoritative host/transport evidence proves no mutation request was sent and the whole attempt made no operation-owned change. Include earlier items, staging/output files and lifecycle effects; exclude independent audit bookkeeping. A target-only mutation stamp, native exception, or successful cleanup is insufficient. Raw argument-shape rejection does not claim the ID or change its failure count. Completion is idempotent and accepts only the winning attempt token.
- Keep `preview_unavailable`, `preview_store_full`, `preview_in_use` and changed-context `binding_conflict` canonical. Protocol/transport uncertainty cannot revive an ID. Keep one delivered canonical document and optional audit ID correlation, without another audit copy of the full source content.
- Final publication rechecks cancellation, expiry and context, then activates once and serializes the canonical document. Serialization failure removes the activated entry; audit append failure does not falsify a successfully delivered receipt or prove that the client received it.
- Finalize every winning apply attempt on all exits, including cancellation and exceptions in preparation, confirmation, mutation, verification, budgeting and serialization. Never strand an in-flight claim or revive an ID after success/possible mutation merely because response delivery failed.

**Regression and acceptance:** all 63 rows exercise direct and reference input; compilation is excluded. Cover closed argument alternatives, exact immutable input, optional excerpt truncation versus required evidence loss, wrong-tool/context/restart/unbound cases, two zero-change failures separated by decline, success/no-op retirement, possibly-sent timeout, partial batch change, concurrent attempts, expiry while prompting, audit/serialization failures and quota boundaries. Preserve native/postcondition/partial-outcome truth independently of delivery success.

**Release note:** "All mutation tools can apply an exact preview through a short-lived previewId while repeating current execution checks."

## Contract and schema rollout

Keep the previously reviewed normalization targets, subject to checking what has actually been published when each PR starts:

| PR | Write contract target |
| --- | --- |
| 1 | Existing versions; removal of the unsupported guard behavior does not invent a reference contract |
| 2 | PLC `3.0` |
| 3 | Network `3.0` |
| 4 | HMI `3.0` |
| 5 | VCI `3.0` |
| 6 | Project lifecycle `2.0`; Library remains `2.0` because its apply rule already exists |
| 7 | PLC/Network/HMI/VCI `3.1`, lifecycle `2.1`, Library `2.1` |

Do not increment again merely because unreleased work was split into another PR. Read and compilation versions stay unchanged. Generate changed schema snapshot nodes through real production `ListToolsAsync`; keep raw-shape rejection, entered denial, attempted failure, delivery omission and audit truth distinct. Any new worker evidence is strictly typed/validated and registered in conditional-member tests, never forwarded as arbitrary JSON.

## Verification and delivery rules

For each behavioral PR, first observe a meaningful failing regression, implement the smallest scoped change, run focused tests, and independently review the changed execution/identity/protocol paths. Assert nonzero selected test counts. Examples of focused commands after adding the named suites are:

```powershell
dotnet test TiaMcpServer.Tests --filter "FullyQualifiedName~PlcDirectApplyTests"
dotnet test TiaMcpServer.Tests --filter "FullyQualifiedName~NetworkDirectApplyTests"
dotnet test TiaMcpServer.Tests --filter "FullyQualifiedName~HmiDirectApplyTests"
dotnet test TiaMcpServer.Tests --filter "FullyQualifiedName~VciDirectApplyTests"
dotnet test TiaMcpServer.Tests --filter "FullyQualifiedName~AllMutationApplyPolicyTests"
```

Run the owning PR's full required checks serially:

```powershell
dotnet restore TiaMcpServer.slnx
dotnet build TiaMcpServer.slnx -m:1 /p:UseTiaPortalReferenceStubs=true
dotnet test TiaMcpServer.Tests --filter "Category!=Packaging"
dotnet build TiaMcpServer.slnx -m:1 /p:TiaPortalV21Dir="C:\Program Files\Siemens\Automation\Portal V21\PublicAPI\V21\net48"
python -I scripts/verify-docs.py --archive-tag docs-archive-2026-10-30
git diff --check
```

Run the packaging category only when its repository-defined trigger files change. Measure materially changed production logic against the repository coverage gate. Static/stub/installed-reference tests do not establish live acceptance.

Live engineering is serial and candidate-specific. Inspect existing reports before designing another probe; keep raw native calls separate from proposed guards. Record native return/error, possible mutation, requested postconditions, collateral/linkage effects and observation stage separately. Restore owned fixtures and verify the scoped baseline; do not save/close the previously modified source project merely to simplify cleanup. Fresh authorization is needed only for a genuinely new target or destructive scope not already authorized, not for repeating an approved scoped check.

Each PR includes its one release-note sentence, focused/full verification and a dated scoped acceptance report. Update the existing operation reference, architecture/ADR and improvement log where behavior changes. Preserve dated old reports as history. Keep raw payload inputs byte-exact and distinguish retained native evidence from generated selections and transient MCP/restoration traces.

Commit each implementation/fix step using conventional messages. Keep PR #245 draft during rework; rewrite its final title/body for its final scope. Remote writes follow the user's actual authorization. Before a PR merges, move lasting material to the established durable documentation and prune that PR's transient working files. Preserve this reviewed sequence in commit history and carry remaining tasks into their owning branches; transient plans remain absent from `main`.

## Approval and execution boundary

The user approved this plan and authorized implementation on 2026-11-28. Implement PRs 1-6 in the stated order, with scoped verification and separate PR delivery. Review the all-operation standardization milestone before starting PR 7. Existing target-specific live-test and PR #245 delivery authorizations remain in force; a genuinely new target or destructive scope still needs its own authority.
