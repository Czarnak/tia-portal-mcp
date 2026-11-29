# PLC direct apply: candidate verification

Date: 2026-11-29. **Scoped PASS for the frozen candidate, offline gates and recorded live/restoration cases.** All 15 public PLC write operations have successful positive controls on the recorded standalone disposable target. This does not qualify every format, container, CPU or failure path.

## Candidate and scope

Candidate source is `09a280f80c2c1b0d09faa082bdc9f7771c6d4f79` on `feat/plc-direct-apply`; its last product change is `94d9d0e8`. The installed-reference Release artifact manifest has SHA-256 `7f7cb22a15acc54354a98b356443108d9d8fab63ef5bdf89738fcbf7fbd78525`. Host and worker were frozen together. Exact authorised project/library paths and process identities remain in ignored local receipts.

The fixture helper was separately frozen from unchanged probe sources. Its executable SHA-256 is `68957a2d1ec158084a198f1429c15b2a6f441f7e557759f007fa39fc20a3f64d`; its source manifest SHA-256 is `4f6db83df4258d6b75aa4b888ee122fb037fc1d83b43182e3d92ae12ac85a998`. The [retained native observations and fixture inputs](inputs/2026-11-29-plc-direct-apply/README.md) distinguish helper inspection from candidate mutation outcomes. Their manifest SHA-256 is `b08dfb805cdc6cb5f9d89f3f71009c64841d9f16e0e75d3644254e07c315ef52`.

The candidate changes PLC write contract `2.1` to `3.0`; PLC read remains `1.0`. Actual apply prepares each current item directly, without descriptive planning/replanning, and returns `effects:[]`. Preview retains consequences, guards and effects. Binding, caller ordering, first-failure stop, hashes, patch anchors, target/owner identity, cleanup and no-rollback/no-replay rules remain.

Internal typed worker evidence replaces planned effects as the source of canonical target identity and possible-mutation state. The state becomes `possible` before the first native mutation boundary, temporary-source registration included, and cleanup does not reset it. Confirmed no-change refusals do not supersede earlier success; uncertain or partial attempts can. An interrupted rename clears the cached target until a fresh `Name` read establishes its observed identity. This evidence adds no public inspection RPC or response member.

Unsupported singleton-OB vetoes and descriptive old-constant-value/descendant gates are removed. Portal decides semantic acceptance. Empty fresh concurrency exports still fail before mutation; this preserves the former usable-export requirement without treating response size as a write limit. Valid fresh whole-export hashes remain usable across different response budgets.

Compilation stays direct. Existing per-operation/shared source compilation and content verification policy remain; no preview reference mechanism is included. [ADR-0023](../../../adr/0023-direct-plc-apply-with-execution-evidence.md) records the execution decision, and [ADR-0021](../../../adr/0021-native-evidence-before-write-guards.md) remains the native-guard policy.

## Offline evidence

| Gate | Recorded result |
| --- | --- |
| Final full non-packaging suite | 9,608 passed, zero failed |
| CI-included line coverage | 95.38%: 13,761 / 14,427 lines; above the 80% gate |
| Source-linked worker-focused suite | 1,061 passed, zero failed |
| Materially changed worker-file line coverage | 93.24%: 1,325 / 1,421 lines |
| Final serial stub Release solution build | Zero errors, 15 warnings |
| Final serial installed-reference Release solution build | Zero errors, 15 warnings |
| Production output-schema probes | Current and `2025-11-25` protocols passed |
| Actual paired worker protocol smoke | 31 responses, all 14 mutation methods denied in read-only, exit 0; no native engineering dispatch |

The worker coverage report excludes the actual worker `Program` wrapper. The smoke exercise covers real sequential dispatch/denial and evidence isolation; positive native paths are covered only by the live cases below. Stub, double and protocol checks are not Siemens runtime qualification.

Packaging checks were not triggered: the project-file change adds test source links; no product project, packaging script or reference-stub input changed. Independent host/shared-pipeline, worker, wire, documentation and final source reviews found no remaining blocker. Later report/index/pruning commits change documentation only and reuse these source verification results.

Meaningful red/green regressions cover all 15 no-planner paths, ordered preparation failures, canonical/fallback supersession, ignored/interrupted renames, distinct tag/constant identities, stale hashes, patch anchors, empty fresh exports, source-registration/cleanup uncertainty and malformed wire evidence. Tests also preserve valid-hash writes beyond the current public read budget. These injected failures and oversized inputs were not all reproduced live.

