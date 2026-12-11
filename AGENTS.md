# Project overview

MCP server for Siemens TIA Portal V21. Exposes 9 tools in read-only (startup default), 21 in read-write, and the same 21 in full mode. Read-write permits in-project edits, compile, and lifecycle with one confirmation prompt per actual lifecycle call. Full runs lifecycle without server elicitation and adds no tools or operations; PLC run/stop was removed. The installer defaults to read-only. Windows-only, requires TIA Portal V21 with Openness enabled. Content tools (content reads and writes, `compile_check`, and every lifecycle tool except `open_project`/`create_project`) act only through the verified binding, on the bound project and, for `library_read`, on Portal-scope objects of the bound Portal, and fail closed with `binding_conflict` when unbound; only `bind_project` and `open_project` accept a public `projectPath`, and `get_project_status` takes no arguments.

## Two-process architecture (critical to understand)

The host (`TiaMcpServer`, net10.0) and the worker (`TiaMcpServer.OpennessWorker`, net48) are separate processes. Siemens Openness DLLs use .NET Framework remoting and **cannot run in a .NET 10 process** — this is why the split exists.

- Host communicates with worker via newline-delimited JSON over stdin/stdout
- The host builds the worker and copies it to `openness-worker/` subdirectory automatically
- The worker restarts automatically after crash or timeout
- Worker request timeout is parsed once at startup from `--worker-timeout-minutes` or `TIA_MCP_WORKER_TIMEOUT_MINUTES` (CLI > environment > default), accepts whole minutes 5–60 with default/floor 5, applies to every request including `hello`, and is reported with its source by `doctor`.
- `ref/` contains compile-time Siemens stubs (`Siemens.Engineering.Base`, `.Step7` and `.WinCCUnified`) so CI can build without TIA Portal installed

**Do not try to run Openness code directly from the host process** — always go through the worker.

## Multiuser (inspection and local sessions)

`bind_project` retains default/null/explicit `bind` behavior and adds six explicit inspections:
`list_portals`, `list_server_connections`, `list_server_groups`, `list_server_projects`,
`list_local_sessions`, `get_lock_state`. Discovery never adopts; inventory
uses persistent Portal-only attachment, never switches/adopts/opens a project. Selectors are exact
raw-key validated; root group requires `{isRoot:true,name:null}`. Verified foreign-PID refusal is
local/NotSent and preserves binding/cursors; genuine context/transport loss still invalidates.
Sessions cover `currentMachineCurrentUser`; locks are non-atomic observations. Typed inspection
is conditional inside the budgeted binding value (60,000/180,000 characters by default), not a new envelope.
Inspection adds no lifecycle elicitation/write audit or session mutation.
See [Multiuser reference](docs/SupportedOperations/MULTIUSER_OPERATIONS_SUMMARY.md).

Binding selects typed already-open local owners by observed `.amc21` identity, supports basic local
status/startup assertions and explicit file-only `.als21` opening through the guarded lifecycle
pipeline. Cold adoption has null ALS provenance and no worker ownership; known same-ALS reuse
requires continuous owner identity. Conditional local `context` includes descriptive capabilities;
mode remains unknown, remote identity null and active connection unknown.
Worker-owned local sources block a different open even when clean; borrowed sources require
proved preservation. No generic session close or automatic terminal cleanup is added.

Content reads (`browse_project_tree`, `plc_read`, `network_read`,
`read_cross_references`, `hmi_read`) work on local sessions. Read handlers use the worker's
`WithEngineeringRoot` (`ProjectBase`).
`ProjectCapabilityCatalog.OperationFor` is the only worker-method→capability map for both host
and worker gates; a new worker method must map through it.

Local sessions also support `plc_write`, `network_write`, `compile_check` and `save_project`.
Content handlers, write and compile included, use `WithEngineeringRoot`, or `WithActiveContext`
when native access or transactions also need the Portal handle. Content services take `ProjectBase`;
capability gates determine eligible container kinds. A local
`save_project` calls `LocalSession.Save()` with the identity re-check adjacent to the save; it
never updates from or checks in to the Project Server, and read-write confirmation says so.
Create, save-as, archive and close stay standalone-only.

## Solution structure

| Project                       | TFM            | Role                                                                                                         |
| ----------------------------- | -------------- | ------------------------------------------------------------------------------------------------------------ |
| `TiaMcpServer`                | net10.0        | MCP stdio server, tool registration, guarded write pipeline, structured batch engine, CLI (doctor)           |
| `TiaMcpServer.Contracts`      | netstandard2.0 | Shared contracts, catalogs and Siemens-free logic (`WorkerRequest`, `WorkerResponse`, all info/result types) |
| `TiaMcpServer.OpennessWorker` | net48          | Worker that loads `Siemens.Engineering.*`, handles all TIA Portal operations                                 |
| `TiaMcpServer.Tests`          | net10.0        | xunit tests; links host source files directly via `<Compile Include>` (not a project reference)              |
| `TiaMcpServer.FakeWorker`     | net10.0        | Scripted worker stand-in for IPC integration tests                                                           |

## Build and test

```powershell
dotnet restore TiaMcpServer.slnx
dotnet build TiaMcpServer.slnx -m:1          # -m:1 serializes builds — required to avoid parallel worker build conflicts
dotnet test TiaMcpServer.Tests --filter "Category!=Packaging"
dotnet tool restore; dotnet csharpier format .   # C# formatting; CI runs `dotnet csharpier check .`
```

`.csharpierignore` keeps byte-pinned stubs, fixtures, evidence, probe sources and XML/project files
unformatted. Tests that pin production source text go through `SourcePins` (TestSupport), which
compares whitespace-insensitively; never pin raw source line layout.

The same build (with stubs) and test commands run on Linux and macOS; tests about Windows itself
skip there with a `Windows-only:` reason (`[WindowsFact]`/`[WindowsTheory]`, only for that), and
the `build-and-test-linux` job in `.github/workflows/linux.yml` keeps it green.

