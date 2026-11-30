# PR4 HMI direct apply

Status: ready for review

Spec: [PR4 rollout design](../../../priv/2026-11-29-write-execution-rollout-design.md)

## Goal

Execute all nine `hmi_write` operations against current TIA Portal targets without collecting public-read planning inventories for actual apply.

## Architecture

The shared guarded pipeline uses `HmiWritePlanner` for `dryRun:true` and sends each original apply item to the existing HMI mutation worker in caller order. The worker resolves the current Unified HMI and operation target and returns internal execution evidence alongside the existing result or failure. The host uses that evidence for trusted and superseded verification under the same binding lease.

## Constraints

- Publish `hmi_write` contract `3.0`. Keep `hmi_read` at `1.1`, the nine public operation names, request fields, default apply, explicit nulls, and the 1–50 unique-ID limit. Use the same path for verified standalone projects and eligible local sessions.
- Retain the shared shape, access, binding and audit gates, first-failure stop, and zero elicitation in read-write and full. There is no batch rollback, automatic replay, automatic Validate, HMI compile, or new public read-back call.
- Portal decides semantic acceptance. A demonstrated crash or silent failure and an independently reproduced native case are prerequisites for any new behavior guard under [ADR-0021](../../adr/0021-native-evidence-before-write-guards.md). PR4 introduces no such guard.
- Preserve the existing typed rejection, partial outcomes, failed-create cleanup, cache invalidation, and Portal-loss precedence. Keep internal execution evidence out of the public result schema.
- Use the PLC and Network direct-apply paths as shared pipeline precedents. Keep HMI-specific identity, budget, outcome and verification policy in the HMI domain.

## What moves to preview and what stays in apply

| Check or evidence | Preview (`dryRun:true`) | Actual apply |
| --- | --- | --- |
| Shape, access, limits and binding | Shared admission and a pinned verified binding | Same admission and lease. Invalid shape, denied access and initial binding failures remain root errors. |
| HMI device inventory | `list_hmi_devices` resolves the preview selector and contributes completeness evidence. | Resolve the original omitted, software-name or device-name selector against the current `ProjectBase` immediately before each item. Require one eligible, unique Unified HMI. |
| Table tree, tag/alarm details and old values | Keep `list_tag_tables`, targeted `get_tag` / `get_alarm`, and caller-order simulation for effects, target failures and dependencies. | Use only the worker's strict current target/owner lookup. Resolve an existing table, tag or alarm of the selected kind for updates/deletes and the optional existing group path for table creation. Earlier items can create or rename later targets. |
| Child tags, alarm triggers and cross-references | Keep table-child inventory, alarm scans, targeted cross-reference queries and the initial 200-query cap. Keep `hmi_deletes_table_contents` and `hmi_deletes_referenced_tag` advisories. | No consequence inventory, cross-reference or alarm-trigger scan. For table-delete verification, probe only tags successfully written earlier in the batch that could belong to the selected table. An available correctly selected native delete proceeds even if preview would block on inventory. |
| Evidence completeness | Keep `hmi_state_unverifiable` for incomplete required observations, the query cap and stale trigger-to-reference evidence in simulation. | Public inventory completeness is irrelevant. An unavailable or ambiguous native target, owner or required destination fails at that item's turn. |
| New names, placement and HMI properties | Describe proposed changes and known consequences. | Portal decides duplicate or colliding names, default-table deletion, tag-create table placement, connection and binding properties, and class/trigger/member semantics. Keep shape constraints and worker culture lookup at the existing property stage. A missing tag-create table still reaches native `Tags.Create`. |
| Execution outcome and apparent changes | No mutation, execution evidence or verification. | Preserve setter order, partial property outcomes, identity-checked cleanup, cache invalidation and Portal-loss handling. Actual responses use `effects:[]` and no preview guards. |

Once execution starts, a current-target refusal or a native refusal is an ordered failed item, including at the first item. The root has `phase:"applied"`, `success:false`, `error:null` and MCP `isError:false`. The unattempted suffix is skipped. Existing `target_not_found`, `target_ambiguous` and `target_kind_unsupported` distinctions apply. An omitted selector with no Unified HMI remains `target_not_found`; a unique explicit Classic selector remains `target_kind_unsupported`.

## Task 1: Put the preview boundary at the shared pipeline