## Scoped live results

The recorded functional calls used the frozen candidate against the authorised standalone disposable project and read-only supplied library. The helper was restricted to fixture preparation, inspection and owned cleanup; candidate mutations went through the public MCP host/worker. The normal one-time Openness access path was used, without changing an allow-list or trust setting. Neither project nor library was saved. Final restoration is recorded separately below.

| Case group | Observed candidate behavior |
| --- | --- |
| Tables, tags and constants | All eight operations succeeded in positive controls, including table creation followed by member creation in the same call, rename followed by an update using the new name, member deletion and table deletion. |
| Native rename refusal | A colliding tag rename was silently ignored by Portal. The retained `Name` read-back failed the item with `postcondition_failed` before subsequent property changes. |
| Blocks and groups | All four create/delete operations succeeded; nested group→block creation worked in caller order. A content update followed by deletion of its containing group produced `superseded` for content and `trusted` for deletion. |
| Block content | XML replacement, XML patch and source patch succeeded. Content checks produced reusable whole-export hashes; patch audit retained original requests and resolved execution input. |
| PLC types | XML and source replacements succeeded. Independent helper inspection found the requested added interface members, complete exports and the expected plain UDT identities. |
| Shared source compilation | Two eligible source updates succeeded with `shared-per-plc` compilation and subsequent content-hash verification. |
| Later stale hash | An earlier constant update remained applied; replacement failed `state_changed`; the later tag item was skipped. Root remained `phase:applied`, `success:false`, `error:null`, MCP `isError:false`. |
| Later invalid patch anchor | An earlier constant update remained applied; patch preparation failed `validation_error`; the later tag item was skipped. The failed patch had no mutation dispatch/content read-back. |
| Source-generation failure after a committed prefix | The first source update succeeded. The linked InWork FC attempt failed `worker_operation_failed`, and the later item skipped. Its typed outcome reported temporary source removed and target present, while target commitment remained unknown. Independent inspection found the linked InWork target still present with no requested added member. This does not turn the failure into a general zero-change guarantee. |
| Committed library-instance XML replacement | Native replacement succeeded. Independent inspection found the added member and removal of library linkage. Successful unlinking is recorded separately from content success. |
| InWork library-instance deletion | Portal explicitly refused deletion; the item failed `engineering_rejected` with `EngineeringTargetInvocationException`. The visible native refusal was acknowledged. Independent before/after inspection found the target present and still linked InWork with the same members, but its export hash changed. This is not a total zero-change result. No blanket library-instance guard was restored. |
| Preview/apply/audit | Preview returned effects without mutation. Actual calls returned empty effects. Completed checked calls matched the canonical delivered response text/hash and original request fields in their audit records. |

All 15 operations have positive results across these cases, rather than only attempted failure controls. Failed non-content items have no verification entry; successful verification of the completed subset does not mean the failed call succeeded. Fresh public reads/helper inspections are distinct evidence from `trusted` verification.

The full-mode client recorded 30 audited PLC calls: one preview and 29 actual calls. A separate read-write client executed table creation, tag creation and table deletion in one call, with empty client elicitation capabilities. All three items succeeded; audit confirmation was `by:"none"`, `outcome:"not_requested"`. All 31 checked PLC audit records matched the delivered canonical text/hash and original request fields. There were no delivery omissions in these checked calls. A separate final Library close audit belongs to cleanup, not the PLC operation matrix.

### Occupied singleton

Two owned `DiagnosticErrorInterrupt` OB creations succeeded without a singleton guard. Before full compilation, the first object's XML-format public read contained only a `.s7dcl` companion, so that read did not establish its number. The second object's XML reported number 82 and the requested class. After direct whole-PLC compilation, both public XML exports reported number 82 and `DiagnosticErrorInterrupt`.

The full compile reported one explicit maximum-multiplicity error and zero warnings. Creation success and compilation failure are separate outcomes: block-only creation compilation did not detect the duplicate multiplicity. Deletion of the owned OB group succeeded. Both the immediate post-deletion compile and the final compile after all helper fixture cleanup passed with zero errors and warnings. Final structural inspection found no owned group or OB. This does not qualify other event classes or justify a new exportability/semantic guard.

