# PLC native-authority replacement candidate: live verification

Date: 2026-11-28. **Status: scoped live acceptance and restoration complete.** The 13 representative cases produced 14 actual `plc_write` calls: nine successful calls, four failed attempts and one root stale-hash refusal. Final structural baselines, owned-fixture cleanup, disk-file hashes and diagnostic checks are verified. This qualifies the recorded scope, not every operation or platform.

## Candidate and scope

Candidate source is `653e5b42e4fa880bb014aae7254ef42d02a358a7` on `feat/plc-library-instance-guards`. The pinned artifact manifest has the same head and SHA-256 `b023ac9dab2c35b79a010d70e57f3f9f4b2be28a05b6682a949f910bc6bb0e23`. Product code stayed unchanged during the connection-isolation attempts.

The candidate removes blanket linked-content and InWork-deletion guards and their inspection plumbing while retaining ordinary request, access, binding, target/owner, expected-hash, patch, cleanup and fatal-error protections. Planning and the public contract remain unchanged. [Independent native qualification](2026-11-28-plc-native-write-behavior.md) supports that policy decision; its native outcomes do not qualify this public candidate.

The target is the authorised disposable project and read-only disposable library. The restarted Portal context was verified as PID `19748`. Exact filesystem paths remain in ignored manifests. R2 preflight disk-file SHA-256 values were:

| File role | SHA-256 |
| --- | --- |
| Authorised disposable project | `564a644a3116fe60cba9265e40e5a797fd68b57b0c954dff7e3059c84d702a81` |
| Supplied disposable library | `7cc28b30d1f1a82d842e73d70252ee6f94a4f0787e49c851aa0d573068443684` |

R3 preflight rechecked both hashes, matched all three R2 structural baseline components, and recorded an initially clean project. Final checks verified both named file hashes unchanged and restored all three complete recorded structural components. This does not claim whole-directory byte identity.

## Offline evidence

| Gate | Recorded result |
| --- | --- |
| Focused final regression set | 201 passed, zero failed |
| Final full instrumented offline suite | 9,244 passed, zero failed |
| Included-module line coverage | 95.23% |
| Source-linked worker-double coverage run | 174 passed; both fresh-target-check methods recorded 100% line and branch coverage |
| Final stub build | Zero errors, nine warnings |
| Installed-reference Release build | Zero errors, nine warnings |
| Product review | No remaining P1/P2 after the XML target-identity fix |

These are offline/build/review facts, not live Siemens qualification. Local ignored sources are `TestResults/pr1-rework-offline/execution-state.json`, `green-focused-xml-fixed.log`, `full-final-coverage.log`, `worker-coverage.log`, `stub-build-final.log` and `installed-release-build.log`.

Type-content native `Import`/`Generate` exceptions reach shared classification. Successful type mutation retains its pre-existing whole-selected-PLC compile before re-export; later compile/re-export verification failures can report `postcondition_failed`. This candidate does not skip or change that verification ordering. Block-content native failures retain their existing local partial-outcome translation.

## R3 harness preparation

The separate ignored idle-safe helper clone built Release against installed references with zero warnings and zero errors; independent review is clear. The original Debug probe executable stayed unchanged during live work. The finite-expectation driver also passed independent review. Its corrected baseline RED run recorded 28 tests with one failure and three errors in the new tests, followed by GREEN 28/28. Earlier unittest helper-collision logs are invalid harness runs and are excluded; these driver-only checks are not product acceptance.

| Setup artifact | SHA-256 |
| --- | --- |
| Idle-safe helper `Program.cs` | `e233dccb4f55347d77b732a84b1dc6b551cae3ce7316f047df8c9b145050978e` |
| Idle-safe Release helper EXE | `4cdd23e3ae1084a093a023010e14b1f9933d456100e29f736de10aa7b638859c` |
| Original Debug probe EXE, not the R3 live helper | `39b013a317bbccf7e2f186f0d4484783459d375d76d785c711527502174e56bb` |
| Finite-expectation driver client | `eddb7ec5673a7321a3c822b4824da4343c42d48370b953437f701ea6eb604435` |
| Driver tests | `593dafc12f46d6c9ee7918f3b6f3628a1ebf94965a46716df2c6dfa83689a248` |