Files: `TiaMcpServer/Hmi/HmiWriteDomain.cs`, `TiaMcpServer/Hmi/HmiWriteCatalog.cs`, `TiaMcpServer/Hmi/HmiWriteTools.cs`, `TiaMcpServer.OpennessWorker/Openness/Hmi/HmiWriteDispatch.cs`, `TiaMcpServer.OpennessWorker/Openness/Hmi/HmiSoftwareLocator.cs`, `TiaMcpServer.FakeWorker/Hmi/HmiWriteRoundtripScenario.cs`, `TiaMcpServer.Tests/Hmi/HmiGuardedWriteMcpTests.cs`, `TiaMcpServer.Tests/Hmi/HmiGuardedWriteDomainTests.cs`, and `TiaMcpServer.Tests/Hmi/HmiSoftwareLocatorTests.cs`.

Interfaces: `HmiWriteDomain.PlansBeforeApply(IReadOnlyList<HmiWriteOperationRequest>)`, `HmiWriteCatalog.ToWorkerRequest(HmiWriteOperationRequest)` for apply, `HmiWriteDispatch.Write(ProjectBase, string, HmiWriteRequestInfo)`, and `HmiSoftwareLocator.FindUnique` for strict current lookup. Preserve the preview conversion's resolved name when needed for effect calculation.

- [ ] Extend the existing all-nine MCP fake-worker test to record methods after explicit bind. Require the nine requested mutation methods in order, even when the fake refuses planner reads. Assert empty effects/guards, no read or compile/Validate RPC, no elicitation, and an equivalent dry run that emits effects or blocks on incomplete evidence without mutating. Expect the actual-call assertion to fail on the baseline at the initial HMI inventory.
- [ ] Override `PlansBeforeApply` with `false`. Keep planner output and guard evaluation on the preview path. Forward the original optional HMI selector and the existing normalized write fields, including event-text wrapping, to the worker. Remove apply's dependence on `ResolvedHmiName` and preview effects. Finish the execution-based verifier in Task 2 before committing the direct path.
- [ ] Use current native HMI discovery through the existing engineering-root path. Resolve by software or device name, including a device alias that uniquely selects an HMI whose software name is shared. Preserve omitted Classic-only and explicit Classic categories without changing read behavior. Pin tests for omitted, ambiguous, unsupported and device-alias cases and for both verified container kinds.
- [ ] Make fake apply selectors match those rules and make missing update/delete targets refuse instead of silently succeeding. Assert first- and middle-item target refusals, skipped suffix, preserved prefix and zero replay. Keep the existing preview tests for incomplete inventory, paged reads, target-first denial, changed trigger evidence and the 200-query limit.
- [ ] Run the HMI tests again after Task 2 wiring. Commit the green direct path and execution evidence together as `feat: execute HMI writes against current targets`.

## Task 2: Record worker identity and mutation evidence

Files: `TiaMcpServer.Contracts/Hmi/HmiWriteExecutionInfo.cs` (new), `TiaMcpServer.Contracts/Hmi/HmiWriteInfos.cs`, `TiaMcpServer.Contracts/Worker/WorkerResponse.cs`, `TiaMcpServer.OpennessWorker/Program.cs`, `TiaMcpServer.OpennessWorker/Openness/Hmi/HmiWriteDispatch.cs`, `HmiWriteRun.cs`, `HmiTagTableWriter.cs`, `HmiTagWriter.cs`, `HmiAlarmWriter.cs` and `HmiTextMapper.cs` in the same worker directory, `TiaMcpServer/Worker/WorkerCallResult.cs`, `PersistentWorkerTransport.cs` and `OpennessWorkerClient.Domains.cs` in the host worker directory, `TiaMcpServer/Hmi/HmiWriteExecutionContract.cs` (new), `HmiWriteDomain.cs` and `HmiVerificationPolicy.cs` in the same HMI directory. Extend `HmiTagTableWriterTests.cs`, `HmiTagWriterTests.cs`, `HmiAlarmWriterTests.cs`, `HmiVerificationPolicyTests.cs`, `HmiGuardedWriteMcpTests.cs` and `WorkerExecutionTests.cs`, with a new `TiaMcpServer.Tests/Worker/HmiWriteExecutionContractTests.cs` for the wire contract.

Interfaces: add a conditional worker-only `HmiWriteExecutionInfo? HmiWriteExecution` envelope member. It carries required `MutationState` (`none` or `possible`), an explicitly nullable target with device/software owner, object kind, alarm kind and original/observed resulting names, and any observed affected tag names on table delete. Add an internal `TagCandidates` member to `HmiWriteRequestInfo` for table delete only, holding canonical owner/name pairs from earlier successful writes. Follow the Network execution envelope and dispatch-state precedent. Use `TrustedWriteVerifier` through HMI's `IWriteVerificationPolicy<HmiWriteOperationRequest>`. `HasReadBack` stays false.

