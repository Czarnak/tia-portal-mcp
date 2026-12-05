# Version Control Interface (VCI) operations

`vci_read` is available in every access mode; `vci_write` is available in read-write and full. Both require a verified, already-open **standalone** project. Local sessions and server projects return `unsupported_capability`. These tools manage TIA Portal V21 VCI workspaces and mappings; they do not run Git, connect an unlinked file, or save the project automatically. Current discovery counts are **9/21/21** (read-only/read-write/full). The installed connector was not changed by the [scoped candidate acceptance](../superpowers/acceptance/reports/2026-10-16-vci-tools-live-acceptance.md).

Both tools return one canonical JSON document as matching text and `structuredContent`, with typed results, explicit nulls and no nested JSON strings. `vci_read` uses `contractVersion:"1.0"` and `vci_write` uses `"3.0"`. Calls contain **1–50** operations with unique, nonblank `operationId` values of at most **256 characters**. Unknown operations, missing/extra operation fields, invalid bounds, and malformed scopes fail strict validation. Effective response budgets default to **60,000 characters per value** and **180,000 per document**, and can be raised at startup through the [response size options](../guides/mcp-client-configuration.md#response-size-limits). Whole values may be omitted with narrowing guidance. Inspect `omission` and item status before treating a response as complete.

## Reads

Each read item has `operationId` and `operation`; the call acts on the bound project (unbound calls fail with `binding_conflict`; call `bind_project` first). Read items run independently, so one failed item does not stop the others.

| Operation | Allowed fields beyond the common fields | Result |
| --- | --- | --- |
| `list_workspaces` | None | `workspaces[]` with `name`, nullable `rootPath`, and `mappingCount` |
| `list_mappings` | Required `workspaceName`; optional `scope`, `withStatus` (default `false`), `offset` (default `0`), `limit` (default `100`, range **1–200**) | `total`, `offset`, `limit`, and `mappings[]`: relative `fileKey` (`directory`, `fileName` stem), `format`, nullable selector `path`, nullable raw `status` (`compareState`, `details`) |
| `supported_formats` | Required `scope` naming exactly one leaf; optional `workspaceName` | `formats[]` exactly as the selected workspace's `GetSupportedFileFormats` returns them |

When `supported_formats` omits `workspaceName`, it uses the project's first workspace; if none exists, it returns `target_not_found`. `list_mappings` uses plain offset paging, **without a snapshot**. Mappings added or removed between pages can shift rows. It retains software-unit and system-block mappings, even though those scopes cannot be written; a deleted or library object has `path:null`. An ambiguous or unreadable owner is never guessed into a selector. A scope filter includes only mappings with a resolved matching path.

`withStatus:true` calls native `GetStatus()` for returned mappings; it does not read the potentially stale `Status` property. The observed cost is about **0.5 seconds per mapping** and varies with TIA and project state. Omit it for inventory, then use a narrow status read when deciding whether to synchronize. Planning and `dryRun` do not read status.

## Scopes, files and formats

`scope`, when supplied, is a nonempty Device-rooted sequence of `{nodeType,name}` segments. PLC paths use `Device → PlcSoftware` followed by `BlockFolder` (and optional nested folders) to an `OB`, `FB`, `FC`, `GlobalDB`, `InstanceDB`, `ArrayDB` or `Block`; `TagTableFolder → TagTable`; `TypeFolder → Type`; or `TechnologyObjectFolder → TechnologyObject`. Unified HMI scopes use **Device → HmiSoftware → ScriptModule**; obtain HMI identity from `hmi_read list_hmi_devices` or a resolved mapping path. `browse_project_tree` does not emit HMI or technology-object nodes. A container scope expands to supported **leaves**; native export, format and sync calls never receive a container. A directly selected `SoftwareUnit` or `SystemBlockFolder` returns `target_kind_unsupported`; expansion skips these branches. Classic HMI, library and devices without supported software are outside this VCI scope. Missing or ambiguous selectors return `target_not_found` or `target_ambiguous`.

Export mirrors each leaf under `<relativeDirectory>/<owner>/<category>/<user groups...>/<leaf>`, matching the folders a TIA Portal UI export creates. `<owner>` follows the UI project tree: a hardware station is hidden, so a PLC uses its software name and a Unified panel its device name; a PC station (device type `System:Device.PC` or an `OrderNumber:…//Device` IPC) uses `<device>/<software>` for both PLC and HMI. A station name therefore never blocks a hardware-station export. The root folder segment is replaced by `Program blocks`, `PLC tags`, `PLC data types`, `Technology objects`, or Unified HMI `Scripts`. The native format chooses the extension. Mappings use relative, case-insensitive directory plus file-stem keys, even though native `MappedObject.DirectoryPath` is absolute. Renaming a TIA object retains its file key; deleting a mapping or workspace leaves files on disk. An unlinked file placed in a workspace is not imported.

The requested `format`, if supported by that leaf, wins (case-insensitive match, native spelling retained). Otherwise the tool uses `SimaticML` if supported, then the sole supported format. Each substitution from `format ?? "SimaticML"` increments `formatFallbacks`. PLC leaves require an explicit supported `SimaticSD` request, while a Unified script can use its sole `SimaticSD` format. The tool does not read global or workspace export settings.

An effective `SimaticSD` export of an SCL safety cyclic-interrupt OB is refused when the owning CPU's Safety service uniquely associates the selected OB with a runtime group by its native FOB name and number. The item reports the affected leaf as `worker_operation_failed` without a Siemens exception type. Other leaves in the item remain eligible for processing. The observed exporter failure and ownership checks are recorded in the [V21.0 native evidence report](../superpowers/acceptance/reports/2026-12-02-vci-direct-apply-native-evidence.md).

`rootPath` for a new workspace must be an absolute local-drive path with an existing parent. Drive roots, the user-profile root, a path inside the bound project folder, UNC/device paths, alternate data streams, traversal and reparse-point ancestors are rejected. An existing directory, including a Git repository root, is allowed. Workspace conflict protection compares **exact roots only**, case-insensitively with trailing separators ignored; nested roots are allowed. Duplicate workspace names reach Portal's native creation, whose rejection can leave a newly created empty root.

`relativeDirectory` must stay within the workspace root and cannot use absolute paths, `..`, ADS or reparse points. Directory segments, including mirrored engineering names, cannot contain invalid/reserved Windows names or end in a dot/space, because the writer creates those directories. A leaf name retains only `\\`, `/` and `:` boundary/ADS checks. Portal owns the remaining filename rules. The complete path, including root, directories, leaf and extension, is limited to **259 characters**. `SimaticML` counts its four-character `.xml` extension. Other formats retain an eight-character reserve. The host checks every create root against the pinned project path before preview or apply. The worker repeats export containment checks near mutation.

## Writes and safeguards

Every write item has `operationId`, `operation`, and `workspaceName`. `vci_write(operations, dryRun=false)` applies directly when `dryRun` is omitted or false. The worker resolves each item's workspace, leaf scope and mappings from current state. `dryRun:true` returns planned leaf counts, effects and guards without mutation or status reads. Neither writable mode sends server elicitation. Client permission and request timeout settings still apply.

A qualifying dry run returns a [`previewId`](PROJECT_OPERATIONS_SUMMARY.md#apply-from-a-preview).
To apply it, pass the ID in place of `operations`. Workspace, leaf and mapping checks still use
current state when each referenced item runs.

Binding-gate failures preserve their original category, including `worker_timeout`, `worker_crashed`,
`portal_lost` and `protocol_error`, in the top-level error and audit. A gate denial stops before planning
or mutation; a missing, mismatched or changed binding is `binding_conflict`.

| Operation | Additional fields | Effect |
| --- | --- | --- |
| `create_workspace` | Required `rootPath` | Create a missing root directory, then a project VCI workspace |
| `delete_workspace` | None | Delete the workspace; files remain |
| `export` | Required `scope`; optional `relativeDirectory`, `format` | Export supported leaves; already mapped leaves skip as `alreadyMapped` |
| `sync_to_workspace` | Required `scope` | Synchronize eligible mapped leaves from project to workspace |
| `sync_to_project` | Required `scope` | Synchronize eligible mapped leaves from workspace to project |
| `delete_mapping` | Required `scope` | Delete mappings for selected leaves; files remain |

Preview blocking guards are `vci_name_not_representable`, `vci_workspace_exists` (an exact shared root), and `vci_state_unverifiable`. Name evidence lists at most the first **10** offending leaves. Preview also reports informational `vci_files_remain`, `vci_import_unvalidated`, and `vci_simatic_sd_safety_fob_export` for positively identified hazardous export leaves. Apply returns `effects:[]` and retains delete and import guidance in the item outcome. It can report the shared `partial_write_no_rollback` guard after a failed item leaves an earlier applied prefix.

There is **no existing-file or mapping-key collision check**. Portal owns native overwrite behavior and may silently overwrite a file, delete companion files or disturb another mapping inside the authorized key directory. Export checks containment around directory creation; the former per-leaf collision scans over all mappings are removed. Deleting a mapping still leaves its files on disk. The [native-rejection report](../superpowers/acceptance/reports/2026-11-01-vci-write-native-rejections-live-verification.md) distinguishes Stage 0 overwrite observations from candidate occupied-key checks that used matching valid file copies; the latter did not demonstrate destructive overwrite of differing bytes. Native `Find` complexity and general whole-project throughput remain unknown.

Items execute in caller order. A later item can use a workspace or mapping created earlier in the call. A current target, exact shared root or leaf refusal during execution is an ordered failed item in phase `applied`. Request validation, access, binding and the bound project-folder check can refuse the entire call before execution. Apply admission reserves space for the actual response. After binding, a preview must fit its own guard and effect reserve before the first planner read.

Only the **first preview item per case-insensitive workspace** gets descriptive inventory. A later same-workspace preview item retains any operation info guard and relies on the earlier item's inventory. Preview warns with the dependent IDs and their initial item.

A leaf refusal increments `failed` and processing continues within the item, but the batch **stops after that failed item**; later items are skipped. Earlier completed items are never rolled back or replayed. Results give `leaves`, `succeeded`, `failed`, `skipped {equal, alreadyMapped, conflict, targetChanged}`, `formatFallbacks`, nullable `lastAttempted`, `projectModified`, notes, `failures` and `failuresOmitted`. Counts are not capped when diagnostics are capped. `lastAttempted` is failure context for VCI's direct Portal-loss path or a matched worker timeout/crash, not proof that the native action finished. A failure reclassified as `portal_lost` by the shared disposal check can retain its outcome with `lastAttempted:null`.

`failures` retains up to **20** recorded leaf failures in encounter order. Import prefilter failures can precede candidate synchronization failures. Each entry has `path`, nullable `format`, `category`, nullable `engineeringErrorType`, and a `message` cut to **500 characters**. `failuresOmitted` counts further recorded entries. A transaction rollback can count every candidate as failed while listing only the leaves that threw, and a failure before leaf processing can have no leaf entry. A missing import file or unavailable safe format is `worker_operation_failed` without a native type. An `EngineeringTargetInvocationException` in a mutation worker method normally maps to `engineering_rejected`. Other Siemens engineering exceptions map to `worker_operation_failed`. The read-only exact-root check before native `create_workspace` uses read classification, so a target-invocation exception there is `worker_operation_failed` with `engineeringError`. The first recorded leaf failure determines the item failure unless a later top-level exception stops the operation. Native item failures carry bounded `engineeringError`. `portal_lost` takes precedence and retains any available outcome without `engineeringError`.

For example, [case C4](../superpowers/acceptance/reports/2026-11-01-vci-write-native-rejections-live-verification.md#contract-and-lifecycle-verdicts) exported six leaves and rejected one inconsistent OB. The failed item carried `engineering_rejected`, `engineeringError.type:"EngineeringTargetInvocationException"`, `succeeded:6`, `failed:1` and one leaf failure; the six mappings were independently observed as `Equal`. After fixing the cause, re-run the item: already mapped export leaves are skipped. The captured C10 retry skipped those six and retained the same failing leaf without adding files. Inspect mappings, status and files before retrying any possibly partial write.

The sync decision uses a fresh `GetStatus()` result, not `Status`:

| Native compare | To workspace | To project |
| --- | --- | --- |
| `Equal` | Skip `equal` | Skip `equal` |
| `Unequal` / project changed only | Synchronize | Skip `targetChanged` |
| `Unequal` / workspace file changed only | Skip `targetChanged` | Synchronize |
| `WorkspaceFileMissing` | Skip `targetChanged` | Count failed |
| Both changed, `Unknown`, or unrecognized flags | Skip `conflict` | Skip `conflict` |

`sync_to_workspace` re-resolves the original selected leaf, verifies mapping ownership, and reads plain status immediately before each native `Synchronize` call. `sync_to_project` first filters by status **outside** ExclusiveAccess; it then uses one ExclusiveAccess and transaction for candidate leaves. A thrown leaf prevents commit and counts the candidates as failed; the specified prefilter window remains, so concurrent edits can still race between status and import. Import can recreate the engineering object; the worker re-resolves mapping and selector ownership before native use. These sequential checks are not atomic against external remapping or changes between leaves. A successful import is **not validated**: run `compile_check` on the affected PLC. The TIA UI is locked during the import transaction. An all-`Equal` import opens no transaction.

Workspaces and mappings persist only after an explicit `save_project`; `projectModified:true` carries that reminder. `sync_to_workspace` can change exported files without marking the project modified. Shared `TrustedWriteVerifier` marks completed items `trusted`, or `superseded` by a later attempted item on the same case-insensitive workspace. It performs **no native read-back**. An outcome-bearing failed attempt can supersede earlier success; a precondition refusal without an outcome does not. Failed and skipped items have no verification entry, so `verification.success:true` can accompany root `success:false`. Use `vci_read list_workspaces` and `list_mappings` with `withStatus:true` for fresh state. Every entered write, including preview or refusal, has one audit-v2 record with delivered document/hash and item counts. VCI confirmation is `none` in read-write and policy-derived in full; there is no VCI prompt.

The [November 1 report](../superpowers/acceptance/reports/2026-11-01-vci-write-native-rejections-live-verification.md) qualifies 20 final variants and 21 measured timing calls on one standalone/full candidate. Performance was mixed: workspace creation and measured export workloads improved, while workspace synchronization was **17.5% slower** and project import **13.1% slower**; preview increased by 3 ms. These three-sample observations do not establish a universal or causal gain. Its malformed-XML case qualifies unchanged sources and clean targeted compiles for the observed two candidates, not rollback at every native throw location.

## Portal loss, timeout and retry

VCI read and planning now use the worker's shared fatal-exception mapping. The
VCI writer retains its own `portal_lost` mapping so partial counts, `lastAttempted`
and persistence notes survive. This B-16/Q3 consolidation has offline coverage
and maintainer-accepted scoped live read testing; native write interruptions
remain untested. Candidate and fixture limits are retained in the
[B-16/Q3 verification report](../superpowers/acceptance/reports/2026-10-20-b16-q3-worker-portal-loss-live-verification.md).

A native `NonRecoverableException` is reported as `portal_lost` and invalidates the binding immediately. It is a generic client exception: the real cause may be in the Portal report at `<ProgramData>\Siemens\Automation\Portal V21\Diagnostics\<build>\<id>\<id>.dr`, a ZIP containing `ErrorReport.xml` (`Reason="Openness"` in the observed crash). A worker timeout or crash also invalidates binding. Before each attempted leaf the worker writes a breadcrumb under `%LOCALAPPDATA%\TiaMcpServer`; on timeout/crash the host uses it only if its request ID matches, and may report `lastAttempted` in the error and audit. A missing breadcrumb does not prove that no leaf ran.

After loss, inspect TIA Portal and files, restart if needed, and prove a **fresh zero-owner attachment** before explicitly opening the exact destination with `forceRebind:true` when required. Use `bind_project` for an already-open exact project; reads and writes never bind, open or replay implicitly. Unknown ownership, another project owner or identity drift must deny recovery. Unsaved workspaces, mappings and project edits may be lost while exported files remain. Inspect exact selectors and status before any retry: the timed-out leaf may still be completing inside Portal. The worker timeout defaults to **5 minutes** and accepts whole minutes **5–60** at startup; it does not extend an MCP client's own request timeout. Configure both for long operations.

The [live report](../superpowers/acceptance/reports/2026-10-16-vci-tools-live-acceptance.md#completed-follow-up-checks--2026-10-16) records affected repaired-candidate checks and restoration. It preserves the original frozen candidate's failed verdict and partial bulk timeouts. A controlled, graceful restart recheck did **not** repeat or fix the known native exporter crash. Unknown status, thrown-leaf rollback, current-candidate HMI import/runtime behavior, local sessions, STL/GRAPH and concurrent live races remain unqualified. The successful PLC compile in that report applies only to its temporary import case.