Local ignored sources are `TestResults/plc-pr1-rework-live/idle-safe-native-helper/build-manifest.json`, `idle-safe-helper-build.log`, `reviewed-harness-manifest-v2.json` and the corrected RED/GREEN logs identified by that manifest.

After live work, tracked probe `Program.cs` was aligned byte-for-byte with the live helper source (SHA-256 `e233dccb4f55347d77b732a84b1dc6b551cae3ce7316f047df8c9b145050978e`) in commit `8333114669d0782eed7436b79aad7fb5b852c2a9`. A fresh isolated build from the tracked location passed with zero warnings and zero errors; the original Debug EXE stayed unchanged. This tooling change does not change product candidate `653e5b42` or which pinned helper binary executed R3.

## Connection-isolation chronology

The chronology below concerns connection setup. It records no candidate write-case result.

| Attempt or boundary | Observation |
| --- | --- |
| R1 | Candidate binding encountered a native security timeout. The user restarted Portal. The one old helper fixture was discarded, and a fresh structural baseline verified its absence. No candidate live write had run. |
| R2 `bind_initial` | No fixture or candidate write was prepared. Native binding reported a security timeout after approximately 182 seconds, before the five-minute IPC deadline. This was not a five-minute worker-request timeout. |
| Helper state during R2 | The helper's idle STA was blocked in `Console.ReadLine` while its Portal-wide `Confirmation` handler remained registered. |
| R2 `exit-01` | At `18:29:28Z`, the helper logged a candidate-worker Openness access confirmation and declined it with unexpected `No`. It then closed its own read-only library and exited with code 1 because of that unexpected confirmation. |
| R2 without the helper | A normal access dialog appeared, the user accepted it, and `bind_without_helper` succeeded against verified Portal PID `19748` with the project clean. |
| R3 helper readiness | The fresh idle-safe helper journal records the Portal-wide callback being unsubscribed before `ready`. The initial project was clean and its three structural baseline components matched R2. |
| R3 fresh candidate bind | Binding succeeded with the helper idle, no foreign confirmation event was observed during that bind, both preflight disk hashes remained unchanged, and the agent made no registry changes or allow-list-helper call. This is a connection gate, not write acceptance. |

The agent made no registry changes and executed no allow-list helper. The user accepted the R2 Openness access dialog, but the button choice was not recorded, so this does not establish that native registry state stayed unchanged. Source inspection establishes the idle STA and still-registered Portal-wide handler mechanism. The delayed confirmation processing, explicit helper refusal and successful helper-free bind strongly support callback starvation/interference as the diagnosis. The exact callback dispatch thread was not logged, so thread-level starvation remains an inference. The user restart and helper exit are not Portal-crash findings. Product code was unchanged throughout.

Local ignored sources are `TestResults/plc-pr1-rework-live/live-r2-653e5b42/connection-isolation.json`, `restart-context-verification.json` and the associated native/public receipts, plus `live-r3-653e5b42/admission-expectations.json`, `preflight-files.json` and its native journal/public bind receipt. Those files retain exact paths and process context; this report uses role labels.

## Representative public suite: functional results

Helper and driver reviews are clear, and fresh binding passed with the helper idle. All 13 functional case outcomes and final restoration checks are recorded. The helper is limited to fixture preparation, independent inspection, bounded cleanup, inventory and exit; candidate mutations must go through the public candidate MCP path.

| Case | Focus | Recorded public outcome |
| --- | --- | --- |
| `P-FB-Source` | Plain FB source control | Applied, success; item succeeded; no guards; added marker independently verified |
| `C-FB-Source` | Committed FB source replacement | Applied, success; item succeeded; no guards; added marker verified and library link removed |
| `C-FC-Xml` | Committed FC XML replacement | Applied, success; item succeeded; no guards; added marker verified and library link removed |
| `C-UDT-Xml` | Committed UDT XML replacement and existing type verification | Applied, success; item succeeded; no guards; marker verified and library link removed |
| `C-UDT-Source` | Committed UDT source replacement | Applied, success; item succeeded; no guards; marker verified and library link removed |
| `C-FB-Patch` | Committed FB resolved source patch | Applied, success; item succeeded; no guards; resolved-patch marker verified and library link removed |
| `I-FC-Source` | InWork FC source attempt | Phase applied; success/isError false; item failed `worker_operation_failed`; no guards |
| `I-FC-Patch` | InWork FC resolved-patch attempt | Phase applied; success/isError false; item failed `worker_operation_failed`; no guards |
| `P-Stale` | First write, then stale-hash refusal check | First applied/succeeded; stale second call root `state_changed`, phase error, `isError:true`, no item status |
| `D-C-FC` | Committed FC direct deletion | `dcfc_apply_1` applied/success; item succeeded; independent exact-target absence verified |
| `D-I-FC` | InWork FC deletion attempt | Applied phase; item failed `engineering_rejected` with exposed target-invocation exception; exact FC retained |
| `G-Committed` | All-committed nested group deletion | `gc_apply` applied/success; root/nested groups and both FB/FC targets independently absent |
| `G-InWorkFC` | Mixed nested group deletion attempt | `gi_apply` failed `engineering_rejected`; root/nested groups and all three leaves retained |