- [ ] Add failing tests for a resolved target missing before mutation, a native write throwing before the first completed property, a rename followed by a failing property, a multi-culture stage failing after its first culture, and a table delete following a table rename and earlier tag write. Expect the baseline to lack execution-state/identity evidence and to rely on planned names and removed-tag inventory.
- [ ] Capture the observed HMI device/software pair from strict discovery. Preserve table-name uniqueness, the exact-first tag lookup and unique case-insensitive fallback, and strict alarm lookup within the selected kind. Perform existing-object and group resolution before marking mutation. For creates, record the attempted target from the resolved owner and the returned object's name when available. For renames, record the prior name and observed name from the selected handle after the setter. Observation supports verification and does not add a silent-rename veto.
- [ ] Before deleting a table, check at most the 49 owner/name pairs from earlier successful tag items. Each earlier success contributes its one observed resulting name, and duplicate pairs are collapsed. After resolving the current table and HMI, filter candidates by observed owner. Use targeted `HmiTagTable.Tags.Find` against that table and confirm the found tag's `TagTableName` matches the selected table. Record current matches for supersession, including after table renames. Never enumerate all table tags for this purpose. When an observation is unavailable, retain possible-mutation context without claiming membership or adding a new delete veto. Keep canonical key segments delimiter-safe and isolate HMI owners and discrete/analog kinds.
- [ ] For renames, use the actual prior and observed resulting names. When mutation is possible and the resulting name cannot be observed, a bounded same-owner requested name can represent a possible match. For a failed creation with no returned handle, distinguish the requested name from observed object identity and never claim an existing object was created by this call.
- [ ] Stamp `possible` just before the first native Create, Delete or setter, including immediately before each text item's native assignment when no earlier stage marked it. Missing culture before the first assignment can remain `none`; a failure after an earlier culture or stage remains `possible`. Never clear this state on native failure or successful cleanup. Keep the current outcome stages and the cleanup rule that checks the found object against the exact created handle before deleting it. Preserve invalidation of the selected HMI's cached reads in dispatch's `finally`.
- [ ] Carry execution evidence independently of the public outcome through the existing worker execution wrapper. Preserve `EngineeringTargetInvocationException` → `engineering_rejected`, other Siemens engineering failures → `worker_operation_failed`, and `portal_lost` precedence. Classify by type. Keep the allocated outcome in the request-scoped worker evidence so the outer dispatch can attach it after classification if loss interrupted identity observation or cleanup. Let fatal cleanup errors escape the current broad catch and avoid reporting interrupted cleanup as complete. Inject identity-read and cleanup loss after allocation and assert `portal_lost`, preserved stages, `possible` and no `engineeringError`.
- [ ] Validate the typed internal envelope before using it. Reject malformed, duplicated or contradictory evidence as a protocol failure without echoing it and carry the dispatch state through failed decoding. Treat `NotSent` and valid worker `none` as no mutation, and Sent/Unknown without reliable evidence as possible. Use fallback key matches only for compatible known owners and plausible targets. Where identity cannot be established, retain the shared possible-mutation warning and do not claim a precise object match.
- [ ] Register `WorkerResponse.HmiWriteExecution` and any other new conditional wire members in `TiaMcpServer.Tests/Json/ConditionalMemberRegisterTests.cs`. Assert neither the execution evidence nor the delete candidates appear in the public MCP schema or response.
- [ ] Verify completed items as `trusted` or `superseded`. A table delete can supersede prior writes to observed member tags. A tag write affects its own identity key. Test table rename then delete, failed later writes with mutation possible, confirmed no-mutation refusal, sibling-table isolation, delete/recreate of the same name, HMI aliases, and equal alarm names of distinct kinds. Failed and skipped items themselves get no verification entry.
- [ ] Run targeted writer, verifier and transport tests, then the Task 1 fake-worker assertions. Include loss of the current attachment with an available outcome, stale/disposed attachment boundaries, no further mutation dispatch and binding/cursor invalidation. Commit together with Task 1 after the tests are green.

## Task 3: Publish and test HMI write 3.0

Files: `TiaMcpServer/Hmi/HmiWritePayloadBudget.cs`, `TiaMcpServer/Hmi/HmiWriteModels.cs`, `TiaMcpServer/Hmi/HmiWriteTools.cs`, `TiaMcpServer.Tests/Hmi/HmiWriteBudgetTests.cs`, `TiaMcpServer.Tests/Hmi/HmiGuardedWriteMcpTests.cs`, `docs/SupportedOperations/HMI_OPERATIONS_SUMMARY.md`, `docs/ARCHITECTURE.md`, `AGENTS.md` and `CHANGELOG.md`.