Packaging tests (`Category=Packaging`) are excluded from the default run and run in their own CI
workflow only when packaging files change. When you touch a product `.csproj`,
`Directory.Build.props`, `global.json`, `scripts/verify-doctor-package.ps1`,
`scripts/verify-reference-stubs.ps1` or `reference-stubs/`, also run
`dotnet test TiaMcpServer.Tests --filter "Category=Packaging"`.

CI/stub build (no TIA Portal needed):

```powershell
dotnet build TiaMcpServer.slnx -m:1 /p:UseTiaPortalReferenceStubs=true
```

Local dev (uses real TIA assemblies):

```powershell
dotnet build TiaMcpServer.slnx -m:1 /p:TiaPortalV21Dir="C:\Program Files\Siemens\Automation\Portal V21\PublicAPI\V21\net48"
```

## Write safety model

For this and later write changes, leave semantic acceptance and explicit refusals to TIA Portal.
Add a native-behavior guard only for a demonstrated Portal crash or silent failure to perform the
requested operation. Before adding or broadening one, inspect existing live reports and probe the
exact missing native operation independently of the proposed guard. Record the native return or
exception separately from fresh content, existence and other relevant postconditions, including
partial changes and library linkage. A modal refusal, successful unlinking or an untested combination
does not by itself justify a block guard. Scope any protection to the evidence; keep untested paths
explicitly unqualified. Request-shape, access, binding, stale-content and target-identity protections
remain part of the shared write contract.

Access tiers are capability presets in the shared `OperationPolicyCatalog`, enforced at discovery,
host dispatch before worker activity, and worker dispatch before Siemens calls. Unknown operations
are denied in every mode. `SessionSelection` is permitted in every mode: `bind_project` adopts or
switches to an already-open project without opening, creating, saving or closing. Ordinary reads
never bind or switch. Content tools take no `projectPath`: with no verified binding (a configured `--project` is grounded by status first) they return `binding_conflict` and the caller must `bind_project` first; a retired `projectPath` is a canonical `validation_error`. Only `open_project` and `create_project` open a project; there are no implicit
opens. Worker ownership does not survive detach. Read-only never opens, creates, saves or closes.
Lifecycle confirmation follows access mode. `plc_write`, `network_write`, `hmi_write` and `vci_write` use guarded writes with no server elicitation; no tool uses safety tokens.

Lifecycle, Network, PLC, HMI and VCI writes use the guarded single-call pipeline. Lifecycle confirms every
actual read-write call; Network, PLC, HMI and VCI have `ConfirmsEveryCall=false`, no acknowledge guards, and
zero server elicitation in read-write, full, or dry runs. The generic batch tools
(`preview_write_batch`/`apply_write_batch`), safety tokens, the token core and the legacy write audit
stream were removed.

- **PLC writes**: `plc_write(operations, dryRun=false)` executes all 15 operations directly by default; `dryRun:true` plans a descriptive preview. Write contract `3.0` (`plc_read` stays `1.0`); verified binding, caller order, 50-item limit, first-failure stop, no rollback or replay remain. Actual apply invokes neither `PlcWritePlanner` nor replanning and returns `effects:[]`. Each item resolves current targets immediately before its work, so later items can use earlier creations. Expected target/hash/anchor preparation refusals become failed `applied` items (`success:false`, root `error:null`, `isError:false`), including the first item; earlier mutations remain and later items skip. Raw shape, access and initial binding denials remain pre-execution root errors. Full replacements and patches require a valid same-format `expectedContentHash` checked against a fresh whole export. Response budgets limit delivered content/evidence, not write admission: a valid hash from a complete export remains usable even when the current read budget would omit it; execution never uses truncated content. Creates reach native acceptance without collision inventories. The singleton-OB host/worker veto and worker old-constant-value/descendant-consequence gates are removed; current target/owner uniqueness, supported input, hash and cleanup protections remain. `plc_state_unverifiable`, deletion/overlap and occupied-singleton-OB (`plc_ob_singleton_number_held`) info guards describe previews only, and completed singleton OB creations warn to run a whole-PLC `compile_check`; apply retains truthful shared partial-write warnings. Internal execution evidence supplies canonical actual owner/target identity, including returned create and read-back rename names, plus monotonic `none`/`possible` mutation state stamped before the first mutating native boundary, temporary-source registration included. Cleanup does not reset it; missing/malformed Sent/Unknown evidence stays possible. No inspection RPC or public evidence member is added. Verification is `trusted` for completed non-content items, fresh `contentHash` for completed or possibly mutated content (confirmed no-mutation refusals, worker stale-hash refusals included, get no read-back), and `superseded` from execution-derived object/container keys; confirmed no-mutation refusals do not supersede, while possible partial failures can. Failed non-content items have no verification entry. `update_tag` still renames first and reads `Name` back, failing `postcondition_failed` before other properties if Portal silently ignores the rename. Audit confirmation is `none` in read-write and `policy` in full. At least two source block updates/patches defer only compilation to informational `sharedCompilations`, grouped by the existing parsed PLC selector before verification. `compile_check` stays direct without planning or preview references. See [ADR-0023](docs/adr/0023-direct-plc-apply-with-execution-evidence.md).

  Patch invariants: authorize and validate the public `patch_block_logic` name before normalization, binding or reads. Blocks only; default format XML; the whole served-export hash, including bundle companions/separators, is checked before anchors. XML edits target only the authoritative `.xml` document and return XML-only content; source edits target the whole eligible source. Nonblank anchors must match once including overlapping occurrences, all against original text; spans cannot overlap or cascade. CRLF/LF match equivalently, unmatched characters and lone CR are preserved, and replacement terminators follow the matched span or original starting line (CRLF fallback). Empty replacements are valid; introduced bundle delimiter candidates are refused. Resolve once to an internal `update_block_logic` request with explicit format and no edits; actual per-item preparation supplies that one resolved input to invocation, typed decode, compilation and verification while public responses and `WriteRun.Items` retain the patch. Preview resolution stays separate and is never reused for apply. A preparation refusal is an ordered failed item without native dispatch or read-back. Preserve pure create-then-content-update validation; an additional alias-equivalent earlier creation discovered at preparation is refused there, leaving the prefix applied. Audit v2 keeps original `requestedOperations` and exact full attempted input in conditional `items[].resolvedOperation`; capture immediately before worker invocation, even for rejection/transport failure/`NotSent`, and omit on preview, denial, skipped item or preparation failure before invocation. This input proves neither dispatch nor success and is not public-response-budgeted. No patch mutation worker method, working copy, translation or importer path.

  Library-instance writes use native import, generation and deletion after ordinary target, owner and full-export hash checks. Linked FB/FC/PLC UDT replacement and InWork block or nested-group deletion reach Portal; a successful committed replacement may remove library linkage, and an explicit native refusal may open a modal Portal dialog; whether the call waits for acknowledgement (and so may hold until the worker timeout) is unverified. The Library type-version workflow remains available for managed version changes. Preview, update-only targeting, patch admission, cleanup and already-classified fatal Portal-loss handling retain their contracts; the separately logged import-observation fatal-classification gaps remain unresolved.

  Read-back evidence: optional PLC-only `verification.operations[].readBack` compares submitted execution content (resolved patches included) with the existing nonempty verification export after shared compilation. Mismatch changes no execution/verification success or full-export `actual`/`contentHash`; failed content attempts may expose observations, while successful superseded items, previews, non-content items and empty/failed exports omit it. Both equality flags use selected `xmlDocument` or fallback `wholeText` scope: raw equality is exact, normalized equality converts CRLF/lone CR to LF only, and side SHA-256 values are diagnostic. One domain-owned excerpt allowance bounds preview diffs or actual read-back (40 lines/8,192 raw characters per side, 512 per line, 320 lines/32,768 characters per call), with no refunds; apply spends none on descriptive planning/replanning. Generation truncation retains summaries; encoded delivery budgeting removes read-back excerpts then comparisons before aggregate checks/hashes, records nested omissions and may make delivery success false without changing item/verification truth. No shared verification contract or worker call is added.