## Matched measurements

The baseline used the frozen pre-change contract `2.1` build at `68e08c8c` (product source unchanged from `e887d355`); the candidate used the frozen contract `3.0` build above. Both used full mode, matching response budgets and comparable owned fixtures. One warm-up and three measured samples were recorded per workload; fresh content reads occurred outside the timed mutation.

| Workload | Baseline median audit duration | Candidate median audit duration | Baseline / candidate canonical characters |
| --- | ---: | ---: | ---: |
| Non-content tag update | 23,022 ms | 5,639 ms | 1,518 / 1,080 |
| Fresh-hash source replacement | 97,081 ms | 48,575 ms | 3,723 / 2,645 |

Durations are `auditRecord.durationMs`, not client wall-clock latency. Baseline source samples ranged from 70,013 to 152,876 ms; candidate source samples ranged from 47,878 to 53,910 ms. The runs were sequential on one host and Portal instance, not randomized performance experiments. Native generation/compilation remains substantial. These observations support reduced work and output on the measured cases; they establish no uniform speedup, model-token saving or other-domain result. Offline sentinel tests, rather than timing, prove that actual PLC apply does not call the descriptive planner/replanner.

## Restoration and final checks

- All generic MCP fixtures were deleted through the public candidate. Five separately registered helper cases were cleaned, each with a successful receipt and fresh absent-object observation. The final native inventory was complete, `originalBaselineMatches:true`, `ownedRemaining:[]`; the scoped PLC trees, external-source lists, project library and supplied global-library structural baselines matched.
- Complete public tag-table/member inventories matched the original candidate baseline after full-mode execution, after the read-write control, and again after helper cleanup and final library closure. The comparison normalized ordering without dropping fields.
- The preliminary setup had opened the supplied read-only global library. A fresh exact-path inspect immediately before the sole `close_global(closeAction:"discard")` attempt proved read-only/unmodified state; the close path repeated binding and inspection. The call succeeded with `saved:false`, and a subsequent exact-path `inspect_library` returned `target_not_found`, proving that handle was no longer open in the bound Portal. No borrowed library handle was closed.
- Fresh project status after closure proved the exact authorised project remained open and modified. It was left unsaved; the harness did not close, discard or reopen the borrowed project. Structural restoration does not imply byte-identical in-memory project metadata or a cleared dirty flag.
- SHA-256 of the authorised `.ap21` and `.al21` files matched their original pre-live values throughout and at final shutdown. This establishes those two files' unchanged bytes, not whole-directory identity. All 364 frozen candidate artifact files also matched their manifest after execution.
- The final direct PLC compile passed with zero errors and warnings. The baseline, full-mode and read-write clients, native fixture helpers and final cleanup client exited with code 0. Final cleanup reported `pending:false`, `uncertain:false`, `complete:true`. These final client exits required no forced termination, and no mutation was replayed.

### Setup and isolation observations

One preliminary context-only helper timed out while opening the supplied library read-only, before any fixture command. The exact helper process was stopped. Fresh inspection then found the library open, read-only and unmodified; that test-owned handle was explicitly closed during final cleanup. This was not established as a Portal crash.

Idle product workers were stopped between some fixture-preparation epochs to isolate native clients. A subsequent first bind reported the expected lost-worker context; a separately labelled explicit bind attached the same frozen worker again. No mutation was replayed. Client callbacks were a hypothesis for setup delays, not a proven cause. These setup observations are separate from the completed candidate write outcomes.

## Scope limits

Standalone live acceptance does not qualify local sessions, every software unit/container, every CPU/event class, graphical or SimaticSD replacement paths, arbitrary collisions, race windows, malformed worker evidence, unreadable native getters, fatal Portal interruptions or unknown transport outcomes. Existing import-observation catches that can hide fatal loss remain an open follow-up. Shared verification deliberately does not add native read-back for non-content writes. No online action, download, PLC run/stop or deployment was tested or requested.

Prior native-library evidence and PR1 acceptance retain their own source/scope boundaries. This report qualifies only the recorded direct-apply candidate and fixtures. Exact MCP traces, request-generation receipts, restoration dumps and timing outputs stay transient. The [inputs index](inputs/README.md) identifies the selected eligible native evidence; submitted fixture content is explicitly labelled as input, not a native response.