Interfaces: `HmiWriteContractVersion.Current`, `HmiWritePayloadBudget.MeasureProtectedCore` and `Apply`, and existing `StructuredToolResult` plus audit v2.

- [ ] Add tests for version `3.0` on preview, apply and denial, `hmi_read` still at `1.1`, canonical text and structured-content equality, exact audit request/document/hash, and omitted engine evidence never appearing in public output. Assert existing `none` / `policy` audit confirmation in read-write / full. Expect version and actual-effects assertions to fail against baseline.
- [ ] Separate preview reservation for effects/guards from actual admission. Keep protected encoded IDs, status summaries and existing partial-outcome/omission behavior under effective item/document limits. Test worst-case escaped IDs, oversized optional diagnostics and inner chains, tight configured budgets, partial outcome stage order and retained item truth when delivery is incomplete. Preserve validation before any worker write.
- [ ] Set the version and update tool descriptions, the HMI reference, architecture/project instructions and change log. Document the root-versus-item failure boundary and the independent Validate/compile workflow. Use this release note. **HMI apply now resolves and verifies current targets without collecting descriptive preview inventories.**
- [ ] Run sequentially from the solution root:

  ```powershell
  dotnet restore TiaMcpServer.slnx
  dotnet build TiaMcpServer.slnx -m:1 /p:UseTiaPortalReferenceStubs=true
  dotnet test TiaMcpServer.Tests --filter "Category!=Packaging"
  ```

- [ ] Check the diff and commit as `feat: publish HMI write contract 3.0`.

### Offline operation matrix

The synthetic MCP batch and worker doubles must assert native call order, actual receipts and final state. A standalone fake result without the corresponding worker test does not qualify an Openness code path.

| Public operation | Required offline control |
| --- | --- |
| `create_tag_table` | Root/group create, returned identity and native duplicate refusal. Missing group refuses before Create. |
| `update_tag_table` | Rename a just-created table, select it by the new name and distinguish colliding native rename from ambiguous selection. |
| `delete_tag_table` | Delete a renamed table holding an earlier changed tag. Preserve separate sibling results. Surface native default-table refusal. |
| `create_tag` | Use a table created earlier in the call. Assert native missing-table/duplicate rejection and a later setter failure with guarded cleanup. |
| `update_tag` | Rename, then apply fields in the established order. Inject native case-only rename refusal and exercise a partially applied culture stage. |
| `delete_tag` | Resolve a renamed tag anew and delete it. Missing/ambiguous targets stop before Delete and a native failure preserves evidence. |
| `create_alarm` | Create discrete and analog alarms, including equal names in separate kinds. Inject native duplicates and post-Create cleanup paths. |
| `update_alarm` | Update/rename both kinds with applicable fields in writer order, including a later native setter failure. |
| `delete_alarm` | Delete both kinds by current name, including an analog/discrete equal-name pair selected by kind. Check that the other kind survives. |

## Task 4: Qualify a frozen candidate in live TIA

Files: use existing HMI replay inputs and `scripts/timing/workloads/hmi-write.json`; adapt `scripts/timing/measure_write_timing.py` for phase/version-aware effects and UTF-8 bytes if reusing the generic runner. Write a new HMI direct-apply report under `docs/superpowers/acceptance/reports/`. Keep working captures under the existing private artifact or transient evidence paths.

Interfaces: public MCP `hmi_write`, `hmi_read`, `bind_project` and `get_project_status`, exact canonical response and audit v2, explicit Validate through its existing read surface, plus separately authorized maintainer UI compile if needed for a positive control.