- **Network writes** use contract `3.0`. `network_write(operations, dryRun=false)` executes by
  default. Explicit `dryRun:true` previews from one hardware snapshot. Connected deletion is
  informational in preview. Incomplete consequence inventory adds a `block` guard to the preview. Apply
  forwards the original validated selectors and resolves current targets and dependencies in
  the worker immediately before each item. Apply returns `effects:[]` and omits preview guards.
  Require one exact already-open verified binding. Process up to 50 unique-ID items in caller
  order, stop at the first preparation or mutation failure and never roll back the batch or replay.
  Each failure after execution starts is an ordered failed item, including when the first item fails.
  Configure stops at the first native rejection in Address, SubnetMask, auto-generation, PN name,
  Subnet, IoSystem order. A carried typed failure result retains `deviceName`, `appliedSettings`
  and `messages`. Earlier settings may remain applied. Admission reserves delivery space for each configure
  item's possible recovery result before binding. Native exception type determines `engineering_rejected` or
  `worker_operation_failed` (below). The sole Network native-behavior guard checks an attempted
  subnet rename against the observed name before commit. A silently ignored rename fails
  `postcondition_failed`. Duplicate IP detection belongs to TIA hardware compilation.
  Reject legacy `confirm`, `acknowledge`, unknown roots and nonboolean `dryRun` with the
  canonical `validation_error`, `isError:true` and no audit record. Entered validation, binding
  and planning denials use a canonical root error and one audit v2 record. Read-write actual
  confirmation is `none` and full actual confirmation is `policy`. Previews and denials use
  `none`, and info/block satisfaction is null. See the [Network reference](docs/SupportedOperations/NETWORK_OPERATIONS_SUMMARY.md) and [ADR-0024](docs/adr/0024-direct-network-apply-with-execution-evidence.md).
- **Project lifecycle writes** (`open_project`, `create_project`, `save_project`, `save_project_as`, `archive_project`, `close_project`): contract `2.0`, available in read-write and full. `dryRun=true` describes targets, effects, and guards without mutation or elicitation. Every actual read-write call requires one form elicitation `accept` plus boolean `confirm:true`, even with only info guards or none, followed by a fresh consequence and guard comparison. Missing capability, decline, cancel, timeout, or transport failure denies with `access_denied`. Full mode prepares directly under the binding lease, returns `effects:null`, and satisfies acknowledge guards by policy. A cross-destination open retains the source-preservation probe. Archive and close without save retain the strict dirty-state probe. Occupied create/save-as destinations and archive output within the source tree retain their pre-dispatch guards. Open, create and save-as validate the returned destination before publishing a verified binding. Block guards stop actual calls in either mode. See [ADR-0027](docs/adr/0027-direct-project-lifecycle-apply.md).
- **HMI writes** use contract `3.0`. `hmi_write(operations, dryRun=false)` executes up to 50
  unique-ID items in caller order across nine Unified tag-table, tag and discrete/analog alarm
  operations on standalone and bound local-session roots. HMI reads use `1.1`. Explicit
  `dryRun:true` collects one initial public-read evidence set per HMI and simulates effects.
  The incomplete-evidence block, two delete advisories and 200-cross-reference-query cap apply
  only to preview. Actual apply forwards the original HMI selector and resolves the unique
  current owner and target or required group immediately before each item. Later items can use
  objects created or renamed earlier in the call. Apply returns `effects:[]`, omits preview guards,
  and retains the shared partial-write guard where applicable.
  Initial shape/access/binding denials are root errors. Current-target and native refusals
  become failed `applied` items with root `success:false`, `error:null` and MCP `isError:false`.
  Apply stops at the first failure without batch rollback or replay.
  Portal decides collisions, tag-create table placement, references, connections and bound-tag
  `dataType` acceptance. Request shape requires `plcTag` with `connection` and `plcTag` or
  `dataType` for a create. Failed creates attempt identity-checked cleanup and failed updates
  retain earlier changes. `appliedProperties` lists completed stages. A failed stage can
  already have changed a culture. Typed Siemens failures carry `engineeringError` unless
  `portal_lost` takes precedence. Partial outcomes depend on writer allocation.
  Internal execution evidence records the observed owner, target and monotonic `none`/`possible`
  state. Table-delete supersession probes only earlier successful tag identities in the
  selected table. Shared verification marks completed items `trusted` or `superseded`. Failed
  attempts with possible mutation can supersede and confirmed no-mutation refusals cannot.
  Apply invalidates HMI read snapshots. Public reads, Validate and HMI UI compile are separate
  checks. Retained locator entries still require fresh uniqueness traversal and clear on next
  locator use after owner change. See the [HMI reference](docs/SupportedOperations/HMI_OPERATIONS_SUMMARY.md) and [ADR-0025](docs/adr/0025-direct-hmi-apply-with-execution-evidence.md).