For the first six successful replacement/patch cases, independent `inspect-01` through `inspect-06` and the client proof receipts confirm the admitted target kind/path, added marker, complete siblings and `contentReadBackComplete:true`. All six public calls are applied/successful with succeeded items and empty guard IDs. The five committed targets changed from linked/Committed to unlinked. Subsequent public reads succeeded, and their reusable hashes exactly matched each write's verification `contentHash`/`actual`. This is fresh-export hash equality, not submitted-text byte equality. Detailed local receipts use `pfbs`, `cfbs`, `cfcx`, `cudtx`, `cudts` and `cfbp` apply/public-after labels under `TestResults/plc-pr1-rework-live/live-r3-653e5b42/public/receipts/`; the native journal holds the independent inspections.

`C-UDT-Xml` matched its pre-admitted success branch at index 0. The alternative postcondition-failure branch was not observed; this does not change the pre-existing type verification compile/export limitation.

The live audit uniquely correlates `cfbp_apply`. `requestedOperations` and the item retain `patch_block_logic`, while `resolvedOperation` is `update_block_logic` with full `content` and no `edits`. Full-mode confirmation is `by:"policy"`, `outcome:"not_requested"`. The public receipt and independent inspection establish the applied result separately from that audit-input correlation.

`I-FC-Source` and `I-FC-Patch` both returned `phase:"applied"`, `success:false` and MCP `isError:false`, with a failed item categorized `worker_operation_failed` and no guards. The sanitized message is `Block source generation did not complete.` Independent `inspect-07`/`08` and proof receipts show the exact FC still present, marker absent, linkage/InWork retained, complete siblings and complete content read-back. Each case's public before/after source hash is equal. These content/linkage observations do not prove total zero change.

Both outcomes report `importStage:"unknown"`, `importResultState:"unavailable"` and `targetMutationCommitted:null`. Source review supports only: “local source-generation invocation boundary entered; no successful return recorded; exact native entry/exception type not exposed.” Earlier ordinary preflight failures would be `not_started`, but the `scope.Source` getter can fail before native `Generate` entry. Root's separate I-FC-Source UI observation reported that block generation had been stopped. That UI observation and the historical raw matrix's native exceptions do not establish a currently exposed exception type. This unchanged diagnostic limitation is a follow-up, not grounds for a new guard or for rejecting a correctly reported failed attempt.

The failed patch audit uniquely correlates `ifcp_apply`: original request/item `patch_block_logic`, item status `failed`, category `worker_operation_failed`, and resolved `update_block_logic` with full content retained. This audit correlation remains separate from native-entry and postcondition evidence.

`P-Stale`'s first call applied successfully with a succeeded item. `inspect-09-first` and its proof show the complete exact target with the marker present. The fresh public hash differs from the original hash and equals the first write's verification hash. The intentional second call, `stale_refusal`, returned `phase:"error"`, `success:false`, MCP `isError:true` and root `state_changed`; its batch/item status is null. `inspect-09-stale` and its proof remain complete with the marker present. A successful `stale_public_after_refusal` read has the same source hash as `stale_public_after`. The independent native XML export hashes differ, while recorded members match; this is not whole-XML equality or total-zero-change evidence.

`D-C-FC`'s actual public label is `dcfc_apply_1`: applied/successful with a succeeded item and the informational `plc_deletes_block` guard. Independent `inspect-10` and `dcfc_native_after` proof are complete, confirm the exact target missing, and retain a complete owned-inventory read. The earlier CLI label `dcfc_apply` was rejected by harness fresh-read admission before any public request or candidate attempt; the request file is absent and the attempt ledger contains only `dcfc_apply_1` for this case. That local admission refusal is not a mutation, replay, public-tool refusal or additional `plc_write` call.