- [ ] Use the [October independent native checkpoint](../acceptance/reports/2026-10-29-hmi-write-checkpoint-probes.md) and [public MCP acceptance report](../acceptance/reports/2026-10-30-hmi-write-native-rejections-live-verification.md) as baseline evidence for unchanged native calls. Recreate fixtures from the reports if the old local captures are absent. Run new public MCP controls through PR4. Repeat direct Openness probes if proposing a change to a native behavior guard.
- [ ] After fixture authorization, freeze the baseline and candidate versions, commits and installed host/worker hashes built against installed V21 references. Select a disposable standalone Unified AP21 fixture with known cultures, PLC connection, internal and bound tags, a nested table group and referenced tags. Record the Portal/Openness versions, exact PID and project path, verified binding, clean saved hash and complete relevant baseline inventory. Reuse the [Network replay preflight and restoration procedure](../../../scripts/probes/network-direct-apply/README.md) with HMI-specific checks.
- [ ] Replay the cases below serially. Capture exact arguments, canonical text and structured content, typed failures and diagnostics, audit/document hash, verification and fresh observed project state. Assert the current case changes only its intended scope. Before a rename/delete, collect an HMI page cursor. After the write, require `snapshot_unavailable` for that continuation and verify the change with a fresh unpaged or first-page request. Compare effect/guard behavior on a matched preview before apply.
- [ ] For every case, inspect landed state separately before restoration, regardless of category or cleanup report. Stop on identity drift, timeout, Portal loss or uncertain state. Do not replay. Inspect independently, then use the authorized fixture discard/reopen procedure and recheck the saved hash and exact baseline inventory. Never save a mutated fixture solely to simplify recovery.
- [ ] Benchmark frozen 2.0 versus 3.0 using matched H1 single internal-tag create, H2 mixed writes, H3 referenced table delete and H4 dry run from the existing workloads. Use one excluded warm-up and at least three measured paired repetitions per workload, alternating baseline/candidate order and restoring each run. Record exact canonical UTF-8 bytes, client elapsed, audit wall/item timings and worker method counts from an exact offline trace or enabled live trace, labelled by source. Report median and range by workload. The timing driver's effects assertion must allow `[]` for 3.0 apply. Keep negative functional cases out of the positive timing loop.
- [ ] Publish the report with all case outcomes, fixture restoration, measurements and explicit coverage limits. Keep raw MCP captures, audit logs, timing output and private project data out of tracked files. Before pushing docs, run `python -I scripts/verify-docs.py --archive-tag docs-archive-2026-10-30`. Commit qualified evidence as `docs: record HMI direct apply acceptance` and prune transient files before merge under the repository lifecycle rule.

### Live acceptance cases

| Case | Expected public result and independent observation |
| --- | --- |
| All-nine success (L1) | Replay the existing 11-item table/tag rename and dependent alarm/delete sequence. All nine names occur and succeed. Check the four trusted and seven superseded entries for the original L1 sequence, surviving tag properties and alarm trigger, deleted objects and clean fixture Validate. Include an analog update and cleanup as a separate positive control so both alarm kinds are exercised beyond creation. |
| Native duplicate and ordered stop (L2/L3) | Keep the five successful prefix items, fail the sixth duplicate-tag create with `engineering_rejected` / `EngineeringTargetInvocationException`, skip the six-item suffix. Fresh reads confirm the prefix and intact original duplicate target. Matched L3 preview mutates nothing and reports effects/guards only. Run at least one actual control in read-write with zero elicitation. |
| Native delete refusal (P14) | Delete the built-in default table in the disposable fixture. Expect the native rejection at Delete and verify the original table and all current children remain. |
| Native setter refusal and cleanup (P15-create) | Create a bound tag with `DataType` also supplied. Expect the native rejection at `DataType`, completed binding stages, cleanup marked `deleted` and fresh absence of the newly created tag. |
| Partial update (R1) | Replay the rename and culture-stage failure sequence. Check completed `Name`, failed `Comment`, landed name and first culture, earlier result superseded, suffix skipped and original culture outside the attempted prefix preserved. This worker refusal is distinct from the typed native refusal controls. |
| Referenced deletes (L4) | Preview shows table contents and referenced-tag advisories. Actual delete proceeds with `effects:[]` and no preview guards. Confirm targets/children are absent and run separate Validate to observe the expected dangling trigger diagnostics. |
| Portal accepts unresolved reference (P19) | Submit an alarm class that does not resolve in the fixture. Verify Portal's accepted value with a fresh read and the separate Validate diagnostic. Restore the fixture. |
| Current target refusal and cache | Place an absent update/delete target after a successful create. Verify ordered `target_not_found`, one preserved prefix and a skipped suffix. Verify default and explicit HMI alias selection against the same owner. Read after a rename/delete with the cache previously warmed. |
| Local-session smoke (L5) | With an authorized disposable local session, repeat table/tag create and fresh read/Validate, plus one independent update or delete. Record local owner/binding and restore via its approved workflow without checking in. If such a fixture is unavailable, state that candidate local-session coverage is offline only. |

The live matrix covers the supported operation names and selected native rejection paths. Ambiguous owners, races, Portal-loss and injected transport or cleanup faults are offline acceptance scenarios. The live report must retain the existing limits for connection-only assignment and broader member rebinding unless separately qualified.