- **VCI** uses read contract `1.0` and write contract `3.0` on a verified standalone project.
  Writes apply by default, resolving current workspace, scope and mappings in caller order for up
  to 50 unique-ID items. Apply returns `effects:[]` and stops after the first failed item without
  batch rollback, replay or server elicitation. `dryRun:true` plans the first item per case-insensitive
  workspace and reports dependencies and advisory information. It never reads status. The host checks
  every create root against the pinned project path before preview or mutation and reserves preview
  guard and effect space before its first planning read.
  Worker creation directly rechecks exact shared roots, ignoring case and trailing separators. Nested
  roots and duplicate names reach Portal. Directory segments and containment are guarded. Leaf checks
  cover path boundaries and ADS. Length counts the complete 259-character path, including four
  characters for `.xml` or an eight-character reserve for other formats. Portal owns existing-file and
  mapping-key overwrite, companion-file deletion and disruption of another mapping.
  Native VCI receives only leaves. Before creating export directories, the worker refuses effective
  `SimaticSD` for an SCL safety cyclic-interrupt OB when the owning CPU's Safety runtime group uniquely
  matches the selected native OB by FOB name and number. Preview reports this finding as an advisory.
  The local apply refusal is `worker_operation_failed` without a Siemens exception type.
  Sync uses fresh `GetStatus()` and owner checks, with an adjacent status reading on workspace sync.
  Import prefilters before one ExclusiveAccess transaction and needs `compile_check` after success.
  Saving the project persists workspaces and mappings.
  Typed outcomes carry at most 20 leaf failures in encounter order with 500-character messages and
  `failuresOmitted`. Counts remain uncapped and import prefilter failures can precede synchronization
  failures. Shared workspace verification reports `trusted` or `superseded` without native read-back.
  Failed items have no verification entry. A matched timeout breadcrumb or the direct `portal_lost`
  path retains available attempted-leaf context. Binding is invalidated and recovery is explicit.
  See the [VCI reference](docs/SupportedOperations/VCI_OPERATIONS_SUMMARY.md).
- Planning or direct preparation, mutation, verification, and audit run under one pinned project-binding lease. Direct preparation never contributes descriptive plans or audit preconditions.
- Lifecycle returns one canonical document with typed `result` and `verification`; rejection has top-level `error` and `isError:true`, while attempted mutation/verification failure has `success:false`, `error:null`, and `isError:false`. Inspect possible mutation before retrying.
- Lifecycle calls append one audit v2 record, including dry runs and blocked calls, under `%LOCALAPPDATA%\TiaMcpServer\audit`; confirmation records `client`, `policy`, or `none`, and guard satisfaction is `client`, `policy`, or null. Client-returned acceptance does not prove a human saw a prompt.
- The removed startup switch is rejected with: `--confirm-with-user was removed. Confirmation follows the access mode: read-write asks for every lifecycle call; use --access-mode full to run lifecycle tools without prompts.`
- Doctor reports Warning for an unbound writable session with remediation naming `bind_project`. Project-tree cursors reject binding ID/revision changes as `cursor_binding_mismatch`.
- **Portal loss**: `Program.Execute` delegates to `WorkerExecution`: `NonRecoverableException` maps to `portal_lost` across worker domains; an escaping `EngineeringException` does too only when the session observed unexpected disposal of a current Portal attachment during that execution. Deliberate detach, stale callbacks and earlier disposal do not qualify; classification uses cached event evidence, never message matching or native liveness probes. The host invalidates verified binding/cursors without replay. Broad Network recovery, XML-bundle export, cached HMI liveness and Multiuser inventory exclude fatal loss through `OpennessExceptions.IsRecoverable`; original fatal inventory exceptions survive final identity checks. Strict HMI discovery preserves original engineering exceptions; lenient inventory diagnostics remain unchanged. The locator evicts entries on a different managed root handle without native equality; this is cache ownership, never a binding identity check. Existing narrower property policies, typed post-mutation failures, cleanup warnings and completed-operation stamping retain their contracts. VCI's writer keeps its outcome-bearing mapping. Broader native fault locations and write interruptions are untested.
- **No token-bound write surfaces.** Tokens are retired in favor of one guarded single-call
  pipeline (validate, verified binding, resolve targets, guards, `dryRun`, mutate, verify, audit).
  A new write domain builds on that pipeline (`Safety/Pipeline`), as `plc_write` and
  `network_write`, `hmi_write` and `vci_write` do; do not reintroduce a snapshot reader, `SafetyRead` catalog, or token.
- **Write preview references.** All 11 mutation tools can return a short-lived `previewId` from a
  complete dry run without a block guard. It restores the canonical request through the same apply
  path and retains access, binding, confirmation and current-state checks. Bind references to the
  tool and original binding/runtime context. Keep claim retirement independent of response delivery
  and only release a failed claim for retry after affirmative no-send and no-change evidence.
  See [ADR-0028](docs/adr/0028-write-preview-references.md).