`D-I-FC` (public label `difc_apply`) returned `phase:"applied"`, `success:false` and MCP `isError:false`, with a failed `engineering_rejected` item and `engineeringError.type:"EngineeringTargetInvocationException"`. The canonical root includes informational `plc_deletes_block`. Root separately observed `Cannot delete or replace (0026:000074)` explaining that the test instance could not be deleted, and acknowledged `OK`. Independent `inspect-11`/proof are complete: the exact FC remains present, linked/InWork, marker absent, with complete siblings and content read-back. This deletion exposes a structured exception; it does not fill the separate source-generation diagnostic gap above or prove total zero change.

A driver reporting defect used `guardId` where canonical root guards use `id`. Guard statements in this report are checked against actual canonical receipts, not the CLI/check `guardIds` display. The 14 canonical receipts contain ten empty guard sets, two informational `plc_deletes_block` sets and two informational `plc_deletes_group_contents` sets. Raw receipts and outcome gates are unaffected, and no live case was replayed. The isolated guard-projection fix had a meaningful RED run of 30 tests with one failure, then GREEN 30/30. Its file-only reanalysis matched canonical guard IDs for all 14 raw responses with zero native calls; the frozen R3 client/test files were unchanged.

`G-Committed` (public label `gc_apply`) applied successfully. `inspect-12-before`/`after` and proof show the root and nested groups plus both FB/FC targets absent after the call. `G-InWorkFC` (label `gi_apply`) failed `engineering_rejected`. Root separately observed and acknowledged `0026:000074` followed by `0080:000028` dialogs. Complete `inspect-13-after`/proof show the root/nested groups and all three leaves remain: an unlinked plain FC, a linked/Committed FB, and a nested linked/InWork FC. No partial deletion was observed within that recorded group; this is not a general atomicity or total-zero-change guarantee.

The independent `canonical-audit-verification.json` check covers 13 cases and 14 actual public calls, excluding the earlier harness-only admission refusal. All 14 text and structured documents matched, each call matched exactly one audit record, and each exact response text and SHA-256 matched its audit. Retired library guard IDs were absent. The canonical guard sets above were checked directly from root `guards[].id`, independent of the CLI reporting defect.

The `P-FB-Source` `plc_write` reported aggregate elapsed time `53,983.4448 ms`; `P-Stale`'s first call reported `173,828.7864 ms` and one PLC compile with zero errors and zero warnings. These are whole-call measurements, not native import, generation or compile durations. Source imports retain whole-selected-PLC compilation. The observations do not isolate a native stage, identify a cause of latency or establish a controlled performance comparison.

## Restoration and final checks

`cleanup-01` succeeded. The final native inventory is complete, all three baseline components match exactly, `originalBaselineMatches:true` and `ownedRemaining:[]`. The project started clean (`isModified:false`) and ended modified (`isModified:true`); the borrowed project was left open and unsaved, with no save or close requested.

The supplied global library remained read-only and unmodified and was opened by the helper. The `exit-final` journal records closure of that helper-owned read-only library, including the after boundary, and a successful exit response. Root observed helper and candidate-client exit codes 0, all three owned test processes gone, and Portal PID `19748` still responding. No agent registry changes were made.

The two named disk-file SHA-256 values above are unchanged. Diagnostic inventory stayed at 40 `.dr` files, with none added, missing or changed. All 364 qualified candidate manifest files were rechecked unchanged; tracked probe `Program.cs` matches the live clone, and the original Debug helper binary remains unchanged. Local ignored evidence is `TestResults/plc-pr1-rework-live/live-r3-653e5b42/restoration-verification.json`, `final-artifact-verification.json`, `guard-id-reanalysis.json` and the final native journal. These are recorded structural/file/diagnostic checks, not a claim that every project-directory byte is identical.

## Scope limits

Public execution/category, fresh postconditions, linkage, diagnostics and cleanup remain separate observations. An explicit failure does not establish zero change. The source-generation boundary and unexposed native exception type remain the unchanged diagnostic limitation described above. Graphical formats, SimaticSD, local sessions, races and fatal interruption remain outside the representative scope; this report does not qualify every PLC operation or the later all-domain standardization steps.
