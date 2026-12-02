# VCI direct apply native evidence, 2026-12-01 to 2026-12-02

## Scope

The checks used TIA Portal V21.0 build `2100.0.121.1` on a disposable standalone project. The
December 1 run used an independent Openness probe. December 2 added read-only Safety identity
inspection and scoped live acceptance of the PR5 MCP candidate.

## Native writes and formats

Native discovery reported 747 leaves and 1,933 advertised leaf-format pairs. Forty-three attempts
covered a representative matrix of 41 round trips, one negative-control suite and one isolated
fatal case. The results include 11 completed attempts, 20 incomplete attempts, 11 failed fixture
recovery checks and the isolated fatal failure. Ten round trips met both directions' verification
criteria.

| Format | Representative exports mapped | Verified project → workspace | Verified workspace → project |
| --- | ---: | ---: | ---: |
| `SimaticML` | 12 / 16 | 8 | 7 |
| `SimaticSD` | 13 / 14 | 0 | 0 |
| `SCL` | 2 / 4 | 2 | 2 |
| `DB` | 2 / 2 | 2 | 0 |
| `UDT` | 1 / 1 | 1 | 1 |
| `liblink` | 4 / 4 | 0 | 0 |

Export denominators count selected representatives. The SD denominator includes a second Safety
OB withheld before native dispatch and excludes the isolated fatal case. Verified project-to-workspace
required a project-side change, return to `Equal` and changed package bytes. Verified import required
a workspace-side change, committed transaction, fresh `Equal` status and independent marker read-back.

- Portal returned from 43 creates. The 34 mapping deletes and 42 workspace deletes, including
  cleanup deletes, verified absence and retained file hashes. Cleanup for the fatal attempt and
  full fixture restoration remained unverified.
- The 34 mapped fixtures reached both sync directions. Project-to-workspace returned 21 times and
  refused 13 times. Workspace-to-project committed 11 times and refused 23 times. Equal status
  produced 13 project-to-workspace refusals and 20 workspace-to-project refusals.
- Eight changed-side SD synchronization calls returned to `Equal` without changing the package bytes
  for the edited metadata. A Unified SD script import committed and recreated the object with fresh
  `Equal` status. Independent source read-back was unavailable in this run.
- Both changed DB imports refused, one on Safety permissions and one during generation against
  its FB interface. The changed `SimaticML` import of the same Safety DB also refused on permissions.
  All four `liblink` fixtures entered both directions with `Equal` status.
- Portal explicitly refused an invalid export format. The latest duplicate-name probe hit a root
  argument error first. The prior [C1 check](2026-11-01-vci-write-native-rejections-live-verification.md)
  supplies the duplicate-name evidence.

## Fatal export and read-only identity check

The SCL safety cyclic-interrupt OB from the historical failure refused `SimaticML` and `SCL`
as inconsistent. Its isolated `SimaticSD` export raised `NonRecoverableException`. A fresh
Openness diagnostic recorded the same missing `IExportProvider` at
`ExportCommandLogic.PerformExport` as the [October spike](2026-10-15-vci-spike.md#portal-crashes-cause-and-evidence).
Windows Application events corroborated the report and subsequent attachment disposal.
The immediate watcher still saw the selected Portal PID running. Exact process exit timing
remains unverified.

The December 2 probe read `SafetyAdministration.RuntimeGroups` on the exact owning CPU
`DeviceItem` and verified the Safety service parent. Native `FOBName` and `FOBNumber` identified a
unique SCL OB with secondary type `CyclicInterrupt.Safety` on that owner. A second same-named OB
matched a different owning CPU independently. Both associations satisfy the owner-scoped guard
predicate. Ordinary OB controls on the Safety CPUs had no runtime-group association. Portal
reported the project unmodified before and after the probe and the probe detached. Native SD
failure was reproduced on the first OB. The second OB's native SD outcome remains untested.

## Live MCP candidate acceptance

The frozen read-write candidate was built from `6321a525` and bound to the exact already-open
standalone project. Both runs completed on the same Portal process. The six public writes ran
through `vci_write` contract `3.0`. Sixteen audit v2 records matched the canonical response text
and SHA-256 and recorded confirmation `none`. Apply responses had empty `effects`. Offline
request-log tests cover the absence of `vci_plan` during apply.

| Check | Independently observed outcome |
| --- | --- |
| `create_workspace`, `delete_workspace` | The temporary workspaces were created and removed. An exact shared root failed with `state_changed`. The final workspace inventory matched the baseline. File hashes checked across workspace deletion were unchanged. |
| `export`, `sync_to_workspace`, `sync_to_project`, `delete_mapping` | A synthetic tag table mapped as `SimaticML`. A project-side constant edit produced `ProjectObjectChanged` and changed the XML bytes after sync. Restoring the original XML produced `WorkspaceFileChanged`. Import returned the mapping to `Equal` and a fresh PLC read recovered the original constant value. Deleting the mapping retained the XML bytes. The table was then removed and read back as absent. |
| Ordered apply and native refusal | One batch exported an ordinary LAD FB as `SimaticSD` and then deleted its mapping. The subsequent same-name create at a distinct root reported `engineering_rejected` with `EngineeringTargetInvocationException`. The final item skipped, the file remained, and the response carried `partial_write_no_rollback`. |
| Safety guard | Preview gave the guard advisory for both independently owner-matched OBs. Apply gave a local `worker_operation_failed` leaf refusal for each, with no Siemens exception type, export directory or mapping. Fresh reads succeeded on the same Portal attachment. |
| Partial export and import prefilter | An explicit `SimaticML` export across seven leaves mapped six, all freshly `Equal`. The remaining leaf reported a native `engineering_rejected`. The subsequent import skipped all six equal mappings, reported no attempted leaf, and preserved their status. |

The candidate left the project open. The saved project file matched its initial SHA-256, and
Portal still reported unsaved modifications after fixture deletion. The temporary export files
were retained outside the project as private test evidence.

The candidate checks cover the changed-content `SimaticML` round trip and an ordinary `SimaticSD`
export. They leave `SCL`, `DB`, `UDT`, `liblink`, changed-side SD synchronization, transaction
rollback, overwrite behavior and post-import compilation outside this candidate acceptance.
The earlier native matrix records representative observations for those formats separately.