Network read roots declare `contractVersion:"1.0"` and write roots declare `contractVersion:"3.0"`.
Both retain warnings arrays and explicit nulls.
Write phases are `preview`, `applied`, `blocked`, `error`; attempted failures have `error:null`
and MCP `isError:false`. Sparse `appliedSettings` keys are `Address`, `SubnetMask`,
`PnDeviceNameAutoGeneration`, `PnDeviceName`, `Subnet`, `IoSystem`; effect settings split
`IoSystem` into scalar `IoSystemSubnet`/`IoSystemNumber`. Effect `currentSettings` are snapshot
strings/nulls without inspection metadata. Shared verification is `{success,operations,omission}`;
entries are `{operationId,success,check,expected,actual,message}` with `trusted` or `superseded`,
without another native read-back. The internal execution ledger uses observed identities and the
mutation state `none` or `possible`, stamped before the first native mutation. Configure keys
nest device, interface names/positions and raw node ID under the device key, and a successful
connection also keys its subnet. Optional type evidence constrains
selection. A later attempted item can supersede an earlier success when it fails after possible
mutation. Confirmed no-mutation failures cannot supersede.
Failed/skipped Network items have no entry, so `verification.success:true` with root `success:false`
is by design. Immediate verification, `skippedSettings`, `finalChecks` and device-count fields are
retired. Initial selector misses are `target_not_found` or `target_ambiguous`.
`postcondition_failed` covers late worker drift, unreadable created subnet identity and ignored
subnet rename (plus PLC's `update_tag` rename read-back).

Failure categories from Siemens: `engineering_rejected` is an `EngineeringTargetInvocationException` that reaches the shared `WorkerExecution` classifier from a mutation worker method (`OperationPolicyCatalog` `ProjectMutation`); the mutation flag spans the entire method, including connection, identity and target checks before any native write, so this category does not prove a setter/create was reached. VCI deliberately classifies its read-only exact-root check before `create_workspace` as a read: even an `EngineeringTargetInvocationException` there remains `worker_operation_failed` with `engineeringError`. Every other Siemens `EngineeringException` reaching that classifier stays `worker_operation_failed`; reads never produce `engineering_rejected`, and `portal_lost` wins over both. The type decides, never message text (messages follow the Portal UI language). Both carry the conditional `engineeringError {type, message, inner[]}` (message cut at 4,000 characters, chain at 8, silently). The shared item-failure projection copies it for every write tool. `WorkerExecution.Classify`/`Describe` serve the shared catch and Network configure wrap sites; the latter produce `WorkerOperationException.EngineeringError` and `ConfigureNetworkDeviceOutcome`. A wrapped engineering failure is also checked for current-execution Portal disposal; `portal_lost` retains its partial configure outcome and invalidates binding. Other Network mutation paths and PLC tag, table, group, block-create and delete paths can reach the shared Siemens catch. HMI and VCI write wraps preserve classification and `engineeringError` alongside their typed partial outcomes; `portal_lost` takes precedence and retains an available outcome without `engineeringError`. PLC block-content imports (`update_block_logic`, including resolved patches) classify a recoverable native `Import`/`GenerateBlocksFromSource` exception through the shared classifier and carry verbatim `engineeringError` alongside the typed outcome; `error` and warnings stay sanitized, and pre-target refusals and post-import observation failures stay `worker_operation_failed` without `engineeringError` ([ADR-0029](docs/adr/0029-content-import-native-rejections-expose-engineering-error.md)). PLC type-content imports (`update_type_content`) run through the same block-import coordinator and report the same typed outcome (worker capability `typed-type-import-outcome-v1`): a recoverable native `Import`/`Generate` exception carries `engineeringError`, preflight refusals carry a `not_started` outcome, and success needs a completed import plus a succeeded final read of the present type. The whole-PLC compile after the import is an observation in `compileStage`/`compileReport` and never fails the item; import-outcome compile rows carry sanitized compiler text, `object` and structural `owner` (`target`/`other`, untagged when the target node is not recognized, [ADR-0030](docs/adr/0030-import-compile-diagnostics-owner-and-exposure.md)); a refused final read is `postcondition_failed` and a fatal final read escapes as `portal_lost`. Open follow-ups are in `docs/IMPROVEMENT_LOG.md`.
`PersistentWorkerTransport` validates raw `configureNetworkDeviceOutcome` with `NetworkPayloadContract.ValidateEnvelopeOutcome` before the permissive `WorkerJson.Envelope` reader. Wrongly cased/duplicate outcome roots or missing/unknown/wrongly cased/duplicate members in a non-null outcome fail `protocol_error` without publishing the rejected evidence. An absent or explicit-null outcome remains allowed and leaves applied state unknown; do not normalize malformed recovery evidence into an apparently empty applied subset.
Worker identity comparisons of live Openness objects (owner resolve-back, ancestor containment, read-selector interface-owner diagnostics) use `object.Equals`, never `ReferenceEquals`; the cycle guards over live ancestor/owner hierarchies keep `ReferenceEquals`.
Budget complete canonical responses at 180,000 characters and individual values at 60,000 by default.
Those are `StructuredOperationBatchPayloadBudget.Default*Chars`; `MaxItemChars`/`MaxDocumentChars` are the
effective limits, raised once at startup by `--max-item-chars`/`--max-document-chars` (or
`TIA_MCP_MAX_ITEM_CHARS`/`TIA_MCP_MAX_DOCUMENT_CHARS`, raise-only, at most 1,000,000). New budget code
reads the effective properties, never a literal; project-tree pages, hardware pages and the worker
compile report keep their own fixed 60,000 limits.
Write admission reserves aggregate encoded IDs/protected summaries before binding; the 256-character
per-ID limit remains unchanged, with no smaller per-ID limit. HMI and Network admit the actual-apply
shape only and check a preview's guard/effect reserve after binding, before planner reads. Root `omission` is null when complete;
whole diagnostic/value omissions can make delivery success false while trusted execution/item/
verification summaries remain true. Audit stores exact delivered document/hash and actual item statuses.
Inspect with original exact selectors before retry; omission metadata is not a selector.

## Structured JSON contract rules

The canonical JSON contract lives in `TiaMcpServer/Json/CanonicalJson.cs`,
`TiaMcpServer/Tools/StructuredToolResult.cs` and
`TiaMcpServer/OperationBatches/StructuredOperationBatch*.cs`. These rules bind every tool on it
and any future tool that migrates onto it:

- **Reuse the shared gate.** A new structured tool builds on `StructuredToolResult` /
  `StructuredOperationBatch`; do not hand-roll a parallel canonical-JSON mechanism for a new
  domain. `CanonicalWriteSafety` and the generic-batch token infrastructure are retired.
- **Text and structured documents are the same document.** A migrated tool's `content` text block
  and its `structuredContent` come from exactly one `CanonicalJson.Serialize` call. They must
  never be built from two independent renderings that could drift apart.
- **Worker success payloads are typed.** A migrated tool declares exactly one CLR result type per
  operation (see `TiaMcpServer/Network/NetworkPayloadContract.cs` for the pattern) and rejects a
  payload that does not decode as that type — category `protocol_error` — rather than forwarding
  worker-shaped data under a schema that does not describe it. The rejected payload is never
  echoed back.
- **Required members are enforced by the reader.** A host decode of a worker payload whose root
  writes explicit nulls goes through the worker-payload reader
  (`CanonicalJson.DeserializeWorkerPayload` / `NormalizeWorkerPayload`). Every member is required
  unless it is declared conditional with `[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]`.
  A new conditional member is added to `ConditionalMemberRegisterTests`, with a description stating
  when it appears. Do not hand-write required-member lists.
- **No nested JSON strings.** A migrated tool's operation results are real JSON objects/arrays
  under the response document, never an escaped JSON string a caller has to parse a second time.
- **Every tool is structured or registered as legacy.**
  `TiaMcpServer.Tests/Tools/ToolOutputContractConformanceTests.cs` fails when a tool is neither
  on this contract nor listed in its legacy register with a reason. When a tool migrates, remove it
  from that register and add a success probe and a rejection probe. The target envelope and
  migration order are in `docs/roadmap/json-contract.md`.

See `docs/ARCHITECTURE.md` §7a for the full seam description and the exact host-to-worker
selector boundary, and `docs/SupportedOperations/NETWORK_OPERATIONS_SUMMARY.md` for the concrete
Network contract these rules describe in the abstract.

## Key conventions

- **`global.json`** pins stable .NET SDK 10.0.400 with `rollForward: latestFeature` and disallows prerelease SDKs — use `dotnet` commands, not version-specific aliases
- **Tests link host source files** via `<Compile Include>` instead of a host project reference. Network/Tools files are explicitly enumerated; add new files to `TiaMcpServer.Tests.csproj` when needed. `Safety/Pipeline` uses a glob. Check actual project wiring before assuming a new source file is tested.
- **HMI worker methods** are named `hmi_<operation>` (e.g. `hmi_list_tag_tables`) because `OperationPolicyCatalog` is one flat namespace and PLC already owns `list_tag_tables`/`create_tag`/...; `HmiOperationCatalog.WorkerMethod` is the single mapping. The worker method names live in `TiaMcpServer.Contracts/Hmi` (`HmiReadMethods.All`/`HmiWriteMethods.All`) and feed `OperationPolicyCatalog`, `ProjectCapabilityCatalog` and the worker dispatch switch; `HmiOperationCatalog.WorkerMethod` stays the public-to-worker map, and tests pin the two against each other. Read parameters travel in `WorkerRequest.HmiQuery`; the nine writes use `WorkerRequest.HmiWrite` and map to the `hmi_write` capability through `ProjectCapabilityCatalog.OperationFor`. Every HMI content handler uses `WithEngineeringRoot`. Classic HMIs (type name `Siemens.Engineering.Hmi.HmiTarget`) fail `target_kind_unsupported`; the worker does not reference `Siemens.Engineering.WinCC.dll`. `hmi_read` is read-only, in every mode, 1-50 items, paging `limit` 1-2000 default 100. Paged operations also return an opt-in snapshot `nextCursor` (host-sealed by `HmiPageCursorCodec`; the worker `HmiSnapshotStore` holds at most 4 snapshots, 10-minute idle lifetime, offset-only scans included). `validate` adds name-scoped `memberTags`, `loggingTags` and `screenItems` (`name` required, not in `all`); see [HMI reference](docs/SupportedOperations/HMI_OPERATIONS_SUMMARY.md).
- **Library reads**: `library_read(operations)` is registered in every mode (contract `1.0`, 1-50 independent items, five operations: `list_global_libraries`, `inspect_library`, `list_children`, `list_versions`, `list_dependencies`). Read-only means read-only: no Open/Retrieve/Save/Close/Create/Delete or setter in any library read path. Every call needs a verified binding (all-global batches included); global reads use the bound Portal, so the tool has no Portal argument ([ADR-0015](docs/adr/0015-portal-scope-reads-under-binding-gate.md)). All library worker methods use the bound route (`SendBoundProjectRequestAsync`, worker `WithActiveContext`) and are `Observe`; the names live in `TiaMcpServer.Contracts/Library` (`LibraryReadMethods`) and map through `ProjectCapabilityCatalog.OperationFor`: `library_project_*` to `library_project_read` (`standaloneOnly`, not a tool name), `library_list_global_libraries` and `library_global_*` to `library_read` (`projectContent`, `notYetDelivered` on server projects). `list_global_libraries` enumerates `GetGlobalLibraryInfos()` (every available library, with nullable `libraryType` and `isOpen`); the other global operations resolve only libraries open in the bound Portal (exact name or case-insensitive full path), and an unopened match is `target_not_found`. Paging uses host-sealed snapshot cursors on the generic worker core (`PageSnapshotStore<T>`, `SnapshotPager`) shared with HMI, but with its own library store (at most 4 snapshots, 10 idle minutes); the frozen row order is paged with live values. A flag that cannot be read is null with a diagnostic, never false. The worker raises `binding_conflict` only for identity or Portal-attachment loss. Type selectors accept `typeName` or `typeGuid`; omitted `folderPath` searches the whole type tree, `[]` means root, a path narrows the folder. `list_dependencies` accepts `versionNumber` or `versionGuid` and selects the default when omitted; ambiguous matches fail `target_ambiguous`. Library writes are the separate `library_write` tool (next bullet). See [Library reference](docs/SupportedOperations/LIBRARY_OPERATIONS_SUMMARY.md).
- **Library writes**: `library_write(operations, dryRun=false)` (write contract `2.0`, read-write/full, 22 operations: six global-library lifecycle, two folder, four master-copy, eight type and two global metadata operations) uses `Safety/Pipeline`: 1-50 unique-ID items in caller order, stop at first failure, no batch rollback or replay, no token/public confirmation argument, every call needs a verified binding. `LibraryWriteMethods.Validate` owns closed members. Worker methods are `library_global_<operation>` or `library_project_<operation>`; plans are Observe `library_global_plan`/`library_project_plan`, mutations are `ProjectMutation`. `ProjectCapabilityCatalog.OperationFor` maps global methods to `library_write` (`projectContent`, allowed on local sessions) and project methods to `library_project_write` (`standaloneOnly`). Any project-library selector on either side, or `create_master_copy`, `instantiate_master_copy`, `create_type`, `create_type_version`, `release_type_version`, `instantiate_type_version`, takes the project route. `CapabilityOperations(items)` refuses the first unsupported capability before worker activity. `ConfirmsCall(items)` prompts once in read-write only for calls containing global-library lifecycle; content-only and full calls never prompt. Library opts out of `PlansBeforeApply(items)` and keeps its execution checks in the writers. Previews and prompting calls still plan. Unplanned apply returns `effects:[]`, resolves targets and checks next to each native call, and may use earlier creations. A planned supported dependency is descriptive `createdByItem`; a library created/opened/retrieved in a prompting call must be used later. A collision or missing target on unplanned apply fails the item after earlier items have run. See [ADR-0016](docs/adr/0016-library-write-staging-and-lifecycle-prompt.md) and [ADR-0017](docs/adr/0017-library-writes-apply-without-planning.md).
- **Library lifecycle and master copies**: Global-library lifecycle is Portal-scope, exempt from the project lifecycle's standalone-only rule, with no worker-owned/borrowed distinction. The binding snapshot's Portal process id supplies identity. `close_global` requires `closeAction`; `save` calls `Save()` only when modified (clean read-only close returns `saved:false`); discard always reports `library_discards_changes`. Save/close/archive require `UserGlobalLibrary`; archives use `Compressed` and append `.zal21` case-insensitively. Master-copy create/copy checks names OrdinalIgnoreCase within master copies only (`library_master_copy_exists`); a native rename fails `postcondition_failed` with `actualName`, and instantiate uses `ThrowIfExists`. `open_global` always calls `Open`; `alreadyOpen` is plan-time evidence when planned. Create/open/retrieve report returned `Path.FullName`. Duplicate global names are `target_ambiguous` (use path). `delete_folder` previews contents recursively, capped at 200 with `contentsTruncated`, with `library_deletes_folder_contents`; unreadable check evidence is `library_state_unverifiable`. Library folder names are ordinal; PLC groups OrdinalIgnoreCase. Library writes do not drop library-read snapshots. Typed `libraryWriteOutcome` is validated by `LibraryWritePayloadContract.ValidateEnvelopeOutcome` before the permissive reader; malformed evidence is `protocol_error`. `LibraryVerificationPolicy` derives resolved identity keys from success results/failure outcomes; shared verification is `trusted`/`superseded` without an additional native read-back. An attempted failure without outcome falls back to library-level supersession unless it is a precondition refusal. See [Library reference](docs/SupportedOperations/LIBRARY_OPERATIONS_SUMMARY.md#writes-library_write).
- **Library type writes**: `create_type`, `create_type_version`, `release_type_version`, `set_default_type_version`, `synchronize_type`, `instantiate_type_version`, `delete_type`, `delete_type_version` support FB, FC and PLC UDT. `create_type` takes a plain PLC source without `scope`, checks whole-project-library name collision and existing type linkage, then exports and converts it under `ExclusiveAccess` and one project transaction; failed linkage rolls back conversion. `create_type_version` takes a linked PLC instance, SimaticML XML and fresh `xml:sha256` `expectedContentHash`; mismatch is `state_changed`. It stages operation-owned content and calls `Versions.CreateFromDocuments(new DirectoryInfo(path), ...)` without a test environment; never pass the DirectoryInfo returned by `Directory.CreateDirectory`. `replaceInWork` defaults false; Portal refuses an existing in-work version without replacement. All type operations are content-only and never prompt. Release is project-only, selects in-work, never automatically creates/releases dependencies, and rejects a number not higher than every released version (`library_version_not_higher`); omitted number uses Portal's prefilled value. Version components are nonnegative Int32 values, exactly three parts and not `0.0.0`; Portal's safe release range beyond probed values is unknown. Exact `versionNumber` or `versionGuid` is required by `set_default_type_version`; it does not accept `inWork`. Other omitted version selectors use the default. Release/set-default/synchronize return defaults before/after and never restore them. Instantiate/synchronize include dependencies; native placement may reuse a same-type instance or choose a suffixed name for a plain-object collision, so inspect `instancePaths`. Deletes scan for instances/master copies only in previews/planned calls; native apply decides refusal. A compile-first workflow is recommended for library-placed PLC objects; Portal can require compilation for inconsistent instances, but uncompiled status alone does not prove export failure. Type content changes use `plc_read` → `create_type_version` → release, never `plc_write`. Type results/outcomes carry native receipts separately from shared verification.
- **Worker methods** are dispatched by `method` string in `WorkerRequest` — add new operations in `TiaMcpServer.OpennessWorker/Program.cs` switch expression, then register them in their owning domain catalog and invoker. A worker method is not automatically a public operation; Network, PLC, HMI and Library each use their own request, catalog, and invoker.
- **Engineering paths** (from the MCP caller, startup options or TIA Portal: projects, libraries, archives, VCI roots, export targets, install roots, bundle names, Openness `FileInfo`/`DirectoryInfo` via `WindowsPath.FullNameOf`) go through `TiaMcpServer.Contracts.Paths.WindowsPath`, never `System.IO.Path`; local runtime paths (temp/staging, audit, worker locator, installer) keep `System.IO.Path`. On Windows `WindowsPath` is the BCL; elsewhere it emulates Windows rules for Windows-shaped paths ([ADR-0022](docs/adr/0022-windows-path-semantics-off-windows.md)).
- **Contract types** live in `TiaMcpServer.Contracts` (netstandard2.0) so both host and worker can share them — no Siemens dependencies here
- **Worker payload JSON** goes through `WorkerJson.SerializePayload` with `ExplicitNullPayload`. Payload contracts write null members and are decoded through the worker-payload reader. A member omitted when null must be declared conditional with `[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]` and registered in `ConditionalMemberRegisterTests`.
- Siemens DLLs are **never committed** to the repo or the NuGet package

- **Global-library metadata**: Only global `inspect_library` accepts `includeMetadata:true`; omitted/false skips metadata getters and omits the member. Project true or the flag on another operation is `validation_error`. `LibraryMetadataReader` supplies the same metadata on every successful `create_global`. Recoverable getters produce null/diagnostics/`complete:false`; products/history cap at 100/50, while comments/languages use whole-value omission. `AuthorMetadataRules` caps creation/release authors at 255 UTF-16 code units in host and worker; creation also requires nonblank supplied text. Preserve accepted text exactly and keep omitted typed creation. Unexpected metadata failure after creation retains captured `libraryWriteOutcome.library` when available; inspect before retry. `set_comments`/`set_languages` are global-only metadata mutations, using one ExclusiveAccess/library transaction per item with an exact in-transaction end-state check before commit. No read-only guard, fixed comment-length cap, implicit save, post-failure reread or separate verification RPC. Host aggregate comment text admission uses effective `MaxItemChars`; native lookup/support/refusal remains Portal's authority. A completed rollback may carry captured `metadataChange`; commit/disposal failures have unknown state and no outcome: inspect `includeMetadata` before retrying. Read-only comments can be `worker_operation_failed`/`EngineeringNotSupportedException`, languages `engineering_rejected`/`EngineeringTargetInvocationException`; do not change the shared classifier to unify them. Last writer wins; language removal is absent. See [ADR-0019](docs/adr/0019-library-metadata-transactions.md) and the [operation reference](docs/SupportedOperations/LIBRARY_OPERATIONS_SUMMARY.md#comment-and-language-edits).

## Plans, specs and evidence (lifecycle)

These rules override the default output locations of the superpowers skills (brainstorming: "Write the validated design (spec) to"; writing-plans: "Save plans to") and of any similar tool.

- Specs go to `docs/superpowers/specs/YYYY-MM-DD-<topic>-design.md`, plans to `docs/superpowers/plans/YYYY-MM-DD-<topic>.md`, run evidence to `docs/superpowers/evidence/YYYY-MM-DD-<topic>/`. These three directories are a transient per-PR working area: collapsed in diffs and empty on `main`.
- Never link a transient file from outside `docs/superpowers/`; cite it as "PR #N, commit `<sha>`".
- Before pushing documentation changes, run `python -I scripts/verify-docs.py --archive-tag docs-archive-2026-10-30` (`python3` on Linux/macOS).
- Before the PR merges, delete everything you added there in a final commit (`docs: prune working files`). First move what must survive: a lasting decision to `docs/adr/` (one ADR, see its README), behavior to `docs/ARCHITECTURE.md` or `docs/SupportedOperations/`, follow-ups to `docs/IMPROVEMENT_LOG.md`, the live-verification report to `docs/superpowers/acceptance/reports/`, and verified raw Openness call/response files to `docs/superpowers/acceptance/reports/inputs/` (listed in its `README.md`). MCP-level traces, preflights, restoration dumps and timing outputs are not kept; use `scripts/timing/` for measurements.

## Documentation layout

`docs/` is grouped by audience, not by document type:

| Path                        | Audience                                                                                                                   |
| --------------------------- | -------------------------------------------------------------------------------------------------------------------------- |
| `docs/guides/`              | people **using** the server — installation, client configuration, troubleshooting                                          |
| `docs/development/`         | people **building** the server — building, MCP sandbox testing, packaging                                                  |
| `docs/roadmap/`             | direction — per-area tactical roadmaps (root `ROADMAP.md` is strategic)                                                    |
| `docs/SupportedOperations/` | per-area operation reference                                                                                               |
| `docs/ARCHITECTURE.md`      | the design; keep current per its own §11                                                                                   |
| `docs/IMPROVEMENT_LOG.md`   | engineering log — open follow-ups first, completed work at the end                                                         |
| `docs/adr/`                 | architecture decision records — why the design is as it is; project history                                                |
| `docs/superpowers/`         | live-verification reports under `acceptance/reports/`; transient working area for plans, specs, evidence (empty on `main`) |

Two rules that keep this from re-rotting:

- **A new document under `docs/` is not complete until it is reachable from `docs/README.md`**,
  directly or through the index of its directory. An unreachable document is unfindable in practice.
- **`README.md` is also the NuGet package readme**, declared via `<PackageReadmeFile>` in
  `TiaMcpServer/TiaMcpServer.csproj`. Relative links do not resolve on nuget.org, so every
  cross-document link in `README.md` must be an absolute
  `https://github.com/Czarnak/tia-portal-mcp/blob/main/...` URL. Every other document uses
  relative links.

`README.md` is a landing page: pitch, tool list, write-safety model, architecture summary, quick
start, and the documentation map. Procedure belongs in `docs/`, not in the README.

## Project history

This file states current rules only; it records no history. To find why something is the way it is:

- Decisions and project evolution: `docs/adr/README.md` (each ADR cites the original plans/specs).
- What was verified live, with scope and limits: the reports in `docs/superpowers/acceptance/reports/`; kept raw Openness evidence in its `inputs/README.md`.
- Open follow-ups: `docs/IMPROVEMENT_LOG.md`. Current design: `docs/ARCHITECTURE.md`. Per-area contracts: `docs/SupportedOperations/`.
- Removed plans, specs and evidence: `git show docs-archive-2026-10-30:<path>`; find a path with `git ls-tree -r --name-only docs-archive-2026-10-30 -- docs/superpowers | grep <term>`, or search history with `git log -S"<term>" -- docs/`.

Do not copy acceptance results or dated "live verified" statements into this file.
