# Architecture

This document describes the current `tia-portal-mcp` runtime architecture, tool
surface, access-mode enforcement, project binding, write-safety model, and test
strategy.

## 1. Process topology

Siemens TIA Portal Openness is a .NET Framework 4.8 API. The MCP host targets
.NET 10, so the product is intentionally split into two processes:

```text
MCP client
    |
    | MCP JSON-RPC over stdio
    v
TiaMcpServer (net10.0 host)
    |
    | newline-delimited JSON over private stdin/stdout pipes
    v
TiaMcpServer.OpennessWorker (net48 worker)
    |
    | Siemens Openness / .NET Remoting
    v
TIA Portal V21 or V21.1
```

The host owns the MCP protocol, dependency injection, tool registration,
access policy, session binding, batching, diagnostics, and the guarded write pipeline.
The worker owns every Siemens API call and keeps one long-lived TIA Portal
attachment for its process lifetime.

`TiaMcpServer.Contracts` targets `netstandard2.0` and contains the request,
response, failure-category, path-normalization, and access-policy contracts
shared by both processes.

The source-owned references under `reference-stubs/` generate the two compile-only `ref/`
assemblies and retain version `21.0.0.0` and public-key token `29bfe5fdf4ba5d3b` using a
public-only delay-signing key. Only the net48 worker and compile-only probe reference Siemens;
the host and shared contracts remain Siemens-free. Generated stubs are never runtime inputs,
and all Siemens binaries are excluded from packages; the worker loads installed real DLLs.

The worker is compiled against Openness `21.0.0.0`. TIA Portal V21 and V21.1 both ship that version in
`PublicAPI\V21\net48`, so one worker serves both. `PublicAPI\V21.1` holds `21.1.0.0` and is never a
discovery candidate. `OpennessInstallCandidates` in Contracts builds the ordered candidate list for
both the worker's `AssemblyResolver` and the host's `TiaPortalInstallationLocator`: environment
overrides, then V21, then V21.1. The worker takes the first folder with the required assemblies once
per process and rejects an assembly whose identity differs from the requested one. Openness shows it
only the Portal processes of that installation. See
[TIA Portal discovery](guides/installation.md#tia-portal-discovery) for the order and overrides.

`TiaFileExtensions` in Contracts is the only list of accepted V21 and V21.1 file extensions. The
server does not compare a file's version with the running Portal; TIA Portal decides whether it opens
the file. An archive suffix follows the archived project or library file. See the
[extension table](SupportedOperations/README.md#tia-portal-versions-and-file-extensions).

The worker's active project context supplies typed standalone/local ownership. PR4 selects
already-open local owners by exact `.amc21`/`.amc21_1` engineering identity and opens existing
`.als21`/`.als21_1` files explicitly through the existing guarded lifecycle pipeline.
Content/compile/local-save and terminal-session operations remain deferred. See
[the Multiuser boundary](SupportedOperations/MULTIUSER_OPERATIONS_SUMMARY.md) and
[build boundary and qualification](development/building.md#generated-openness-references).

### Engineering paths (`WindowsPath`)

Paths from the MCP caller, startup options and TIA Portal always denote Windows locations, so
host, worker and FakeWorker handle them through `TiaMcpServer.Contracts.Paths.WindowsPath`
(Openness `FileInfo`/`DirectoryInfo` through `WindowsPath.FullNameOf`); local runtime paths keep
`System.IO.Path`. On Windows every member calls the BCL (`IsPathFullyQualified` uses the ported
BCL rule because netstandard2.0 lacks it), so production behaviour is unchanged. Off Windows,
which only development and CI use, native `/…` paths keep host rules and Windows-shaped paths use
`WindowsPathEmulation`; `WindowsPathParityTests` compare the two on the Windows CI job. See
[ADR-0022](adr/0022-windows-path-semantics-off-windows.md).

### Setup window

`TiaMcpServer.Setup` (net48, Windows Forms) builds `TiaMcpSetup.exe`, which the release zip contains
next to `TiaMcpServer.exe`. It is not part of the MCP runtime and not in the NuGet package. It starts
`doctor`, `clients`, `install` and `uninstall` with `--json` and shows their answers, so the knowledge
about clients and checks stays in the host. See
[ADR-0037](adr/0037-setup-window-is-a-client-of-the-command-line.md).

### Installer

`scripts/build-installer.ps1` packs the files of the release zip with Velopack, and `publish.yml` adds
the results to the release: the installer, the package of the version, a small package with the changes
since the previous version, and `releases.win.json`, which lists them.

The installer creates `%LOCALAPPDATA%\TiaPortalMcp`. `current` holds the program and is replaced as a
whole by an update; `Update.exe` next to it does that and uninstalls. Velopack also starts
`TiaMcpSetup.exe` without a window at these moments, and `InstalledProgram` answers. The window reads the
releases of this repository through the public interface of GitHub. `ServerLock` keeps an update and a
running server apart. See [ADR-0038](adr/0038-velopack-installs-and-updates-the-release-files.md).

## 2. Host startup and access modes

`TiaMcpServer/Program.cs` handles six entry paths:

- `install` registers a client or previews registration with `--dry-run`; its default is read-only.
  It runs the client's own command where the client has one, and otherwise edits its JSON
  configuration file.
- `uninstall` removes that registration in the same way.
- `clients` lists the supported clients and their current registration. It changes nothing.
- `doctor` runs environment diagnostics.
- `--version` or `-v` prints version information.
- All other invocations start the MCP server.

The access mode is resolved once at startup with this precedence:

1. `--access-mode read-only|read-write|full`, `--read-only`, or `--read-write`
2. `TIA_MCP_ACCESS_MODE`
3. `read-only` by default

Malformed explicit access-mode arguments are rejected instead of silently
falling back to another mode.

`AccessModeParser` retains the source (`default`, `option`, or `environment`). Startup stderr
appends it to the access-mode banner and prints an editing hint only for the default case.
Doctor uses the same parser and suffix; JSON writes `accessModeSource` beside `accessMode`.
An `OpennessWorkerClient` constructed without an explicit policy also defaults to read-only.
See [ADR-0018](adr/0018-read-only-default-access-mode.md) for the default decision.

The structured response budgets are resolved next by `Cli/PayloadBudgetParser`, per value:
`--max-item-chars`/`--max-document-chars`, then `TIA_MCP_MAX_ITEM_CHARS`/`TIA_MCP_MAX_DOCUMENT_CHARS`,
then the defaults of 60,000 characters per value and 180,000 per response. Limits are raise-only
(at most 1,000,000) and the value limit may not exceed the document limit; an invalid value exits
with an error. `Program` passes the result to `StructuredOperationBatchPayloadBudget.Configure`
before the host is built, so every budget reads the effective `MaxItemChars`/`MaxDocumentChars`
properties; `DefaultItemChars`/`DefaultDocumentChars` keep the defaults. The worker is unaffected,
and project-tree pages, hardware pages and the compile report keep their own fixed 60,000 limits.
See [response size limits](guides/mcp-client-configuration.md#response-size-limits).

`Cli/WorkerTimeoutParser` resolves `--worker-timeout-minutes` (separate or `=` form), then
`TIA_MCP_WORKER_TIMEOUT_MINUTES`, then the default of 5 minutes, once at startup. Whole minutes
from 5 (the floor) to 60 are accepted; invalid values reject startup. `Program` passes the
effective value to the existing `OpennessWorkerClient(requestTimeout:)` parameter for every
worker request, including `hello`. Startup stderr reports the minutes; `doctor` reports both
the minutes and their source (`default`, `option`, or `environment`). Raising the timeout also
delays detection of a hung worker startup. See [worker timeout](guides/mcp-client-configuration.md#worker-timeout)
for client limits and mutation recovery.

### Read-write mode

Read-write exposes twenty-one tools: eight observation tools, `bind_project`, `compile_check`,
`network_write`, `plc_write`, `hmi_write`, `vci_write`, `library_write`, and six lifecycle tools. It permits `Observe`, `TemporaryExport`,
`SessionSelection`, `Compile`, `ProjectMutation`, and `ProjectLifecycle`. The four data write tools
never elicit; `library_write` asks once only when a call contains a global-library lifecycle operation, and every actual
project lifecycle call asks once through client form elicitation.
Reads never bind, switch, or open; `bind_project` selects an already-open project.

### Full mode

Full exposes the same twenty-one tools and permits the same capabilities; it adds no tools or
operations. Lifecycle runs under policy without server elicitation. Block guards stop the call in
every mode. PLC run/stop (`start_plc`/`stop_plc`) was removed; `OperationCapability.OnlineControl`
remains as a reserved value with no operation and is permitted in no mode.

### Confirmation configuration

Confirmation derives from the binding gate's access mode. Read-write asks once for every actual
lifecycle call, even with no guards or only info guards; form acceptance needs `accept` and boolean
`confirm:true`. Unsupported capability, decline, cancel, timeout, or transport failure denies with
`access_denied`. Full uses policy satisfaction without server elicitation. Dry runs and block guards
never elicit. Lifecycle has no agent confirmation list, and no tool uses safety tokens. `plc_write`,
`network_write`, `hmi_write` and `vci_write` use guarded execution without server elicitation.
The removed startup switch is rejected by `RemovedCliOptions` with:

```text
--confirm-with-user was removed. Confirmation follows the access mode: read-write asks for every lifecycle call; use --access-mode full to run lifecycle tools without prompts.
```

### Read-only mode

Read-only mode exposes observation tools and explicit session selection (`SessionSelection`).
It never opens, creates, saves,
archives, or closes a project; never compiles;
and never performs project-data mutations. It operates only on a project that
is already open in the attached TIA Portal instance.

The read-only surface contains nine tools: eight observations and `bind_project` for explicit
session selection. Binding can switch the selected Portal/project without project mutation.

Content tools act only through the verified binding: on the bound project and, for `library_read`, on Portal-scope objects of the bound Portal ([ADR-0015](adr/0015-portal-scope-reads-under-binding-gate.md)). With no verified binding (a configured `--project` is grounded by status first) they fail closed with `binding_conflict`; call `bind_project` first.
Only `bind_project` and `open_project` accept a public `projectPath`; ordinary observation/read tools reject it as an unknown member and never use a path to open or switch projects.

## 3. Explicit MCP tool registration

Tool registration is explicit and mode-dependent. The host always registers:

- `ProjectReadTools`
- `ProjectBindingTools`
- `NetworkReadTools`
- `PlcReadTools`
- `CrossReferenceReadTools`
- `HmiReadTools`
- `VciReadTools`
- `LibraryReadTools`

The shared `McpToolRegistration.WithAccessModeTools` helper registers these in read-write and full:

- `ProjectEngineeringTools` (when the mode permits `Compile`)
- `NetworkWriteTools`, `PlcWriteTools`, `HmiWriteTools` and `VciWriteTools` (when the mode permits `ProjectMutation`)

`ProjectWriteTools` is registered when the mode permits `ProjectLifecycle` (read-write and full).

This prevents project mutation and lifecycle tools from appearing in MCP discovery when the server is
read-only. Decorated tool classes that are not explicitly registered are not
part of the active tool surface.

`Program.cs` and production-surface protocol tests use the same registration helper, and
`WriteGuardRegistration.ProductionCatalog()` builds the one guard catalog (lifecycle, Network,
PLC, HMI and VCI). The generic batch tools (`preview_write_batch`, `apply_write_batch`, `execute_read_batch`),
the `BatchTools` wrapper and every token path were removed; their operations moved to `plc_read`
and `plc_write`. The earlier registered-surface delegation and
preview-only live V21 evidence are recorded in the
[PR 2 acceptance report](superpowers/acceptance/reports/2026-09-01-pr2-registered-tool-delegation-live.md).

### Read-only tool surface

| Tool                    | Purpose                                                                                                                                                      |
| ----------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| `bind_project`          | Adopt or switch to an already-open project without opening, creating, saving or closing.                                                                     |
| `get_project_status`    | Get status and metadata for the bound project, or for the sole open project when none is bound. Never establishes a new binding.                             |
| `browse_project_tree`   | Return a canonical, paged v3 point-in-time snapshot on the bound project using typed `startSelector`, `depth`, and `pageSize`, or continue it with `cursor`. |
| `plc_read`              | Execute up to 50 validated PLC read operations (`get_block_content`, `get_type_content`, `list_tag_tables`) on the structured contract.                      |
| `read_cross_references` | Read the cross-references of one project-tree target (leaf object, member, or container sweep) on the structured contract.                                   |
| `network_read`          | Execute up to 50 validated network observation operations.                                                                                                   |
| `hmi_read`              | Execute up to 50 validated read-only WinCC Unified HMI operations on the structured contract.                                                                |
| `vci_read`              | Inspect standalone VCI workspaces, mappings and supported leaf formats.                                                                                      |
| `library_read`          | Execute up to 50 validated read-only library operations on global libraries of the bound Portal and the bound project's own library.                         |

`execute_read_batch` was retired; its four operations moved to `plc_read` (`get_block_content`,
`get_type_content`, `list_tag_tables`) and the standalone `read_cross_references`. See the
[PLC operations summary](SupportedOperations/PLC_OPERATIONS_SUMMARY.md).

`network_read` owns the network-read catalog:

- `read_hardware_config`
- `search_equipment_catalog`
- `list_network_objects`
- `inspect_network_object`

### Project enumeration completeness

The net48 worker owns one ordered `ProjectDeviceEnumerator`: direct `Project.Devices` first, followed by a depth-first walk of `Project.DeviceGroups`. `HardwareConfigReader` and the project-tree snapshot walker both consume it, preventing their definitions of a complete project from drifting. The public project tree deliberately flattens grouped devices into ordinary `Device` nodes.

PLC user block groups and system block groups are different Openness types. The project-tree walker therefore keeps separate recursive walkers and shares only block-node construction. `SystemBlockFolder` and `IsSystemBlock` encode system-hierarchy membership, not provenance. Hardware degradation uses `HardwareConfigInfo.Messages`; project-tree best-effort diagnostics are carried as envelope warnings. The same seam reads `HeaderAuthor`, `HeaderVersion`, `HeaderFamily`, and `HeaderName` through typed `PlcBlock` properties and omits only null, empty, or whitespace values. It does not use dynamic `GetAttribute` calls. These fields report project metadata and do not attest to vendor provenance. On request (`includeChangeState`), block and PLC data type nodes also carry typed change-state fields (`ModifiedDate`, `IsConsistent`, `IsKnowHowProtected`, and `InterfaceModifiedDate` on types). The option defaults to off and PLC write planning never sets it, because the extra reads slow every walk and enlarge a snapshot that is size-checked before pagination. Each field is read on its own; an `EngineeringException` omits only that key and is not recorded in `Skipped`, because a skipped node can block PLC writes with the state-unverifiable guard.

`HeaderVersion` follows the typed Openness value, not UI or SimaticML element presence: a non-blank typed value is emitted even when the TIA UI appears blank or an export has no `<HeaderVersion>` element. In the bounded V21 acceptance-project observation, an omitted SimaticML version was exposed as `0.1`, while clearing another version produced/exposed `0.0.0.0`. These concrete values are observations from that acceptance project, not universal Siemens guarantees. Accordingly, `details.HeaderVersion` means that Openness reported a typed value; it does not prove explicit UI or XML population. Consumers needing XML element-presence semantics should inspect an export.

### Project-tree v3 snapshot and continuation seam

The public v3 cutover uses one canonical response envelope and this exact phase boundary:

```text
cursor-free browse
    -> net48 typed/scoped walk + residual selector/depth filtering
    -> net10 strict decode + flatten
    -> bounded immutable snapshot store
    -> exact canonical page

cursor continuation
    -> authenticate process-local cursor
    -> cache lookup + query/range validation under lock
    -> exact canonical page (zero worker calls)
```

The net48 worker resolves the selector's Device before PLC discovery, walks that device scope, and applies the remaining subtree selector and depth filter to its materialized DTO tree. The host validates the typed payload and flattens it in deterministic pre-order, then stores the immutable flat snapshot before returning a complete-node page. Each initial request makes one tree-observation worker call; configured read-write startup may first make a `get_project_status` call to verify the project binding. A continuation never re-enters Siemens Openness: it authenticates the HMAC-protected cursor, retrieves the same snapshot under the store lock, validates query hash and range, and projects the next canonical page without worker IPC.

The store retains at most four snapshots, 4,000,000 canonical characters per snapshot, and 16,000,000 aggregate characters with a ten-minute sliding idle lifetime. Every public response, including failures and warnings, is capped at 60,000 canonical characters. Oversized diagnostics return a bounded `result_metadata_too_large` failure without echoing them. Cache expiry, eviction, or a cursor from a previous host process returns `snapshot_unavailable`. Malformed or unauthenticated current-process cursors return `invalid_cursor`, repeated query differences return `cursor_filter_mismatch`, and authenticated out-of-range offsets return `cursor_out_of_range`. Cached continuations validate the captured binding ID/revision and return `cursor_binding_mismatch` after a binding change, including a switch away and back. They still serve an immutable snapshot with zero worker calls.

A deeper direct-Openness selector resolver and depth-pruned traversal remains a measured follow-up, not shipped v3 behavior. It must not replace the current seam until live measurements show material benefit and the typed payload, deterministic ordering, selector ambiguity, warning, and pagination contracts remain unchanged.

### Additional read-write tools

| Tool            | Purpose                                                                                                                                             |
| --------------- | --------------------------------------------------------------------------------------------------------------------------------------------------- |
| `compile_check` | Compile a PLC or selected block and return compiler messages in read-write or full.                                                                 |
| `network_write` | Preview or apply an ordered dedicated-network write request.                                                                                        |
| `plc_write`     | Preview or apply up to 50 ordered PLC software writes (blocks, types, block groups, tag tables, tags, user constants) through the guarded pipeline. |
| `hmi_write`     | Preview or apply ordered Unified HMI tag and alarm writes.                                                                                          |
| `vci_write`     | Preview or apply ordered standalone VCI workspace, export, sync and mapping writes.                                                                 |
| `library_write` | Preview or apply up to 50 ordered global-library lifecycle, folder, master-copy and versioned PLC-type writes.                                      |

### Lifecycle tools in read-write and full

| Tool              | Purpose                                                     |
| ----------------- | ----------------------------------------------------------- |
| `open_project`    | Open and bind a project.                                    |
| `create_project`  | Create and bind a project.                                  |
| `save_project`    | Save the active project.                                    |
| `save_project_as` | Save a copy and rebind to the worker-reported project path. |
| `archive_project` | Archive the active project.                                 |
| `close_project`   | Close the active project and clear the binding.             |

## 4. Defense-in-depth access enforcement

All access-mode ceilings are enforced independently at three layers.

### 4.1 Tool discovery

Write tool classes are not registered in read-only mode, so MCP clients cannot
discover or invoke them through the normal protocol surface.

### 4.2 Host authorization

`OperationAccessPolicy` checks each worker operation before the child process is
started or a request is written. The shared `OperationPolicyCatalog` classifies
all known worker operations as observation, temporary export, session selection, compilation,
project lifecycle, or project mutation.

Read-only allows observation, temporary export, and session selection. Read-write and full both
add compilation, project mutation and lifecycle; full permits nothing more. `SafetyRead` was
retired with the token core, and `OnlineControl` is a reserved value with no operation. Unknown
operations are denied in every mode, including full.

### 4.3 Worker authorization

The host passes its resolved access mode to the worker process. The worker runs
`WorkerOperationAuthorization` before dispatching any request handler or
calling Siemens APIs.

Missing worker configuration defaults to read-only.
Explicit but malformed worker configuration fails closed to read-only, so an
argument-propagation defect cannot silently enable mutations.

In read-only mode the Siemens-facing `TiaPortalSession` also refuses automatic
confirmation dialogs. Read-write and full modes may accept Siemens confirmations where the
existing write workflow explicitly allows them.
These Siemens dialogs are independent of MCP user-confirmation elicitation.

## 5. Project attachment and binding

`ProjectSessionBinding` is a four-state host state machine: `unbound`,
`configured_unverified`, `verified`, or `invalidated`. `--project` and
`TIA_MCP_PROJECT_PATH` create only a configured assertion. A guarded write is
not ready until a worker response supplies the matching worker id, Portal PID,
project generation, and canonical path. Successful lifecycle operations bind
only to that complete worker identity, never to caller input alone.

`OpennessWorkerClient` owns binding transitions:

- open, create, and rebinding save-as bind to worker-reported ground truth;
- close clears the binding;
- explicit `bind_project` adopts an already-open project's verified identity in every mode;
- ordinary reads and writes do not implicitly bind an unbound session; content tools are
  gated on the verified binding and may also read Portal-scope global libraries of the bound Portal; they fail closed with `binding_conflict` when unbound (bind first);
- a configured path is promoted only after a matching status response;
- timeout, crash, worker restart, PID/path/generation drift, or a missing
  identity invalidates the binding and fails closed.

On the worker side, `TiaPortalTargetSelector` enumerates `(PID, ProjectPath)`
candidates before Attach. An exact requested path or a genuinely sole candidate
may be selected; ambiguity returns `target_ambiguous` and no process is attached.
The same exact-one rule selects a project inside the attached Portal, and Attach
is followed by a PID postcondition check. Every bound request carries
`ExpectedSessionIdentity`; the worker checks it both before refreshing live
handles and immediately before the operation body. In read-only mode it reuses
only the uniquely identified project discovered during attachment.

Only `open_project` and `create_project` open projects; no request implicitly opens one.
Default/null/explicit `action:"bind"` on `bind_project(projectPath?, forceRebind=false, portalProcessId?)`
selects an exact advertised open `.ap21`/`.ap21_1` standalone or typed `.amc21`/`.amc21_1` local
owner. An explicit Portal PID must match that engineering owner; `.als21`/`.als21_1` files and
inventory directories are never adoption/status/startup identities. `--project` and
`TIA_MCP_PROJECT_PATH` remain already-open assertions, also for `.amc21`/`.amc21_1`; they never call an
opener.
Without a path an unbound session lists Portals, adopts the sole open project, or reports typed
`target_not_found`/`target_ambiguous`. Verified same-path/no-path calls reverify through Observe
`get_project_status`; binding result status has `metadata:null`. A different configured or last-bound
path requires force. Selection and adoption run under one serialized binding gate.

During switching, pre-detach `target_not_found`, `target_ambiguous`, and wire `guard_blocked`
preserve the previous verified binding. The host maps headless `guard_blocked` to rejected
`binding_conflict`; this refusal follows one worker selection round trip. Other failures invalidate
the binding. Failed outcomes show binding state after the call and transition `none`; binding and
previous binding are never null (an unbound session has state `unbound`). Candidate lists come
only from a listing performed in that call.

Switching detaches without closing/saving the previous UI project. A modified headless project
with this worker as its only Openness client blocks detach to avoid loss. Worker ownership does
not survive detach; a reattached project is treated as UI-owned. Reattachment may show TIA's
Openness access dialog, requiring a human answer. This is separate from lifecycle elicitation.

Explicit `list_portals` uses fresh discovery without attachment or sole-project adoption. Five
Project Server actions (`list_server_connections`, `list_server_groups`, `list_server_projects`,
`list_local_sessions`, `get_lock_state`) use serialized `InspectPortalAsync` and persistent
Portal-only attachment, without project rescan/adoption or temporary detach. Exact raw selectors
reject cross-action keys before dispatch. An existing attachment refuses foreign PID; a verified
foreign-PID assertion is local/NotSent `binding_conflict`, preserving binding/cursors. Healthy
server/selector failure preserves ownership/context; genuine identity or transport loss retains
normal invalidation. No inventory replay, lifecycle elicitation or write audit is added.

Typed worker payloads pass the shared required-member reader and identity/coherence validation.
Conditional `ProjectBindingResult.Inspection` lives inside the budgeted value; default bind omits
it. Actual attachment PID comes from worker evidence, not configured/last-bound state. Inspection
has `transition:"none"`, `project:null`, five explicit nullable result slots and unchanged healthy
before/after binding. Sessions are scoped to `currentMachineCurrentUser`; lock reads recheck a
locked flag after owner retrieval but remain non-atomic. Endpoint history resets after actual
attachment/configuration changes. Existing whole-value 60,000/document 180,000 budgets apply;
omission guidance uses applicable exact inventory selectors. See the
[Multiuser reference](SupportedOperations/MULTIUSER_OPERATIONS_SUMMARY.md).

### Internal active project context

`TiaPortalSession` stores one `ActiveProjectContext`. Its `ProjectBase` engineering root is
derived from a typed lifecycle owner, so the root and owner cannot disagree. A
`StandaloneProjectOwner` retains a concrete `Project`; `LocalSessionOwner` retains
a `LocalSession` and its `MultiuserProject`, with no save, close, discard, or commit methods.
Production local selection resolves that typed owner and requires its absolute `.amc21` or
`.amc21_1` engineering path. Basic status/open verification use the local context. Content reads, PLC and
Network writes and compilation run through the worker's `WithEngineeringRoot` against the common
`ProjectBase` root of either owner; content services take `ProjectBase`. `save_project` dispatches
to `Project.Save()` or, for a local owner, `LocalSession.Save()`, re-checking the expected session
identity immediately before either call; a local save never checks in to the Project Server.
Host and worker capability checks share `ProjectCapabilityCatalog.OperationFor`, the single
worker-method to capability map, and reject standalone-only lifecycle operations and the internal
qualification probes on local sessions with `unsupported_capability`, including previews, before
mutation dispatch.

The session remains the authority for worker ID, Portal PID, generation, and live path; the
context stores no duplicate wire identity. Rewrapping the same engineering handle preserves
generation. A different handle at the same path or an accepted SaveAs path change advances it.
An unreadable or blank live path clears the context and ownership without selecting another
project. Adoption and reattachment confer no worker-open ownership. Explicit open/create
routes obtain worker-owned handles; a verified exact ALS open additionally records nullable
`sessionContainerPath` provenance. Cold adoption leaves that path null; no reverse ALS or
server-inventory join is invented. Same-owner descriptive refresh preserves generation and
binding revision. A clean standalone worker-owned source may close before replacement;
a local worker-owned source blocks a different open even when clean. Disconnect/dispose remove event
handlers and release the Portal without calling project or local-session lifecycle methods.

Local `ProjectStatusInfo.context` is conditional and omitted for standalone/closed status.
It includes copied capability descriptions, engineering identity, opener provenance and
ownership; local `metadata` remains null. `sessionMode` remains `unknown`, `remoteIdentity`
null and active connection observation `unknown` without a supported owner/endpoint join.
Explicit endpoint inventory has separate attachment/endpoint-scoped history; refresh timestamps
do not create identity churn or prove an active-session reconnection. Capability descriptions
grant no permission. Strict required-member/coherence decoding precedes existing 60,000-value
and 180,000-document budgets. Current counts are 9/21/21 (read-only/read-write/full).
PR4's [scoped live report](superpowers/acceptance/reports/2026-10-08-multiuser-pr4-live-verification.md)
retains both failed noninteractive offline opens, UI-assisted success, restoration and
unexecuted rows. Content/session/markings/mutations remain undelivered; see the
[Multiuser boundary](SupportedOperations/MULTIUSER_OPERATIONS_SUMMARY.md).

## 6. Worker transport and execution

`PersistentWorkerTransport` owns one child process and serializes requests with
a `SemaphoreSlim`. Each call writes one JSON line and reads one JSON response
line. A timeout, crash, broken pipe, null response, or protocol desynchronization
terminates the worker; the next request starts a fresh process.

Before the first engineering request reaches a newly started worker, the host
sends a `hello` request and requires an exact protocol version and capability
set. A missing or incompatible handshake terminates that worker and returns
`protocol_error`; the original engineering request is never forwarded to it.

`TiaMcpServer.Contracts/Json/WorkerJson.cs` is the single definition of the wire
format, used by the worker, `PersistentWorkerTransport`, and the FakeWorker.
`WorkerJson.Envelope` reads `WorkerRequest` and `WorkerResponse` (camelCase,
case-insensitive) and writes responses with null members omitted;
`WorkerJson.Request` writes requests with every member, null or not.
`WorkerJson.SerializePayload` renders the `payload` document with `ExplicitNullPayload`,
writing null members except those explicitly declared conditional with
`[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]`. This applies to
object roots and collection elements alike (see [the JSON contract roadmap](roadmap/json-contract.md)).

Before the permissive envelope decode, `PersistentWorkerTransport` calls
`NetworkPayloadContract.ValidateEnvelopeOutcome` on raw `configureNetworkDeviceOutcome` JSON.
The conditional root name must have exact casing and appear at most once; a non-null value goes
through the required-member worker-payload reader. Missing, unknown, wrongly cased, duplicate or
malformed outcome members fail `protocol_error` without publishing the rejected evidence, before
legacy normalization can fill or discard them. An absent or explicit-null outcome is allowed and
leaves applied state unknown. Request/subset equality is checked later during typed projection.

`OpennessWorkerClient` is the typed host facade. It constructs `WorkerRequest`
objects, performs host authorization, invokes the transport, normalizes failure
categories, caps warning output, and applies project-binding transitions.
Both host and worker authorize operations through `OperationPolicyCatalog`;
worker requests carry no confirmation flag. Lifecycle confirmation stays in
the host's guarded pipeline before dispatch.

The worker dispatch loop maps every method name to a focused Siemens operation.
`Program.Execute` delegates exception mapping to `WorkerExecution` and retains response stamping. The actual
Openness implementations live under `TiaMcpServer.OpennessWorker/Openness/`.

`NonRecoverableException` reaching `Execute` maps to `portal_lost` across worker
domains. An escaping `EngineeringException` also maps to `portal_lost` when the
session observed unexpected disposal of a current Portal attachment during that
execution. This uses cached event evidence, without native liveness calls or
message matching. Deliberate detach, stale callbacks and earlier disposal do not
qualify. For a mutation worker method (`ProjectMutation` in `OperationPolicyCatalog`, passed to
`WorkerExecution.Execute` as `mutates`), an `EngineeringTargetInvocationException` that reaches the
shared `WorkerExecution` classifier maps to `engineering_rejected`; the flag spans the entire method, including connection, identity and target checks before a native write. It does not prove a setter or create was reached. Any other engineering error, and a target-invocation error from a read
method, remains `worker_operation_failed`. VCI's read-only exact-root check before `create_workspace`
deliberately calls `Classify` with `mutates:false`, so even a target-invocation exception there
remains `worker_operation_failed` with engineering evidence despite the outer mutation method. Both carry `WorkerResponse.EngineeringError`
(`EngineeringErrorInfo`: type, message bounded at 4,000 characters, inner chain bounded at eight).
`WorkerExecution.Classify` and `Describe` are shared by this catch, Network configure wrap sites,
`HmiWriteRun.Failure`, `VciFailureLog` and the block import coordinator's target-invocation failure. HMI wraps preserve both `EngineeringError` and the separate
`HmiWriteOutcome` carrier through `WorkerOperationException`, `WorkerResponse` and `WorkerCallResult`.
An HMI `WorkerOperationException` can carry a partial outcome without an engineering error; its
original category is preserved, including a refusal raised after earlier setters completed.
Configure stops at the first rejection and carries `ConfigureNetworkDeviceOutcome` through
`WorkerOperationException`, `WorkerResponse` and `WorkerCallResult`; the host projects its typed
`appliedSettings` onto the failed item. A wrapped failure with `EngineeringError`, `HmiWriteOutcome`
or `LibraryWriteOutcome` also passes the current-execution disposal check. A wrapped failure with
`VciWriteOutcome` or `BlockImportOutcome` passes that check while it carries a category other than
`portal_lost`.
`portal_lost` takes precedence, carries no engineering error and preserves any available configure,
block import, HMI, VCI or library outcome. An already classified VCI Portal-loss wrapper preserves
its `lastAttempted` context.
Direct fatal loss after a partial configure
has not been exercised live.
Broad Network recovery, XML-bundle export, cached HMI liveness and
Multiuser inventory catches exclude it through `OpennessExceptions.IsRecoverable`;
Multiuser final identity checks preserve an original fatal body exception. The
host invalidates verified binding evidence and cursors on this category and
requires explicit recovery without replay. Strict HMI discovery preserves the
original engineering exception; lenient inventory diagnostics remain unchanged.
The HMI locator evicts entries on a different managed engineering-root handle
without calling native equality on its previous proxy. This is conservative cache
ownership, not a project identity check; native binding/owner checks are unchanged.
Existing narrower property-read
policies, typed post-mutation failures, cleanup warnings and completed-operation
diagnostic stamping retain their contracts. VCI's writer keeps its outcome-bearing
mapping; VCI read/plan use the shared boundary. See the
[B-16/Q3 live verification report](superpowers/acceptance/reports/2026-10-20-b16-q3-worker-portal-loss-live-verification.md)
for offline qualification and scoped Network, PLC, VCI and local-session read
evidence. The HMI discovery and stale-project cache fixes have offline regressions
and a scoped installed-candidate read retest: loss, immediate cursor invalidation
and recovery without restarting the worker passed on one disposable standalone
fixture. The maintainer accepted B-16/Q3 live testing as finished within this
documented scope on 2026-10-20. Broader native fault locations and write
interruptions remain untested limits of that acceptance.

Temporary exports such as `get_block_content` use isolated temporary
directories and remove them in `finally` blocks.

## 7. Batch and network execution

`PlcOperationCatalog` owns the PLC read operations and the 17 public `plc_write` operations,
sharing one `PlcOperationRequest` between read and write. `PlcWorkerInvoker` handles the resolved
execution requests; a public patch is normalized to `update_block_logic` before reaching it.
`NetworkOperationCatalog` and `NetworkWorkerInvoker` own the nine dedicated network
operations, including the Phase 4 subnet lifecycle operations (`create_subnet`,
`update_subnet`, `delete_subnet`). Each domain validates against its own request type and
catalog before a worker invocation; a new worker method belongs to its owning domain catalog.
`BatchOperationCatalog` and `BatchWorkerInvoker` were removed with the generic batch tools.

`OperationBatches` provides request-agnostic shared execution and payload-budget infrastructure.
`Tools/BatchReadTool.RunAsync<TItem>` owns the common PLC, Network, HMI and VCI read flow:
catalog validation, effective-mode access checks, verified binding, independent item execution,
response budgeting and canonical delivery. Domain adapters retain their catalogs, invocation and
typed projection callbacks, cursor handling and retry guidance. Network keeps its cached pagination
executor; HMI captures the binding for cursor projection after each worker call returns.

Both catalogs enforce a maximum of 50 operations and reject unknown operations, missing
required fields, inapplicable fields, and invalid bounds before worker invocation.

Read batches execute items independently. One failed read does not prevent the
remaining items from running.

Read batches check caller cancellation before each item. An in-flight worker call is not cancelled, and the worker timeout bounds it. A cancelled call returns no batch document.

Write batches execute sequentially and stop on the first failure. Already
completed writes are not rolled back.

`network_write(operations, dryRun=false)` and `plc_write(operations, dryRun=false)` are guarded
single-call writes. Explicit `dryRun:true` previews effects/guards; omitting `dryRun` executes. No
server elicitation occurs in read-write/full or previews. Planning, sequential re-planning,
mutation, verification, composition and audit retain one pinned verified binding to the exact
already-open project. They stop on the first failure, with no rollback or replay. See §8 for the
PLC domain.

`compile_check` is absent from read-only tool discovery. The underlying access
policy also rejects internal compile requests in read-only mode before they are
sent to the worker.

## 7a. The opt-in canonical JSON seam and the Network Phase 2/3 structured contract

`network_read` and `network_write` were the first tools to opt into a reusable canonical-JSON
gate; `browse_project_tree` (project-tree v3, §3), `get_project_status`, `compile_check`, and all six
lifecycle tools use it too, as do `plc_read`, `read_cross_references` and `plc_write`. Every
registered tool is now structured; the three batch tools were removed rather than migrated. The
[JSON contract roadmap](roadmap/json-contract.md) records the target envelope and the migration order.

- `TiaMcpServer/Json/CanonicalJson.cs` provides strict typed parsing (rejects duplicate
  properties, unmapped members, and case-mismatched names) and a repository-defined canonical
  serialization (recursive ordinal property ordering, preserved array order, explicit nulls,
  compact UTF-8). It is _not_ an RFC 8785 claim — see the plan's Global Constraints.
- Both the canonical serializer and its final `Utf8JsonWriter` use
  `JavaScriptEncoder.UnsafeRelaxedJsonEscaping`. XML/SCL punctuation such as `<`, `>`, `&`,
  `'` and `+`, and ordinary BMP text such as `äŁ漢`, are literal; quotes use `\"` rather
  than `\u0022`. Required JSON escaping remains for backslashes and control characters;
  non-BMP characters, U+2028/U+2029 and .NET's block-listed characters remain escaped.
  This changes spelling, not decoded values, property ordering, explicit nulls or public
  contract versions. See Microsoft's [character-encoding guidance](https://learn.microsoft.com/en-us/dotnet/standard/serialization/system-text-json/character-encoding#serialize-all-characters).
  Treat this output as UTF-8 JSON or decoded data; it is unsuitable for direct embedding in
  HTML or a script element.
- Budget measurements still count canonical string characters against effective
  `MaxItemChars`/`MaxDocumentChars` (defaults 60,000/180,000), with startup overrides and
  domain-specific fixed limits unchanged. Reduced escaping can admit previously omitted
  values or refused identities. The same helper serves host normalization and audit fields;
  worker IPC (`WorkerJson`) and Openness import/export encoding are unchanged. Audit
  `responseHash` still hashes the UTF-8 bytes of exact delivered `responseText`, so hashes
  change when its spelling changes; existing audit records stay valid. PLC `contentHash`
  continues to hash exported content and is unaffected by response escaping.
- The same file provides the worker-payload reader, `DeserializeWorkerPayload<T>` and
  `NormalizeWorkerPayload<T>` (the latter returns the value, its canonical text and element, and
  runs an optional semantic validator). It applies the strict rules above plus
  `RespectNullableAnnotations` and a rule that every settable member is required, except a member
  declared `[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]`. A rejected payload
  throws `JsonException`, which the decoders turn into `protocol_error`. Required-member checks
  also apply inside nested objects and collection elements. Nullable annotation enforcement does
  not check collection elements, dictionary values or generic arguments, so the typed validators
  keep their null-element checks alongside their semantic rules.
- A member the worker legitimately omits is conditional, marked `WhenWritingNull` and described
  in `ConditionalMemberRegisterTests`. This includes optional I/O/pagination and Network connection
  evidence, and the carried partial `ConfigureNetworkDeviceOutcome` and `HmiWriteOutcome`;
  the register is the authority.
- `TiaMcpServer/Tools/StructuredToolResult.cs` renders one canonical JSON document and returns it
  as both the `content` text block and a detached `structuredContent` `JsonElement`, from a single
  `CanonicalJson.Serialize` call, so the two representations cannot drift apart.
  SDK/client serialization of `structuredContent` or the outer JSON-RPC envelope is a separate
  boundary and can escape characters again. The encoder controls canonical text, not every
  transport byte or the client's model-facing representation; token and latency effects require
  measurement in the actual client.
- `TiaMcpServer/OperationBatches/OperationBatchReadResponse.cs` defines the shared read envelope
  and tool-level error record. Rejections carry `batch:null` and MCP `isError:true`; a batch that
  ran carries `error:null` and `isError:false`, even when individual items failed or were omitted.
  The shared runner uses the same response composer for exact budget measurement and delivery.
- `TiaMcpServer/OperationBatches/StructuredOperationBatch*.cs` provides the shared
  item/failure/omission/count/truncation batch model and a read/write execution engine whose
  stop decision covers `protocol_error` alongside ordinary worker failures.
  `StructuredOperationFailure.blockImportOutcome` is a conditional member on every structured
  tool's failure schema; it appears only on a failed `update_block_logic` content-import item.
- `StructuredOperationFailure.engineeringError` is a conditional member on every structured tool's
  failure schema. The worker supplies it on `WorkerResponse`; the host copies it into an item failure
  in `WriteRun.RunItemAsync`, the one shared projection, only for a failed call that carries it, so
  host-side rejections never have one. The worker exception mapping and PLC/Network/HMI/VCI write seams
  describe which paths produce it.
- `HmiWritePayloadContract` validates a carried `HmiWriteOutcome` and places it in a failed item's
  typed `result`, including non-engineering categorized failures. This is separate from the
  conditional `failure.engineeringError`; an outcome without that error still describes possible
  mutation. Missing outcome evidence is not an empty applied-properties list.
- `VciWritePayloadContract` validates success and carried failure outcomes with their bounded typed
  leaf-failure lists. Rejected evidence becomes `protocol_error` and is never echoed. VCI outcome
  evidence remains separate from conditional `failure.engineeringError` and can survive `portal_lost`.
- Network, PLC and VCI reads use version `1.0`. HMI reads use `1.1`. PLC writes use `3.1`.
  Network, HMI and VCI writes use `3.0`, with warnings arrays and explicit nulls.
  `CanonicalWriteSafety`, token preview DTOs, `WriteSafetyService`, `WriteSafetyTooling`,
  `SafetyRead` and the legacy write audit are retired.

Any future tool that wants a single-layer structured JSON contract reuses this same seam rather
than inventing a parallel one. `TiaMcpServer.Tests/Tools/ToolOutputContractConformanceTests.cs`
enforces that through the MCP protocol: every registered tool either advertises an output schema
and passes a success probe and a rejection probe (one canonical document in both representations,
no JSON inside strings, the expected `isError`), or is listed in its legacy register with the
reason it has not migrated.

### Standalone status and compilation

`StandalonePayloadContract` declares one strict worker root per operation: `ProjectStatusResultInfo` for direct `get_project_status` and `CompileCheckReport` for `compile_check`. The dedicated status root preserves the worker's `success`, `operation`, `projectPath`, and `project` fields while writing explicit nulls. Lifecycle and basic/probe status routes use the separate `ProjectLifecycleResultInfo` root, now also writing explicit nulls. Removing the compile root's legacy marker does not change its nested serialization inside the null-omitting `WorkerResponse.BlockImportOutcome` envelope.

`GetProjectStatusResponse` and `CompileCheckResponse` use envelope version `1.0` with `tool`, `contractVersion`, `success`, `error`, `warnings`, and a typed `StandaloneToolOutcome<T>` result (`status`, `value`, `failure`, `omission`). Status projects the full `ProjectStatusInfo`; compilation retains diagnostics even when compilation fails. Known successful/warning states with no errors pass; unknown or unavailable states do not. Compiler totals are checked against PLC totals without equating bounded message lists with exhaustive diagnostics.

`StructuredStandaloneResult` measures canonical values at 60,000 characters and the complete response at 180,000, using shared structured-budget constants and omission records. It omits whole values and warning entries, records retry guidance, and sends the final canonical text through `StructuredToolResult.CreateCanonical` for identical text/structured delivery. Strict decoding runs before any omission. Top-level `error` is present only on rejection and agrees exactly with MCP `isError`; attempted failures use `result.failure` or report diagnostics. Host-only `WorkerCallResult.IsPostOperationFailure` distinguishes a successful worker operation subsequently rejected by host identity validation from a pre-operation binding rejection.

Compile authorization precedes the existing verified-binding gate and pinned lease; the standalone
migration leaves compiler inputs and session transitions unchanged. See the [project operations reference](SupportedOperations/PROJECT_OPERATIONS_SUMMARY.md#standalone-status-and-compilation-contract)
for the public migration contract.

PR4 local `get_project_status` returns basic `isOpen`/engineering `path`/nullable `isModified`
with typed conditional context and `metadata:null`; standalone extended metadata stays unchanged.
Local compilation rejects `unsupported_capability` rather than projecting a standalone owner.

### Guarded lifecycle contract

`TiaMcpServer/ProjectLifecycle/` supplies a single-operation adapter to `WriteExecution`. Public
lifecycle requests remain dedicated tools, without caller-supplied batch items or operation IDs.
`LifecyclePayloadContract` reads lifecycle/basic-status worker results through the required-member
reader and rejects incorrect operations, identities, or incomplete evidence as `protocol_error`.
`ProjectLifecycleResultInfo` writes explicit nulls; worker and FakeWorker producers share that
policy. Verification reads basic status only, including no-project status after close.
`get_basic_project_status` remains an internal read-write/full lifecycle observation. Binding uses
Observe `get_project_status`, which also works in read-only. Observing no project
after close does not require an expected identity; a supplied expected identity is still checked.
This does not weaken ordinary project-write binding or make a status read reopen a project.

Full-mode apply admits and dispatches without a descriptive plan. Admission retains early
destination and archive checks, the source-preservation probe for cross-destination open, and the
strict dirty-state probe for archive or close without save. The worker keeps the adjacent checks
before mutation. Open, create and save-as validate the result against the request before publishing
the new verified binding. Preview and actual read-write calls still describe consequences, and
read-write repeats the comparison after the client accepts. See
[ADR-0027](adr/0027-direct-project-lifecycle-apply.md).

Existing file-only ALS inputs route to typed `LocalSessions.Open`; opening verification grounds
the returned AMC owner, exact attached Portal and generation before acquiring ownership.
Known same-ALS reuse requires the continuously verified owner/provenance and performs no second
opener. `local_session_requires_terminal_operation` blocks a different open from a worker-owned
local source; `local_session_source_preservation_unproved` blocks unproved borrowed-source or
duplicate-destination preservation. Force never overrides these guards. A retained empty Portal
can recover from invalidation without adopting/opening during preview; post-open evidence still
must match that exact Portal. Uncertain mutation/payload failure retains attempted evidence.

`LifecycleWriteResponse` advertises version `2.0` with the shared envelope plus `phase`, `guards`,
`effects`, typed `result`, and typed `verification`. The single outcomes reuse
`StandaloneToolOutcome<T>` (`status`, `value`, `failure`, `omission`); `result.value` is
`ProjectLifecycleResultInfo` and `verification.value` is basic `ProjectStatusInfo`, as objects
rather than escaped JSON. A preview/rejection/mutation failure has no verification outcome.
`effects` is null for full-mode apply and its admission refusals. Descriptive planning can return a
typed `LifecycleEffects` object with resolved source/destination and saving, closing, rebinding,
existing-target, and archive consequences. Rejections carry top-level
`error` and `isError:true`; attempted mutation/verification failures preserve their typed outcomes,
set `success:false`, and retain `error:null` / `isError:false`. Failed verification cannot erase
evidence of a successful mutation. Inspect current state before any retry after an unknown outcome.

Lifecycle values use the shared 60,000-character whole-value limit and the complete document is
capped at 180,000 canonical characters. Outcome omission is distinct from operation failure:
successful execution/verification may retain `success:true` while an oversized value is omitted.
Strict decoding precedes budgeting; omitted evidence directs the caller to read current status or
inspect persisted artifacts, never to replay the lifecycle mutation.
The document budget also covers effects and guard metadata. Oversized source-status/effects evidence
is omitted whole with a warning; oversized guard messages carry an explicit omission marker while
retaining ID, severity, operation ID, acknowledgement, phase, and verdict. The catalog's consequence
description survives alongside the omission marker. Whole warnings may be removed with a
count notice. This applies to previews and blocked calls as well as applied writes, without cutting
JSON or silently substituting a shortened path for complete identity evidence.
Last-resort failure-prose shortening is disclosed and preserves the failure category and
rejection-versus-attempted-failure classification.

The six tools left the output-conformance legacy register, which is now empty. Public
`confirm` and the token argument are removed from every schema, while worker-internal confirmation fences
remain. The [lifecycle reference](SupportedOperations/PROJECT_OPERATIONS_SUMMARY.md#lifecycle-operations)
describes guards and client migration. Network and PLC token retirement are implemented; package
release remains a later gate.

### HMI reads (`hmi_read`)

`hmi_read` is registered in every mode through `HmiReadTools`. It builds on the
structured seam (`StructuredToolResult`/`StructuredOperationBatch`): `HmiOperationCatalog` (pure, Siemens-free) whitelists the 20
operations, validates the batch (1-50 items, unique `operationId`, per-operation field lists, paging
`limit` 1-2000 default 100) and owns the single public-operation to worker-method map. Worker methods
are `hmi_<operation>` because `OperationPolicyCatalog` is one flat namespace and PLC already owns
`list_tag_tables`, `create_tag` and others; parameters travel in the nested `WorkerRequest.HmiQuery`.
The method names live in `TiaMcpServer.Contracts/Hmi` (`HmiReadMethods.All`/`HmiWriteMethods.All`) and feed `OperationPolicyCatalog`,
`ProjectCapabilityCatalog` and the worker dispatch switch; `HmiOperationCatalog.WorkerMethod` stays the
public-to-worker map, and tests pin the two against each other.
`HmiPayloadContract` declares one typed CLR result per operation (decoded through the worker-payload
reader, `protocol_error` otherwise), and `HmiWorkerInvoker` runs items independently.

The worker side lives in `TiaMcpServer.OpennessWorker/Openness/Hmi/`: `HmiSoftwareLocator` finds the
Unified `HmiSoftware` (Classic `Siemens.Engineering.Hmi.HmiTarget` is recognised by type name and fails
`target_kind_unsupported`, so the worker never references `Siemens.Engineering.WinCC.dll`), per-domain
readers produce the `TiaMcpServer.Contracts/Hmi` DTOs, and `HmiPager` applies the stable order
(case-insensitive ordinal, case-sensitive tie-break). Every result carries `isComplete` and `messages`;
an unreadable property becomes null plus a message, an unreadable composition fails the item. `validate`
pages over scanned objects. Properties known to be dangerous or sensitive are never read
(`HmiTag.ConfirmationType`; connection driver properties with a credential-like name, whose values are
never read; matching `InitialAddress` keys are dropped and the raw address is withheld).

Paged operations continue through an opt-in snapshot cursor. Openness objects cannot leave the worker,
so the snapshot lives there: `HmiSnapshotStore` holds the name-ordered objects of a scan that has more
rows than its page (whether or not the caller uses a cursor), at most four snapshots, least recently used
evicted first, each dropped after ten idle minutes. A continuation pages the held objects and reads only
its own rows live; no device walk or composition enumeration runs. Invalidation is lazy: there is no
clear on bind or detach, and `Take` fails `snapshot_unavailable` for an unknown id and
`cursor_snapshot_mismatch` when the entry's project is not `object.Equals` to the current
`ProjectBase` or the operation differs. A worker restart loses the store. The worker returns
`page.snapshotId` only to the host; `HmiPayloadContract` removes it and, while more rows exist, seals
`{snapshotId, operation, queryHash, offset, hostBinding}` into `page.nextCursor` with `HmiPageCursorCodec`,
which, like the project-tree and hardware-page codecs, seals and opens through the shared `Seal`/`Open`
on the process-scoped `AuthenticatedCursorProtector`.
`HmiWorkerInvoker` checks the cursor before any worker call (`invalid_cursor`,
`cursor_filter_mismatch`, `cursor_binding_mismatch`). Unlike the project-tree store, the continuation
still makes one worker call, because rows are read live.

Compile-time types come from a third generated stub, `ref/Siemens.Engineering.WinCCUnified.dll`, built
from `reference-stubs/Siemens.Engineering.WinCCUnified/` and verified with the other two by
`scripts/verify-reference-stubs.ps1` (one shared source hash). Operation reference:
[HMI operations summary](SupportedOperations/HMI_OPERATIONS_SUMMARY.md).

### HMI writes (`hmi_write`)

`HmiWriteTools` registers nine typed create/update/delete operations for Unified tag tables, tags
and discrete/analog alarms in writable modes. `HmiWriteCatalog` validates operation fields.
`HmiWriteDomain` uses `WriteExecution` under the pinned binding lease. On explicit dry run,
`HmiWritePlanner` builds one initial public-read evidence set per HMI and `HmiWorkingState`
simulates caller-order effects. The preview cap allows up to 200 cross-reference queries for
pre-existing removed tags. Preview alone uses the `hmi_state_unverifiable` block guard and the
`hmi_deletes_table_contents` and `hmi_deletes_referenced_tag` informational guards.

Apply forwards the original HMI selector and normalized write fields. Each worker item resolves the
unique current Unified HMI, the existing target for update/delete, or the required group for table
creation. Later items see changes made by earlier ones. Portal decides collision, placement and
reference acceptance. The catalog requires `plcTag` with `connection` and `plcTag` or `dataType`
on tag creation. Portal can accept a dangling reference, which a separate Validate call can
diagnose. Apply returns `effects:[]` and omits the preview guards. It runs without server elicitation
and stops at the first refusal or failure, leaving the preceding changes in place. The shared
partial-write guard can describe changes that may have landed. See
[ADR-0025](adr/0025-direct-hmi-apply-with-execution-evidence.md).

The worker supplies internal execution evidence independently of the public outcome. It records
the resolved device/software owner, object kind and applicable alarm kind, observed target names,
and monotonic `none`/`possible` mutation state. It marks `possible` immediately before the first
native mutator and retains that state through cleanup. A table delete probes current membership only
for earlier successful tag identities from the same call. The host validates this evidence and
uses `TrustedWriteVerifier` with `HmiVerificationPolicy`. Completed items are `trusted` or
`superseded`. Observed old and new names support rename supersession, and captured tag members
support table-delete supersession. The attempted name stands in when a successful create or rename
leaves its resulting name unreadable. Confirmed no-mutation refusals cannot supersede. Missing or
unreliable evidence after possible dispatch leaves mutation possible. Failed or skipped items have
no verification entry. Verification adds no post-write public reads, native read-back or Validate.

Typed worker outcomes retain completed `appliedProperties`, the failed property and
identity-checked create-cleanup status. A setter can mutate before throwing, so the failed property
may be absent from `appliedProperties`; an empty list does not prove no mutation. Failed cleanup
can leave an object. Native engineering rejections carry `failure.engineeringError`; categorized
worker refusals can also carry an outcome, including cleanup after a create. Callers must inspect
affected objects with `hmi_read`, run `validate`, and compile the HMI in the Portal UI after writes.
Direct case-only tag rename exposes Siemens' setter failure; there is no hidden temporary rename.

Worker requests use `WorkerRequest.HmiWrite`. The host requires `hmi-write-execution-evidence-v1`
at worker handshake before any write can reach a worker. The nine `hmi_*` mutation methods are ProjectMutation
operations and map to `hmi_write` through `ProjectCapabilityCatalog.OperationFor`; reads map to
`hmi_read`. Every handler uses `WithEngineeringRoot`, supporting standalone and local-session
`ProjectBase` roots. Connection creation, compile, save, server refresh and check-in are separate
actions. Mutation dispatch invalidates the resolved HMI's read snapshots. Tag rows include
`displayName`/`plcName`; alarm rows include kind-specific `triggerBitAddress`/`triggerAddress`.
The read contract is `1.1` and the write contract is `3.0`. Both use explicit nulls, shared
canonical serialization, typed payload decoding and budgets. Writes record exact delivery in
audit v2. After execution begins, failures keep item state in an `applied` response with root
`error:null` and MCP `isError:false`.

The [2026-10-30 scoped report](superpowers/acceptance/reports/2026-10-30-hmi-write-native-rejections-live-verification.md)
covers the HMI write 2.0 candidates. It separates the 35 functional cases on installed
`4.2.0-local.112.g96a28b7` from the focused R1
partial-failure/supersedence check and manual UI, L5 and timing qualification on
`4.2.0-local.113.g31d1a44`. Offline qualification passed
7,644 default tests and 95.05% linked host/contracts line coverage. The maintainer accepted the
manual compile queue as complete with six recorded R3 waivers: P10, P12-discrete, L1, L2 and L5
compiled clean; L4 produced the expected two tag-reference errors and zero warnings. L5 local-session
create/read/Validate/cleanup restored the complete inventory of seven tables, 72 tags and 78 alarms.
No save or check-in was performed; `isModified` changed from `false` to `true`. The maintainer
subsequently reported manual cleanup and the correct standalone project open. The timing archive
and final restoration/hash checks passed. The recorded R1/R2/R3 qualification is complete with
these waivers; it does not establish broader native fault or cleanup-failure coverage.

`HmiSoftwareLocator` retains entries keyed by engineering root and explicit HMI name, but every
locator call, including a cache hit, freshly resolves current project membership and selector
uniqueness through strict discovery after its cached-name/device liveness check. Owner-change
clearing occurs on the next locator use; an omitted selector does not refill a keyed entry.
Retention does not skip traversal. The maintainer chose to retain the
cache and leave O1 open. [Acceptance](superpowers/acceptance/reports/2026-10-14-hmi-write-live-acceptance.md)
records both-mode functional verification and separate archival-baseline timing/memory observations;
matched write baselines and the strict repeated owner-transition gate remain unqualified, with the
single-trace memory-return condition not met. No traversal-saving performance claim follows.

### VCI reads and writes

`VciReadCatalog` and `VciWriteCatalog` validate separate strict per-operation fields. Reads use
contract `1.0` and writes use `3.0`, with canonical delivery, typed worker payload decoding and effective
response budgets. The worker's `VciScopeResolver` expands Device-rooted PLC and Unified HMI selectors to
leaves; it resolves HMI mapping paths through Device, `HmiSoftware` and `ScriptModule` ownership.
Live Openness identities use `object.Equals`; ambiguous or unreadable owners never become guessed
selectors. The public VCI capability is standalone-only: reads and `vci_plan` enter through
`WithEngineeringRoot`, while all six writes use `WithActiveContext` for Portal access during import.

Apply skips descriptive planning and returns `effects:[]`. The worker resolves the current workspace,
leaf scope and mappings for each item in caller order. A later item can use a workspace or mapping
created earlier in the call. A preparation or mutation failure enters the ordered result and stops
later items. The shared pipeline keeps the applied prefix and records audit v2 under the pinned
binding. After pinning and before any plan or mutation, the host checks every create root against the
bound project's folder. Admission before binding reserves the actual response shape.

Preview checks its guard and effect reserve under the lease before `VciWritePlanner` sends Observe
`vci_plan` for the first item per case-insensitive workspace. Later same-workspace items rely on that
inventory, retain any operation info guards and appear in a dependency warning. Planning never reads
status.

The worker invokes native VCI only on leaves. Preview and create execution share an exact-root lookup
that compares roots case-insensitively and ignores trailing separators. The worker checks this immediately
before workspace creation. Nested roots reach native creation, as do duplicate names, whose native refusal
can leave the requested empty root. Directory segments and containment are guarded, while leaf filename
policy covers path boundaries and ADS. The length diagnostic counts the complete path up to 259 characters,
including `.xml`'s four characters or an eight-character reserve for other formats.

Before creating an export directory or calling Portal, the worker refuses effective `SimaticSD` for an
SCL safety cyclic-interrupt OB when native identity and the owning CPU's Safety runtime-group FOB name
and number match uniquely. Preview reports the same finding as an advisory. Apply records a local
`worker_operation_failed` leaf and continues processing eligible leaves in that item. Portal owns native
overwrite, companion-file deletion and possible disruption of another mapping inside the authorized key
directory. Export checks containment around directory creation. `sync_to_workspace` resolves
current mapping/selector ownership and takes
one plain `GetStatus()` reading immediately before each native synchronization. Import status
prefiltering precedes one ExclusiveAccess transaction; each candidate's mapping and owner are
re-resolved before native use, since import may recreate engineering objects. Sequential calls
cannot make external remapping or status changes atomic; the import prefilter window remains.

`VciFailureLog` retains up to 20 leaf failures in encounter order, with type/category evidence and
messages cut to 500 characters; `failuresOmitted` counts further recorded failures, while result
counts remain uncapped. Import prefilter failures are recorded before candidate synchronization
failures, so there is no global scope-order guarantee. The first encountered/recorded failure
determines the item category and native `engineeringError`, not necessarily the first selected
leaf, unless a later top-level exception stops the operation. Non-native refusals
have no engineering evidence. A rolled-back import can count every candidate failed while listing
only the leaves that threw. Typed outcomes survive the shared Portal-disposal classification.

`VciVerificationPolicy` uses one case-insensitive workspace key with `TrustedWriteVerifier` and
no native read-back. Completed items are `trusted` or `superseded` by later attempted same-workspace
items; an outcome-bearing failure can supersede earlier success, while a precondition refusal
without an outcome cannot. Failed/skipped items have no entry. Callers inspect `vci_read` separately.
Before each leaf the worker writes a request-matched breadcrumb. `portal_lost` invalidates binding
immediately, while timeout/crash may attach the matching `lastAttempted` to the failure and audit.
After context loss, explicit opening requires fresh zero-owner Portal evidence and exact target
identity; no projectless response promotes to a verified project binding. The
[VCI reference](SupportedOperations/VCI_OPERATIONS_SUMMARY.md) details operation fields, status
decisions, path policy and retry limits. [ADR-0014](adr/0014-vci-write-native-rejection-contract.md)
records the native-rejection and overwrite policy. [ADR-0026](adr/0026-direct-vci-apply.md) records
the direct-apply and crash-guard decisions. The [V21.0 native evidence report](superpowers/acceptance/reports/2026-12-02-vci-direct-apply-native-evidence.md)
records the raw probes and read-only identity check separately from candidate qualification.

### Library reads (`library_read`)

`library_read` is registered in every mode through `LibraryReadTools` on the shared batch-read path
(`BatchReadTool`, `StructuredOperationBatchPayloadBudget`, `OperationBatchReadResponse`, contract `1.0`); there is no
parallel response type, budget engine or dispatcher. `LibraryReadCatalog` validates the batch and
`LibraryReadMethods` (in `TiaMcpServer.Contracts/Library`, Siemens-free) owns the five operations, the
selector rules and the worker method names: `library_project_*` for the four project-scope operations and
`library_list_global_libraries` plus `library_global_*` for the global ones. The host maps a flat
`LibraryReadItem` to the worker-only `LibraryQueryInfo`. Every library method uses the bound route
(`SendBoundProjectRequestAsync`, worker `WithActiveContext`), so a global read gets the bound Portal and the
bound `ProjectBase` after the identity check; there is no Portal-only dispatch ([ADR-0015](adr/0015-portal-scope-reads-under-binding-gate.md)).
All library methods are `Observe` and need a bound project.

Global `inspect_library` can opt into `includeMetadata:true`; omitted/false performs no metadata
getters and omits the conditional row member. Project true and the flag on another operation are
validation failures. `LibraryMetadataReader` is shared with `create_global`: recoverable property
failures produce explicit nulls, diagnostics and `complete:false`. Products/history retain at most
100/50 entries with cap diagnostics; comments and languages remain whole and use the existing
whole-value budget omission. Metadata collection adds no setters, operations or capability entries.

Capability mapping stays in `ProjectCapabilityCatalog.OperationFor`: `library_project_*` map to
`library_project_read` (`standaloneOnly`, so a local session gets `unsupported_capability`) and the global
methods to `library_read` (`projectContent`, `notYetDelivered` on server projects), although those read
Portal-scope libraries. `library_project_read` is a capability label, not a tool name.

Every operation returns one typed `LibraryPageInfo`, decoded by `LibraryPayloadContract` through the
worker-payload reader (`protocol_error` otherwise, never echoed) and projected to `LibraryPageResult`.
Paging reuses HMI's generic core: `PageSnapshotStore<T>` and `SnapshotPager` in the worker, with a separate
`LibraryReader.SharedSnapshots` store (at most four snapshots, ten idle minutes), so library and HMI scans never
evict each other. The first page of a paged scan enumerates every row in its defined order and freezes it;
continuations read values live. The host seals `{snapshotId, operation, queryHash, offset, hostBinding}` into
`nextCursor` with `LibraryPageCursorCodec`, on the shared `AuthenticatedCursorProtector`, and
`LibraryWorkerInvoker` checks it before any worker call (`invalid_cursor`, `cursor_filter_mismatch`,
`cursor_binding_mismatch`); the worker adds `snapshot_unavailable` and `cursor_snapshot_mismatch`.
`list_global_libraries` enumerates `GetGlobalLibraryInfos()`; the other global operations resolve only opened
libraries (exact name or case-insensitive full path). The worker raises `binding_conflict` only for identity
or Portal-attachment loss and never opens, retrieves, saves, closes or changes a library. Operation reference:
[Library operations summary](SupportedOperations/LIBRARY_OPERATIONS_SUMMARY.md).

### Library writes (`library_write`)

`library_write` is an `IWriteDomain` (`LibraryWriteDomain`) on `Safety/Pipeline`. `LibraryWriteCatalog` validates 1-50 flat `LibraryWriteItem`s through `LibraryWriteMethods.Validate`; the 22 closed operations include global-library lifecycle, folders, master copies, eight type operations and two global metadata operations. There are 16 global mutation methods (`library_global_<operation>`), 14 project mutation methods (`library_project_<operation>`), all `ProjectMutation`, and two Observe plan methods, `library_global_plan` and `library_project_plan` (32 total); tool discovery remains 9/21/21. `LibrarySelectorRules` shares library, name/GUID type and number/GUID version selectors with `library_read`. The shared run mutates in caller order, stops at the first failure and never rolls back the batch or replays. Contracts are write `2.1` and read `1.0`.

Three hooks preserve the Library behavior in the shared pipeline. `ConfirmsCall(items)` defaults to `ConfirmsEveryCall`, with library calls prompting once only for global-library lifecycle in read-write. `CapabilityOperations(items)` defaults to `[ToolName]`, with library items gated individually as `library_global_*` to `library_write` or `library_project_*` to standalone-only `library_project_write`; any unsupported item refuses the whole call before worker activity. Library opts out of `PlansBeforeApply(items)` and keeps execution checks in its writers. Planning still runs for every dry run and prompting call. See [ADR-0016](adr/0016-library-write-staging-and-lifecycle-prompt.md) and [ADR-0017](adr/0017-library-writes-apply-without-planning.md).

`LibraryWritePlanner` makes one Observe plan call per item only when required. Planned calls can describe targets created earlier with `createdByItem`; a library created/opened/retrieved by a lifecycle item is used in a later prompting call. Unplanned apply returns `effects:[]`: each worker mutation resolves its target and runs tool-owned checks beside its native call, so later items can consume earlier creations. A collision or missing target fails that item after earlier mutations rather than blocking the whole call. `LibraryWriteTargets`, `LibraryWritePlanReader`, `LibraryWriter` and `LibraryTypeWriter` own resolution, preview evidence and mutation.

`create_type` uses `ExclusiveAccess` and one project transaction to replace a plain FB, FC or PLC UDT with a linked library instance. It exports to operation-owned storage, deletes the source, calls `Types.CreateFromDocuments`, checks linkage and commits; failure rolls back the conversion. `create_type_version` resolves a project type through a PLC instance, compares its fresh export to the `plc_read` hash and stages SimaticML XML for `Versions.CreateFromDocuments(new DirectoryInfo(path), ...)` without a test-environment argument; it never passes the `DirectoryInfo` returned by `Directory.CreateDirectory`. `replaceInWork` controls native replacement. Release never creates/releases dependencies automatically. Release, set-default and synchronization report default changes and never restore the prior default. A compile-first workflow is recommended for library-placed PLC objects. Portal can require compilation for inconsistent instances, although current uncompiled-instance exports also succeeded; use a fresh content hash rather than inferring exportability from compilation state. Managed version changes use the library version workflow; direct `plc_write` replacements reach Portal and may remove library linkage.

Global-library lifecycle is Portal-scope and has no worker-owned/borrowed distinction. Its existing binding lease already carries and rechecks the Portal process id. Library/type identities and conditional `type` details travel in typed success results and `LibraryWriteOutcomeInfo`; `PersistentWorkerTransport` validates raw `libraryWriteOutcome` before the permissive reader. `LibraryVerificationPolicy` derives keys from resolved library/folder/master-copy/type/version identities. `TrustedWriteVerifier` marks completed items `trusted` or `superseded`; it performs no additional native read-back. Type writers supply native receipt evidence separately. An attempted failure without outcome falls back conservatively to library-level supersession, except when it is a precondition refusal. Delete scans are preview/planned-call evidence; native apply decides deletion. Hazards, default behavior and verification scope are in the [library operations summary](SupportedOperations/LIBRARY_OPERATIONS_SUMMARY.md#writes-library_write).

`AuthorMetadataRules` in Contracts/Shared caps `create_global` and `release_type_version` authors at
255 UTF-16 code units before host dispatch and defensively before native calls; accepted text is
unchanged. Creation additionally requires nonblank supplied text. Omitted creation author keeps the
typed overload; supplied author uses engineering-composition parameters. Every successful creation returns
conditional `metadata`. A later unexpected metadata-getter failure preserves captured identity in
`libraryWriteOutcome.library` when available, so callers inspect before retrying. Elicitation for a
read-write creation includes its author.

`library_global_set_comments` and `library_global_set_languages` resolve an already-open global library
in the bound Portal. `LibraryMetadataWriter` uses one `ExclusiveAccess` and library transaction per item:
resolve all native targets, capture the before-state, mutate, compare exact end-state, check `CanCommit`,
then `CommitOnDispose`. Comment checks preserve every unnamed comment and all language settings;
language checks preserve existing comments/active languages and permit only requested activations,
including automatic activation for requested editing/reference languages. Successful results carry
`library` and conditional `metadataChange`; plans/effects carry intended changes, and captured failure
outcomes carry observations made before rollback. This is the only native postcondition read; shared
verification uses metadata-specific supersession keys and makes no additional RPC.

There is no reread after failure. A normally disposed failed transaction rolls back; an exception during
commit or scope disposal leaves state unknown and carries no outcome. Inspect global `inspect_library`
with `includeMetadata:true` before retrying. Portal decides support and write protection: tested read-only
comments produced `worker_operation_failed`/`EngineeringNotSupportedException`, while language activation
produced `engineering_rejected`/`EngineeringTargetInvocationException`; `portal_lost` still wins. No native
support catalogue, read-only guard or fixed comment cap is added. Host text admission and whole-value
delivery use the effective shared budgets. Metadata changes dirty the library without saving it; last
writer wins, language removal is absent, and library language changes do not alter released type-version
languages. See [ADR-0019](adr/0019-library-metadata-transactions.md), the
[operation contract](SupportedOperations/LIBRARY_OPERATIONS_SUMMARY.md#comment-and-language-edits),
[native probes](superpowers/acceptance/reports/2026-11-09-library-metadata-pr-b-native-probes.md) and
[built-MCP acceptance](superpowers/acceptance/reports/2026-11-09-library-metadata-pr-b-live-verification.md).

### Typed Network payload registry

`TiaMcpServer/Network/NetworkPayloadContract.cs` is the decoder of direct public Network worker
success payloads and carried failed-configure outcomes. The transport validates a raw carried
outcome before legacy envelope decoding (§6). The registry maps each of the nine network operations to exactly one declared CLR result type
(`HardwareConfigInfo`, `CatalogEntryInfo[]`, `AddDeviceResultInfo`,
`ConfigureNetworkDeviceResultInfo`, `NetworkObjectListInfo`, `NetworkObjectInspectionInfo`, and
`SubnetLifecycleResultInfo` — the last shared by `create_subnet`, `update_subnet`, and
`delete_subnet`) and rejects anything that does not match — a malformed,
unknown, wrongly cased, or wrongly typed payload becomes a failed item with category
`protocol_error` rather than being forwarded under a schema that does not describe it. The
rejected payload is never echoed back to the caller. Every decode, including the nested
`NetworkEnumValueInfo` decode, goes through the worker-payload reader; the network payload roots
write explicit nulls.

The other host decodes of worker payloads use the reader as well:
`HardwarePagePayloadContract`, `ProjectTreeWorkerPayloadContract` and
`ProjectRebindStatePayloadContract`, plus `StandalonePayloadContract` and `LifecyclePayloadContract`. The
authenticated cursor decode (`AuthenticatedCursorProtector`) deliberately stays on
`CanonicalJson.Deserialize`, because it reads a host-written envelope rather than a worker
payload. The batch safety snapshot decodes that also used it were removed with the token core.

The paged hardware seam described next is the deliberate exception: its private candidate response
is decoded by `HardwarePagePayloadContract` before projection into the same public
`HardwareConfigInfo` shape. The private candidate DTO is never a public operation result.

### Hardware configuration pagination seam

`read_hardware_config` selects a dedicated pagination seam only when `pageSize` or `cursor` is
present. Requests with neither field still use the original worker method, typed
`HardwareConfigInfo` decoder, serialization, and payload-budget path unchanged.

The paged path has one public operation but two internal phases:

```text
NetworkReadOperationExecutor
        -> HardwarePaginationCoordinator
        -> OpennessWorkerClient.ReadHardwarePageCandidatesAsync (serialized worker lease)
        -> internal read_hardware_page_candidates worker method
        -> HardwarePageDescriptorSet (stable devices, then subnets)
        -> HardwarePageCandidateReader (materialize the requested descriptor window)
        -> HardwarePagePayloadContract + HardwarePageProjector
        -> public HardwareConfigInfo + HardwarePaginationInfo
```

Siemens objects and traversal remain inside the net48 worker. Structural locators are internal
evidence used to materialize the selected descriptor window; they are never emitted in the public
page, cursor, omission, error, or log. The internal worker method is authorized by the worker
policy but is absent from `NetworkOperationCatalog`, the MCP schema, tool descriptions, and public
host dispatch.

Worker-session identity has one authority: the `WorkerResponse.SessionIdentity` observed in the
`WorkerCallResult`/`HardwarePageWorkerCallResult` envelope. Candidate payloads do not duplicate
it. The serialized client call returns that envelope identity together with the bound or unbound
host snapshot captured under the same lease; continuations pin the worker call through the
existing `ExpectedSessionIdentity` field. A continuation after the binding is cleared fails with
`cursor_binding_mismatch`; it never falls back to the Portal's open project and never creates or
rotates a binding merely to read pages.

The host signs opaque cursors with a random process-lifetime HMAC-SHA256 key. Cursor state binds
the normalized `deviceName`, exact `plcName`, detail flags, resolved project path, host binding
snapshot, worker session, ordered descriptor snapshot, and next combined offset. `pageSize` is not
query identity and may change between pages. Restarting the host discards the key, so every old
cursor becomes `invalid_cursor` by design. Cursors are authenticated, not encrypted, and no
decoded state or key material is returned in failures or diagnostics.

The worker counts the requested window across matching devices followed by matching subnets. The
host keeps those entities in separate arrays and projects only the largest complete canonical
prefix whose operation item is at most 60,000 characters, so actual progress may be smaller than
`pageSize`. It never splits an entity or diagnostic string. Diagnostics-only overflow and a first
oversized entity produce bounded omissions with no offset advance; the full optional entity
subject is retained only when the complete subject fits. The ordinary 180,000-character batch
budget then runs independently with pagination-safe retry guidance.

### Canonical safety flow (network writes)

`NetworkWriteDomain` implements the shared guarded runner with `ConfirmsEveryCall=false` and
no acknowledge guards. Public root argument rejection (`confirm`, `acknowledge`,
unknown roots, nonboolean `dryRun`) happens before tool entry through the normal SDK/wrapper MCP
error path and has no write audit. Entered validation/binding/guard denials have a canonical root
error and one audit. Aggregate encoded-ID/protected-core admission runs before binding; it retains
the existing 256-character per-ID limit, without a smaller per-ID or raw-character aggregate rule.

`NetworkWritePlanner` serves preview. It reads one ordinary typed hardware snapshot, resolves exact
targets and records node/subnet/IO relationship evidence. Incomplete discovery fails planning with
`worker_operation_failed`. Connected deletion fires
`network_delete_connected_subnet` (`info`); incomplete consequences fire `network_state_unverifiable`
(`block`). Both satisfaction fields are null, and the dry run stays in phase `preview`.

Planner `currentSettings` are plain strings/nulls from that snapshot, with no per-item inspection
or source/access metadata. Auto-generation and PROFIBUS attribute values absent from the snapshot
are null. The PN-name planning pre-check is retired; callers can request auto-generation off before
the name setter in the same item. Network plans declare no dependencies and `ReplanAsync` throws
if called. Preview delete effects describe the connections present when the snapshot was collected.

Apply uses the direct path in `WriteRun` under the pinned lease. The host forwards the original
validated selectors to the five existing worker methods. The worker resolves current identities and
dependencies per item and checks them immediately before mutation. Apply emits `effects:[]` and
omits preview-only guards. Selector preparation and recovery-budget refusals after entry are ordered
item failures, including when the first item fails. Validation, access and initial binding denials
remain root errors.

Network uses `TrustedWriteVerifier<NetworkOperationRequest>` with `NetworkVerificationPolicy`.
Successful items receive `trusted` or `superseded` from identities observed during execution.
Node keys nest under their device key, and a successful subnet or IO-system connection also keys
that subnet, so a later change to the device or subnet supersedes it.
When the device creator completes and cannot read back the actual name, it returns the fallback
name with a warning. The item is `trusted` and contributes no observed identity key.
Failed and skipped items have no entry. Internal mutation state starts at `none` and advances to
`possible` immediately before the first mutating native boundary. A confirmed no-mutation failure
cannot supersede. A sent or uncertain call without usable execution evidence stays possibly mutated.
The host validates the conditional worker envelope before permissive decoding, and the worker
handshake requires support for Network execution evidence. Verification performs no read-back.
Configure failure can retain typed `deviceName`, `appliedSettings`, `messages` while
later setters and batch items remain unattempted. Execution failure stays in batch/root `success`;
`verification.success` is the conjunction of entries and may be true even with an empty list after
a failed first item. Worker immediate verification, skipped settings, final checks and device-count
assertions are retired. The shared policy algorithm is described in the pipeline section below.

`NetworkWritePayloadBudget` uses the effective limits for the complete canonical document and
each value (180,000 and 60,000 characters by default). Admission reserves the actual-apply shape and each configure item's
potential carried failure result before binding, so an unfit request is refused before any item runs. A preview's guard and
effect reserve is checked after binding, before the hardware snapshot read, and again with the planned effects. Diagnostic compaction and omission of optional details
preserve its `deviceName` and applied settings. Omitted effect/result/verification values retain
IDs and compact summaries with shared omission metadata. Diagnostic strings over 512 canonical
encoded characters are replaced whole. Diagnostic collections can be dropped whole under pressure.
Root `omission` is explicitly null when complete. Incomplete evidence delivery makes root success
false without changing actual execution/item/verification truth. Attempted calls stay `phase:applied`,
`error:null`, MCP `isError:false`. Recover by `network_read` with original exact selectors; omission
metadata is not a selector and never authorizes replay. Audit text/hash exactly matches delivery,
while audit items retain execution truth. Actual read-write confirmation is `none`; actual full
is `policy`; dry runs/denials are `none`. No Network server elicitation is attempted.
See the [Network reference](SupportedOperations/NETWORK_OPERATIONS_SUMMARY.md#network_write-envelope).

The four guarded-write budgets (`network_write`, `plc_write`, `hmi_write`, `vci_write`) share
`GuardedWriteResponseBudget` in `Safety/Pipeline` for diagnostic omission bookkeeping, canonical
sizing, the ordered document-omission loop and protected-core construction; each domain's
`*WritePayloadBudget` remains an adapter that owns its projections and omission priority.
Diagnostic omission metadata reports the call's resolved document limit, except Network's ordinary
512-character diagnostic cap, which reports `512`. Admission reserves the worst-case guard shapes
before binding, using the longest encoded ID, with `N` items:

| Domain  | Guard reserve | Diagnostic policy                                                 | Document-root omission priority                                                                                                                                  |
| ------- | ------------- | ----------------------------------------------------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| PLC     | `2N+1`        | Preserve diagnostics while they fit; compact under pressure       | Content diffs, shared compile reports, failure import outcomes, verification operations, whole effects; size descending, request-order ties within each priority |
| Network | `2N+1`        | 512-character cap first, then full compaction under pressure      | Early batch-result pass retaining recovery evidence; verification checks before effects, then size descending with request-order ties                            |
| HMI     | `4N+3`        | Compact only on document/item pressure; includes `CleanupMessage` | Verification operations, then effects largest first with request-order ties                                                                                      |
| VCI     | `5N+5`        | Compact only on document/item pressure                            | Verification operations, then effects largest first with request-order ties                                                                                      |

Under item pressure PLC drops an effect's content diff before the whole effect. The reserves are
upper bounds: for HMI, blockers stop a call at 4N, while an applied call has at most 2N+1 guards.
Shared PLC calls additionally reserve one worst-case compilation entry per eligible import before
grouping, including the encoded ID and selector. Compile reports have independent item/document
roots, so omitting one cannot drop a verification content hash. Their omissions use `compile_check`
guidance and retain the existing incomplete-delivery success semantics.

### Exact host-to-worker selector boundary

Preview uses `NetworkIdentityResolver` in the host to resolve selectors from a `HardwareConfigInfo`
snapshot and produce `NetworkWriteTargetEvidence` for the effects. Apply sends the serializable
selectors to the worker. Configure resolves the exact current device, interface, node and requested
dependencies. It retains the supplied owner constraints, qualifies the resolved identity and
rechecks it before the first setter. IO-system selection requires its connector before any setter.

Both paths fail closed when the relevant selector matches zero or several objects, or when competing
identities cannot be read. A missing target gives `target_not_found`, multiple matches give
`target_ambiguous`, and an unreadable identity namespace or preview snapshot gives
`worker_operation_failed`. A lifecycle target with blank or unsupported `NetworkType` gives
`target_kind_unsupported`. `postcondition_failed` covers late worker-side drift, ignored subnet
rename and unreadable created subnet identity.

Live Openness wrappers are not reference-stable: the same engineering object can surface as two
distinct CLR instances. Worker identity comparisons (node owner resolve-back, subnet connection evidence,
discovery selectors) therefore use `object.Equals`, never `ReferenceEquals`; the cycle guards
over live ancestor/owner hierarchies keep `ReferenceEquals`.

### Phase 3 read identity and introspection seam

Phase 3 extends the same typed boundary without moving Siemens objects into the host:

```text
public NetworkObjectSelectorInfo
        -> NetworkWorkerInvoker / WorkerRequest
        -> NetworkObjectSelectorResolver
        -> ResolvedNetworkObject
        -> per-kind modeled adapter + generic attribute inspector
        -> NetworkObjectInspectionInfo
```

`NetworkObjectIndexReader` traverses the live object graph in deterministic order and emits
`NetworkObjectSummaryInfo` records. A complete identity includes a selector; incomplete or
unreadable identity remains in the list as `selectable:false`, `selector:null`, and deterministic
diagnostics. Device-item paths use recorded zero-based sibling indices and then verify name,
position number, and type identifier. Nodes, IO systems, and communication connections may carry
additional sibling-index and name/type evidence. The resolver follows the recorded locator and
then verifies every supplied evidence field; it never searches for a more convenient match after
evidence drift.

`NetworkObjectCursorCodec` treats pagination state as opaque. A cursor binds the normalized
filter, stable ordered item fingerprint, and current snapshot; invalid encoding, filter mismatch,
snapshot mismatch, or an out-of-range offset fails explicitly rather than returning a different
page. Selectors and cursors are therefore snapshot-scoped evidence, not persistent identities.

`NetworkModeledAttributeAdapters` and `ConnectionModeledAttributeAdapters` expose typed,
kind-specific fields. `NetworkObjectInspector` supplements them with
`IEngineeringObject.GetAttributeInfos()` and guarded reads. `NetworkAttributeResultBuilder`
merges modeled and dynamic metadata while keeping source, access, availability, value, and
diagnostic independent for every requested name. Public values use only `null`, `string`,
`boolean`, `integer`, `number`, or `enum`; unsupported CLR objects become `unrepresentable` and
are never serialized through arbitrary `ToString()` output.

### Phase 4 subnet lifecycle seam

Phase 4 adds `create_subnet`, `update_subnet`, and `delete_subnet` to `network_write` without a new
MCP tool, reusing every existing seam described above rather than adding a parallel one:

```text
network_write request
  -> strict catalog validation
  -> verified binding and worker request
  -> current subnet resolution for update or delete
  -> SubnetLifecycleService transaction
  -> transaction-local identity recheck and native mutation
  -> requested rename check before commit
  -> minimal typed canonical result
```

- **Strict catalog validation** (`TiaMcpServer/Network/NetworkOperationCatalog.cs`): the same
  deterministic order used by every other network operation — inapplicable fields, missing
  required fields, nested DTO shape, target selector shape, type applicability, then numeric
  range/enum value. `NetworkSubnetDefinition` and `NetworkSubnetChanges` are strict nested DTOs
  with no writable `subnetId` and no writable `networkType` on update. Update and delete require
  `target.kind` to be exactly `"subnet"` (ordinal comparison) and a nonblank `subnetId`.
- **Subnet preview** (`NetworkIdentityResolver`, `NetworkWritePlanner`): creation identity is
  request-derived. Update and delete effects retain exact ordinal subnet IDs, with complete
  affected-node evidence for a delete preview.
- **Worker request** (`TiaMcpServer.Contracts/Worker/WorkerRequest.cs`,
  `TiaMcpServer/Worker/OpennessWorkerClient.cs`, `TiaMcpServer/Network/NetworkWorkerInvoker.cs`):
  production fields `SubnetName`, `SubnetNetworkType`, `SubnetHighestAddress`,
  `SubnetTransmissionSpeed` (plus the existing `SubnetId` for update/delete) are forwarded through
  three explicit typed client methods, classified `ProjectMutation` in `OperationPolicyCatalog` and
  denied in read-only mode before any worker call.
- **`SubnetLifecycleService` transaction**
  (`TiaMcpServer.OpennessWorker/Openness/Network/SubnetLifecycleService.cs`): each of `Create`, `Update`,
  and `Delete` opens exactly one `ExclusiveAccess`/`Transaction`, performs every requested setter,
  and calls `CommitOnDispose()` only after every setter succeeds. Subnet lookup is ordinal, exact-one
  `SubnetId` matching with no fallback to `Name`, index, or connected device. Late zero or multiple
  worker matches fail as `postcondition_failed`. Update and delete first resolve the ID and
  supported type before the transaction, then require the same object and type inside the
  transaction. For a requested rename, `Update` compares its already-captured name with the request
  using ordinal equality before requesting commit. A mismatch fails as `postcondition_failed`
  without committing the update. Delete captures a nonblank name from the transaction-local object
  before calling `Delete()`.
- **Identity and completion**: create captures the native ID before commit and returns the requested
  name; an unreadable ID is `postcondition_failed` after commit. Update returns its transaction-local
  name; delete returns the identity captured before deletion. There is no post-transaction
  target/count/preservation read-back or automatic retry.
- **Typed canonical result** (`SubnetLifecycleResultInfo`): required `subnetId`, `name` only. Failed
  subnet items have `result:null`; shared root verification records completed calls as `trusted`
  or `superseded` without adding worker verification.

The connected-subnet delete path preserves devices. The host captures affected identities and
consequences for preview guards. The service never calls
`Project.Save()` or triggers compilation. The [2026-10-29 scoped report](superpowers/acceptance/reports/2026-10-29-network-write-native-rejections-live-verification.md)
records installed candidate `75c0568` contract 2.0 offline qualification and 17 passing expected live outcomes, including
the L3 ignored rename. Its mixed-property rollback and native write-interruption limits remain
unverified. The later host-only raw-outcome validation/tool-help follow-up is verified separately
offline and adds no installation, native execution or timing evidence. Contract 3.0 installed
acceptance is pending. TIA hardware compilation owns duplicate IP detection. Public
`compile_check` compiles PLC software.
A historical Phase 4 run applies only to its recorded older commit. The
first current-revision live attempt on 2026-09-23 stopped at a TIA safety-permission rejection of
connected Ethernet deletion. The fresh 2026-09-24 guarded public rerun passed all eight lifecycle
operations, including both connected deletes; a separate final read observed zero subnets and 81
aggregate hardware devices. It did not independently read back per-device identities or node and
IO-system attributes, and its root count of 10 has no independent pre-Apply baseline. See
`docs/SupportedOperations/NETWORK_PHASE4_SUBNET_LIFECYCLE.md` for the contract and
`docs/superpowers/acceptance/reports/2026-09-21-network-phase4-current-revision-live.md` for the
observed run.

### Phase 5 qualification evidence and retired Network probes

The worker-only `probe_network_object_attributes`, `probe_io_system_qualification`, and
`probe_subnet_lifecycle_mutations` routes are retired. Their historical acceptance reports and
raw evidence remain available; they do not provide a runnable worker route.

The 2026-09-26 worker-only V21 matrix verified distinct owner and compiler targets for PN-B
and DP-B, baseline hardware compiles, and bounded one-field edit/restoration evidence. It
qualified PN and DP modeled `Name`/`Number` and PN
`UseIoSystemNameAsDeviceNameExtension`; it excluded PN `MultipleUseIoSystem` after a
committed edit made linked PN-name evidence unavailable, and excluded
`MaxNumberIWlanLinksPerSegment` because the fixture reported `unknownAttribute`.
The [historical acceptance report](superpowers/acceptance/reports/2026-09-24-network-phase5-pr2-qualification.md)
records the qualification limits and final clean reopen; the
[qualified contract](adr/0003-network-domain-identity-and-subnet-lifecycle.md)
is input to later public slices. `update_io_system` is not shipped and requires its own
guarded-pipeline implementation and scope-specific public-path live acceptance. Future IO-system
work can use the preserved evidence, but cannot call the retired qualification route. No failed
hardware compile was induced in that qualification; a known post-commit failure must not be
reported as rollback.

## 8. Write safety

Lifecycle, Network, PLC and HMI writes use the guarded single-call pipeline described below.
Lifecycle read-write confirms every actual call; Network, PLC and HMI have no server elicitation. No
tool uses safety tokens. Client permission prompts and accepted elicitation do not establish that a
human saw the consequence.

Across write domains, semantic acceptance and explicit refusals belong to TIA Portal. A native-behavior
guard requires independent evidence of a Portal crash or silent failure to perform the requested
operation, scoped to that condition. Modal refusal, successful unlinking and an untested combination
alone do not justify a behavior block. Request, access, binding, stale-content and target-identity
protections remain separate requirements. See [ADR-0021](adr/0021-native-evidence-before-write-guards.md).

### MCP tool annotations

The MCP `readOnlyHint`, `destructiveHint`, and `openWorldHint` annotations are explicit,
client-facing metadata. They are untrusted advisory hints for a client deciding how to present a
tool; they neither authorize a request nor relax server behavior. In particular, `plc_write`,
`network_write` and the lifecycle writes carry conservative destructive hints even for a `dryRun`.
The server enforces the access policy, binding lease, current-state checks, guards, and audit. A client may prompt independently on any destructive tool call.

### Lifecycle continuity

Lifecycle responses are continuity-checked. An already verified session
may change path or generation only through the authorized lifecycle transition,
and the response must keep the same worker id and Portal PID. A restart, PID
change, same-path close/reopen, or malformed close result is rejected rather
than adopted as a new binding. Read-only mode is categorically stronger than any
write path: the access policy refuses write operations before binding.

Local continuity includes the typed owner/root, not path alone. Same-owner observation refresh
retains binding revision and known provenance; replacement at the same AMC path invalidates it.
Different observed AMC paths do not establish durable remote identities for sessions of one
server project. Safe local detach still needs a UI/retaining owner; generic session terminal
cleanup and automatic opener replay remain absent.

### PLC writes (`plc_write`)

`PlcWriteDomain` uses `ConfirmsEveryCall=false` and `PlansBeforeApply=false`. All 19 operations
prepare and execute each current item without descriptive planning or replanning. Actual apply
returns `effects:[]`; confirmation is `none` in read-write and `policy` in full. Request, access,
binding, current target/owner, representation, fresh hash and cleanup protections remain. TIA
Portal decides native semantics. See [ADR-0023](adr/0023-direct-plc-apply-with-execution-evidence.md).

`PlcWritePlanner`/`PlcWorkingState` serve previews: read evidence, identity overlays, `DependsOn`,
field changes, consequences and content diffs. Their descriptive guards are preview-only:

| Preview guard                  | Severity | Evidence described                                                   |
| ------------------------------ | -------- | -------------------------------------------------------------------- |
| `plc_state_unverifiable`       | block    | Incomplete inventory, target, old-value, deletion or export evidence |
| `plc_deletes_block`            | info     | Removed block/content                                                |
| `plc_deletes_type`             | info     | Removed type and direct users left inconsistent                      |
| `plc_deletes_group_contents`   | info     | Removed blocks/groups                                                |
| `plc_deletes_table_contents`   | info     | Removed tags/constants                                               |
| `plc_address_overlap`          | info     | An already-used logical address (exact string match)                 |
| `plc_ob_singleton_number_held` | info     | A singleton OB number already held by an existing or in-call OB      |

Actual apply collects no consequence inventory or old constant value merely to describe effects.
Worker old-value/descendant readability gates are removed; inability to establish current selected
target/owner uniqueness still fails the contract. Shared partial-write warnings remain.

`PlcTypeAddress` separates raw PLC, unit, folder and type names from their spelling in
`typePath`. Preview paths and worker execution evidence escape each name before joining it.
The host validates the canonical path against the raw PLC and leaf names. The execution ledger
compares decoded segments when matching aliases and group deletions. The worker uses raw names
in Openness and stages imports under fixed filenames in temporary directories.
See [ADR-0035](adr/0035-escaped-plc-type-writes.md).

A type deletion preview resolves the type with the worker's apply resolver. The internal type
selector uses `read_cross_references` with `AllObjects` and queries the type's top-level source.
The planner records all reported reference types and caps the displayed users at 50. Incomplete
usage evidence triggers `plc_state_unverifiable`. If an earlier item creates the type, the planner
derives zero users and a dependency from the in-call state. Type creation previews use the
requested path and format without a worker read.

The singleton-OB host/worker vetoes are removed under
[ADR-0021](adr/0021-native-evidence-before-write-guards.md). The
[October 8 native spike](superpowers/acceptance/reports/2026-10-08-ob-creation-spike.md) T4b used
`ImportOptions.None`, explicit OB82 and no `AutoNumber`: creation succeeded and full PLC compilation
explicitly rejected multiplicity. October 9 L4 and October 26 L6 were host refusals, not native
qualification. Singleton creation uses its base number even when occupied; non-singleton free-number
selection remains. Creation retains block-only compilation, which does not detect that multiplicity.
Preview therefore describes an occupied number with the informational `plc_ob_singleton_number_held`
guard, and `PlcWriteDomain.Project` adds a static whole-PLC `compile_check` warning to every completed
singleton OB creation, because apply reads no OB inventory. Other event classes remain outside the
exact native evidence.

Native import/generation/deletion also decides linked-instance acceptance. A replacement can remove
linkage; the Library type-version workflow remains available. Update-only targeting, patch admission,
cleanup and already-classified fatal handling retain their contracts. The
[raw matrix](superpowers/acceptance/reports/2026-11-28-plc-native-write-behavior.md) and
[PR1 candidate report](superpowers/acceptance/reports/2026-11-28-plc-native-authority-candidate-verification.md)
have their own source/scope boundaries and do not qualify direct-apply changes. The
[Portal-loss regressions](IMPROVEMENT_LOG.md#completed-portal-loss-during-block-import-2026-12-16)
cover block import and final checks offline.

Current-item target/hash/anchor preparation refusals are non-throwing failed items in an `applied`
batch (`success:false`, root `error:null`, MCP `isError:false`), even for the first item. The
first failure stops the call; earlier changes remain and later items skip. Raw shape/access/initial
binding denials stay pre-execution canonical root rejections.

`PlcExecutionLedger` supplies verification identity and possible change independently of effects.
Internal typed evidence carries actual canonical owner/target identity: existing resolution, native
returned create identity and actual rename Name read-back, retaining before/after aliases. Mutation
state starts `none`, becomes `possible` before the first mutating native boundary (temporary-source
registration included) and never resets after cleanup. A genuine no-op can succeed with none.
Missing/malformed Sent/Unknown evidence stays possible; confirmed pre-mutation/NotSent failures
establish no dispatched mutation. Strict wire checks add no public result member or inspection RPC.
When grounding a configured `--project` fails before a PLC write method
(`PlcWriteExecutionMethods`, shared by worker evidence capture and the host), the host reports that
original call as NotSent without post-operation failure: only the status read was dispatched. Other
methods return the status read's result unchanged.
The host requires `plc-write-execution-evidence-v1` and `plc-tag-comments-v1` during the handshake.
An older worker could otherwise accept a create or update while silently ignoring comment text.

For [multilingual PLC comments](SupportedOperations/PLC_OPERATIONS_SUMMARY.md#tag-and-user-constant-comments),
the planner requests translations only for potential update targets and rename sources in the
ordinary inventory. Public `list_tag_tables` reads translations only on explicit request. Apply
resolves the selected language items in the worker and changes only those texts. Tag updates
with a comment include the translations in the existing before and after snapshots.

A Siemens `EngineeringTargetInvocationException` inside a mutation item that reaches `WorkerExecution`
becomes `engineering_rejected` with `engineeringError`; other Siemens engineering errors remain
`worker_operation_failed` (see §6 on the worker mapping and §7a on the member). The item's failure is
projected by the shared `WriteRun`, the audit keeps the actual statuses, and later items are
`skipped`. Block creation is an XML import (`PlcBlockComposition.Import`), so a duplicate block is
Portal's import error. A recoverable Siemens engineering exception from the block coordinator's
target invocation (native `Import`/`GenerateBlocksFromSource`) takes the same classification and
carries `EngineeringError` alongside the typed partial outcome; the message stays the fixed sanitized
summary, and `BlockUpdateOutcomeDecorator` and the portal-loss re-check preserve both. Pre-target
refusals and post-import observation failures remain `worker_operation_failed` without
`EngineeringError` ([ADR-0029](adr/0029-content-import-native-rejections-expose-engineering-error.md)).
Type-content imports (`create_type` and `update_type_content`) use the same coordinator through
`BlockImportCoordinator.ExecuteDirect`. `PlcTypeImporter` runs its preflight (resolve, declared name,
expected hash for update) under `ExecuteWithPreTargetOutcome`, so a refusal carries a `not_started` outcome, and
brackets the native `Types.Import`/`GenerateBlocksFromSource` call with the invocation boundary, so a
recoverable native exception carries `EngineeringError` and the typed outcome like a block import.
Source creation checks the owning PLC or software unit for a matching name before and after source
registration because native generation can silently replace the existing type. XML creation uses
`ImportOptions.None` and leaves collision handling to Portal.
After a returned call, `PlcTypePostconditionVerifier.Observe` compiles the whole selected PLC as an
observation only and then reads the type back (fresh resolve and export in the import format). A type
is inconsistent right after `Types.Import` or source generation: Portal refuses its XML export until a
compile, while `GenerateSource` already returns the new content, so only an XML final read implies the
type compiled. `BlockPostconditionVerifier`
decides success from the import and the final read, so unrelated compile errors are reported in
`compileStage`/`compileReport` without failing the item. The observer catches only recoverable
exceptions; the coordinator rethrows a fatal observation failure after cleanup. The host requires
worker capability `typed-type-import-outcome-v1` and validates the outcome like a block outcome.
Source block imports and type imports compile the selected PLC, and XML
block imports compile only the block, so they do not report broken dependents. Block and type imports pass
a `CompileOwner` (PLC name, exact user-group chain, object name and kind, from names resolved before the
import; null for software units) to `CompileChecker.CompileObserved`. `CompileReportProjection.Flatten` in
observation mode keeps a label stack, treats a root node labelled with the compiled PLC's `deviceName`
above the PLC node as a device frame, tags the target subtree `target` and other kept rows `other`, adds
`object`, drops container rows, ranks rows and counts errors; an unrecognized target leaves rows untagged
with null counts. `BlockImportOutcomeProjection` copies the text through the shared
`CompileDiagnosticSanitizer` under fixed limits (48,000 serialized), and the host validator enforces the
same caps ([ADR-0030](adr/0030-import-compile-diagnostics-owner-and-exposure.md)). The exporters also retain local
`worker_operation_failed` wrapping without `EngineeringError`. Portal silently ignores an `update_tag`
rename to a colliding name, so `TagMutationService.UpdateTag` applies the rename first, reads
`Name` back and throws `postcondition_failed` before any other property changes.

For validated calls with at least two source-format `update_block_logic`/`patch_block_logic` items,
`PlcSharedCompilationPolicy` selects the operation IDs in `PlcWriteDomain.Validate` and the response
reports `compilationMode:"shared-per-plc"`; otherwise it reports `"per-operation"`. Generic envelope
gates can reject a call before that selection. Patches use the same resolved execution input for
deferral, invocation, commit tracking and verification. The host-only `DeferBlockCompilation` flag
skips only the source import's whole-PLC compile: hash rechecks, source generation, temporary-source
cleanup and the independent fresh final read remain per item. A completed deferred import reports
`compileStage:"deferred"` with a null per-item compile report.

`PlcSharedCompilationTracker` records only source imports with `TargetMutationCommitted=true`,
including an item that committed before failing. Its selector is
`BlockAddress.Parse(blockPath).PlcName`, not a resolved PLC identity; selectors compare
`OrdinalIgnoreCase`, with null kept separate, in first-commit order. Software/device aliases can
therefore compile the same PLC twice. `VerifyAsync` calls the existing
`CompileCheckAsync(blockPath:null, plcName)` once per recorded selector, then runs the unchanged
`PlcVerificationPolicy`. Null preserves the existing unqualified scope of every project PLC;
explicit selectors preserve software/device-name filtering. XML, type, tag and structural items
retain their existing behavior in a mixed call.

The root `sharedCompilations` is null for per-operation calls, previews and pre-apply rejections,
and is a list after shared apply, possibly empty when nothing committed. Its reports use
`StandalonePayloadContract.DecodeCompile` and `StandaloneCompileOutcome.IsPassed`: warnings pass,
compiler errors fail, missing/non-passing reports without errors are unavailable. Compiler outcomes
remain informational and do not enter `VerificationSucceeded` or execution success. An early stop
still compiles committed selectors unless the first failed item reports `portal_lost`,
`worker_timeout`, `worker_crashed`, `protocol_error` or `binding_conflict`; then all entries are
`skipped`. Existing cancellation gates can leave deferred imports uncompiled, requiring an explicit
`compile_check`; no cancellation token, rollback or replay is added to the domain.

Verification (`TrustedWriteVerifier` with `PlcVerificationPolicy`) uses PLC write contract `3.1`.
Content items can report `contentHash` from one re-export. Its generated id makes the hash
unpredictable. Completed `update_tag` items can report `tagState` using property snapshots from
the same worker call. The snapshots support an observational difference list and are removed
from the public item result. A recoverable snapshot failure yields `trusted` with a diagnostic.
A failed `update_tag` also reports `tagState`, from snapshots in the execution evidence, when the
worker could read both states. Other completed items without read-back are `trusted`. An item a
later attempt changed or may have changed is `superseded`, and other failed non-content items have
no entry. See [ADR-0031](adr/0031-plc-update-tag-property-read-back.md) and
[ADR-0032](adr/0032-failed-plc-tag-updates-report-applied-properties.md) for the scope of tag read-back.
Canonical execution keys match actual owner/path. After uncertain dispatch without identity,
selector aliases, omitted owners and short paths retain conservative eligible-owner/name/subtree
matching. Confirmed no-mutation refusals cannot supersede earlier success regardless of category.

Content writes require a valid same-format `expectedContentHash`. Full replacements retain the
worker's fresh whole-export check immediately before import. Actual patch preparation checks a
fresh export before anchors, then the worker checks again before mutation. A mismatch fails that
ordered item with `state_changed`, leaving the prefix applied. Preview checks stay separate and
its resolved content is never reused by apply. Oversized public read values can omit content/hash,
but this delivery limit is not an editing limit: a valid hash from a complete same-format export,
for example a larger-budget read, remains usable. No extra host export/size admission pass is added
to replacements; execution never uses truncated content. Preview can include bounded `contentDiff`.

`compile_check` remains direct, without descriptive planning or preview references. Compilation
required within a content write retains its existing scope and outcome policy.

`BlockBundleText` in Contracts owns bundle parsing and composition for both host and worker;
worker adapters map format refusals to `validation_error` while preserving their messages.
The XML block importer reuses the exact export checked by its immediate hash precondition for
companion validation, avoiding a second export for that check.

For a full `update_block_logic` XML-only submission, either raw XML or a one-document XML bundle,
`PlcContentDiffSides` compares the authoritative `.xml` portions. Other formats, multi-document
submissions and bundle-selection failures retain whole-text comparisons. This selection changes
diff evidence only: `expectedContentHash` still protects the whole served export, including
companions and separator bytes.

PLC verification also compares resolved execution content with its existing nonempty re-export,
after shared compilation. `PlcVerificationPolicy` collects typed `PlcReadBackEvidence` by ordinal
operation ID, then `PlcWriteVerification.From` joins it into conditional
`verification.operations[].readBack` after the unchanged shared verifier completes. Patches use
the resolved full candidate and format. Failed content mutations that may have changed state can expose current observations;
successful superseded items, previews, non-content items and unavailable/empty exports omit the
field. This comparison adds no Siemens call or public shared verification shape; the separate
execution-evidence envelope remains internal.
A mismatch leaves mutation status, verification success and the full-export `actual`/`contentHash`
unchanged.

`PlcReadBackComparison` reuses `PlcContentDiffSides.SelectWithScope` and `PlcContentDiff` with
submitted and observed orientation. Scope is `xmlDocument` for selected XML documents, excluding
companions/separators; source, multiple-document submissions and selection fallbacks use
`wholeText`. Exact and newline-normalized equality both concern that scope; normalization converts
CRLF and lone CR to LF only. Side SHA-256 values are diagnostic selected-text hashes, never
concurrency hashes. Changed-span counts include unchanged intervening lines. Differences remain
observational and can include compilation effects without proving import success or causation.

One `PlcWriteDomain`-owned `PlcContentDiffBudget` bounds preview diffs or actual read-back: 40 lines and 8,192 raw characters per side, 512 characters per line, 320 lines
and 32,768 raw excerpt characters across the call. Actual apply spends none on descriptive
planning/replanning. Spent allowance is not refunded. Generation
truncation keeps flags/counts/hashes and records excerpt omission counts and `budgetExhausted`
without failing execution or verification. Equal text may report prior exhaustion with zero
omissions.

`PlcWritePayloadBudget` separately measures canonical encoded size using effective shared limits.
It removes preview diffs, shared compile reports and failed import outcomes before read-back
excerpts, then whole comparisons, aggregate verification checks, effects and the existing batch
fallback. Item budgeting checks the aggregate verification operations array, removing comparison
diagnostics before compact checks/hashes. Excerpt removal adds only retained text to existing
omission counts and records `readBack.omission`; whole-comparison removal records
`verification.omission`. Presentation copies preserve the execution response. Nested omissions
can set root delivery success false while item status, verification success and deliverable
`actual`/`contentHash` remain unchanged. One canonical serialization still supplies text,
structured content and the exact delivered audit document/hash.

`patch_block_logic` is the fifteenth public PLC write operation, with the same registration and
access gates; PLC reads stay contract `1.0`. The public operation name and closed request shape
are validated and authorized before binding, reads or normalization. A patch supplies a block
selector, expected hash, optional format (XML by default) and nonempty `edits` containing required
`oldText`/`newText` strings. Types retain full-document writes.

Preview planning and actual per-item patch preparation independently check the whole fresh
served-export hash before resolving anchors. For XML it selects
the authoritative `.xml` document through the shared `BlockBundleText` parser and resolves to
XML-only content, while companions and separator bytes remain protected by the hash. Source uses
the whole export. `PlcBlockLogicPatch` matches unique, non-overlapping original spans with CRLF/LF
equivalence, preserves unmatched characters and lone CR, chooses replacement terminators from the
matched span or original starting line, and rejects introduced bundle delimiter lines. Empty
replacement text is valid. It introduces no translation, working copy, export format or worker
method.

Successful actual preparation creates one internal `update_block_logic` request with explicit
format, full resolved content, original selector/hash and no edits. Invocation, typed decoding,
compilation tracking, verification and resolved audit input use it; public operation names and
`WriteRun.Items` retain the patch. Preview resolution/diffs remain separate. Allowed empty
replacements are not revalidated as public full replacements: Portal may reject the document.
A host preparation refusal is a NotSent/none failed item with no resolved audit input or read-back,
stopping the call and preserving the prefix. A dispatched worker refusal with valid `none` evidence
(for example a stale content hash) likewise enters neither supersession nor content read-back;
only successes and possible mutations become verification items.

Pure request validation retains create-then-content-update refusal and existing short/root path
normalization. An additional alias-equivalent earlier creation discovered during preparation is
refused at that item without a whole-batch inventory. Later items otherwise use current state and
earlier creations without `DependsOn` replanning. The importer, separate compile evidence, hashes
and no-replay policy retain their contracts. `PlcWritePayloadBudget`
applies the configured value and document budgets (60,000/180,000 by default) and omits whole values.
Worker resolution uses `PlcSoftwareLocator.FindUnique`, which considers every PLC including grouped
devices and fails `target_ambiguous` on several matches; the shared target resolvers make
`plc_read` content reads unique-PLC as well. The
[PLC operations summary](SupportedOperations/PLC_OPERATIONS_SUMMARY.md#plc-writes-plc_write) has the
operation fields and known limits.

The earlier token-bound tag and project-tree safety snapshots (PR 5 and PR 6) were removed with the
token core. Their live evidence remains historical; see the
[tag](SupportedOperations/PLC_OPERATIONS_SUMMARY.md#tag-safety-acceptance-boundary) and
[project-tree](SupportedOperations/PLC_OPERATIONS_SUMMARY.md#project-tree-safety-acceptance-boundary)
acceptance boundaries.

### Guarded write pipeline (foundation and lifecycle)

`TiaMcpServer/Safety/Pipeline/` holds the single-call write pipeline that replaced the token flow.
The six lifecycle tools, `network_write`, `plc_write`, `hmi_write`, `vci_write` and `library_write` use it. Network, PLC, HMI and VCI have no server
elicitation; lifecycle read-write confirms every actual call. A read-write `library_write` call confirms once when it includes global-library lifecycle.
The pipeline is a consistency and safety mechanism. Client-returned acceptance and mode policy
are recorded separately; client acceptance does not prove that a person saw the consequence.

`GuardedWriteResponseBudget` shares canonical sizing, diagnostic compaction, ordered whole-value
omission, trusted batch-status restoration and protected-core construction for PLC, Network, HMI
and VCI writes. Typed domain adapters retain their response records, omission priorities and guard
reserves. Network also retains its 512-character diagnostic cap and early batch pass. Admission
reserves every configure item's possible recovery value before binding. Omission metadata uses the
resolved per-call limit; incomplete delivery
can make root `success` false while execution statuses and verification truth remain unchanged.

`WriteExecution.RunAsync(domain, call)` owns the order and the safety rules. An
`IWriteDomain<TItem, TEffect, TVerification, TResponse>` supplies validation, target planning, guard
evaluation, the mutation, verification, and the response shape. Planning runs for previews,
prompting calls, or a domain whose `PlansBeforeApply(items)` returns true (the default).
All current domains opt out of nonprompting apply planning. The full-mode direct path runs
`PrepareDirectApplyAsync` under the binding lease. Lifecycle uses it for required admission
checks and policy guard decisions. Other domains use the default empty preparation and check
each item during execution. Direct preparations supply no planned effects or audit preconditions.

`TrustedWriteVerifier<TItem>` shares the completion/supersedence algorithm for PLC, Network, HMI, VCI and Library.
`IWriteVerificationPolicy<TItem>` supplies object keys, the read tool, read-back and
`MayHaveChanged(item,outcome)`. Its default retains the category/result rule below; PLC uses its
execution ledger. A successful item is `superseded` by a later attempted item's equal key or container key unless
that later failure was a precondition refusal with no result. A non-null failed-item result keeps
the possibility of mutation even for a normally precondition-only category such as `target_not_found`
(the HMI R1 case). Such a failure, or a later `engineering_rejected`, can supersede an earlier item;
the diagnostic says that final state is unverified. Otherwise,
a policy read-back runs for succeeded or failed items that have one; successful items without one
are `trusted`, and failed items without one have no entry. Skipped items have no entry.
`WriteVerification` contains `{success,operations,omission}` with per-entry
`{operationId,success,check,expected,actual,message}`; success is the conjunction of entries.

`PlcVerificationPolicy` uses execution-derived object/container keys and retains content re-export
hash read-back, excluding confirmed preparation/no-dispatch failures. It projects `tagState`
from a completed `update_tag` entry that the shared verifier marked `trusted`, and from a failed
`update_tag` whose execution evidence carries both tag states. The typed
worker snapshots come from the execution ledger and require no follow-up worker call. Differences
leave item status, verification success and root success intact. `PlcWriteDomain` maps shared
`contentHash` entries to its public content hash members. `NetworkVerificationPolicy` has no
read-back. Its configure key includes the case-normalized device name, interface path
names/positions and ordinal raw node ID; optional type
evidence does not change identity. Update/delete share the ordinal subnet key; a create has no
pre-call subnet key. `HmiVerificationPolicy` also has no read-back and uses flat effect keys as
described in §7a. `VciVerificationPolicy` has no read-back and uses one case-insensitive workspace
key, so a later attempted item can supersede any earlier success on that workspace.

Pipeline stages, in order:

1. **Validate** before any worker call: at least one operation, non-blank unique `operationId`s,
   and the domain's own validation. There is no agent confirmation list.
   Failure is `phase: error`.
2. **Bind.** The default strategy retains `RequireVerifiedWriteBindingAsync` and verifies promotion
   of the same project. An explicit lifecycle strategy prepares the exact source revision or permits
   genuinely unbound open/create; other lifecycle writes retain their active-source requirement.
   Input JSON cannot select that strategy. Stale revisions and continuity failures deny the call.
3. **Lease.** Everything that follows, including the audit append, runs in `RunUnderLeaseAsync`
   under the pinned snapshot; a refused lease is `binding_conflict`.
4. **Plan when required.** Previews, prompting calls and domains without an apply opt-out call
   `PlanAsync`, which returns one `ItemPlan` (effect, optional `DependsOn`, checked
   preconditions) per item, or fails the call (`target_not_found`, `target_ambiguous`, and so on).
   A count mismatch is a programming error and throws. Nonprompting PLC/Library apply skips
   descriptive planning and its guard evaluation.
5. **Guards and confirmation.** `EvaluateGuards` is pure. A `dryRun` stops as `phase: preview`
   without mutation or elicitation and reports guards even when they would block an actual call.
   Block guards refuse without prompting. Read-write lifecycle asks once for every actual call;
   full uses policy without server elicitation. After an accepted prompt, re-plan and re-evaluate
   under the same binding lease before dispatch: the TIA UI can edit while the prompt is visible.
6. **Prepare/mutate** sequentially. PLC prepares the current item; Library keeps adjacent native
   checks. The first item that does not succeed stops the call; later items are
   `skipped`. A domain that declares `DependsOn` re-plans that item just before its own mutation;
   HMI plans declare no dependencies and use their initial caller-order simulation; VCI leaves later
   same-workspace items unplanned and declares no `DependsOn`.
7. **Verify, compose, audit.** `VerifyAsync`, then `Compose`, then one audit record; the tool result
   carries the same canonical text that was audited. `isError` is true only for `error` and
   `blocked`; a write that ran and failed reports `success: false` under `applied`.

#### Guards and acknowledgement

A domain fires guards from the closed `WriteGuardCatalog`; severity comes from the catalog.
`info` guards become warnings. `acknowledge` guards are satisfied by accepted client elicitation in
read-write or mode policy in full. Every actual read-write lifecycle call asks once, including
info-only calls and calls without guards. Missing capability, decline, cancel, timeout, transport
failure, or acceptance without boolean `confirm:true` denies with `access_denied`. Block guards
stop mutation in every mode; dry runs report guards without mutation or prompting.
Network, PLC, HMI and VCI guard sets are built with `WriteGuardCatalog.NonInteractive`, so an acknowledge guard there fails at type initialisation; only lifecycle uses acknowledge.

A dry run reports `acknowledged:false` for acknowledge guards in read-write and `true` in full,
while guard audit satisfaction remains null and confirmation is `none/not_requested`. Info/block
guard acknowledgement is null. See the [seven lifecycle guards](SupportedOperations/PROJECT_OPERATIONS_SUMMARY.md#guards-and-confirmation).

#### Dependent items

For a call that plans, its descriptive items/guards are resolved before mutation. An item planned with
`DependsOn` is re-planned just before its own mutation, against state the earlier items changed.
`DecideLate` judges re-planned guards: any `block` guard stops the item with `guard_blocked`.
In read-write a newly discovered acknowledge-severity guard not covered by initial client
acceptance also stops the item; full satisfies that severity by policy. Lifecycle calls are
single-item. PLC actual apply instead resolves each current item after earlier mutations; preview
`DependsOn` remains descriptive. A re-planned guard identical to one already reported is reported once.
HMI simulates in-call dependencies during initial planning and does not enter this re-plan path.
VCI also stays out of this path: only the first item per workspace is planned, and dependents
execute without their own inventory or evidence guards.

#### Partial writes

There is no rollback. In a multi-item call, the failed item that was attempted carries the
`partial_write_no_rollback` guard and warning (`WriteExecution.PartialWriteMessage`). An item that
stopped the call before its own mutation (a failed re-plan or late guard) gets a separate "not
mutated" warning that says only earlier items stay applied. A single-item call and a first-item
failure before mutation add neither. `IWriteDomain.MayHaveMutated(item,result)` can supply explicit
execution evidence; its null default preserves the old category/projected-outcome rule for other
domains. PLC evidence takes precedence over that heuristic; unexpected exceptions retain the
conservative pre-await mutation mark.

#### Audit stream

Every entered guarded call, in every phase, appends exactly one record to `writes-yyyy-MM-dd.jsonl` (UTC date,
UTF-8 without a BOM). The legacy write audit stream was retired. The record has
`recordKind: "write"` and `recordVersion: 2`, and holds the tool, contract version, access mode,
project path, the pinned binding, the requested operations, the phase, the response text and its
`sha256:` hash, every fired guard, and per item the target, checked preconditions, status, failure,
warnings, and duration. Call-level `confirmation.by` is `client`, `policy`, or `none`; outcomes include
`confirmed`, `declined`, `unconfirmed`, `cancelled`, `unsupported`, `timed_out`, `failed`, and `not_requested`.
`client` records the MCP response and does not establish that a person saw the form. Accepted
elicitation guard satisfaction is `client`, including when a fresh check then refuses stale state;
full apply satisfaction is `policy`. Dry runs and blocks before confirmation record
`none/not_requested` and null guard satisfaction. Validation and binding rejections are audited
outside the lease.

The optional domain audit hook adds conditional `items[].resolvedOperation` for an attempted PLC
patch, without changing audit version 2. `requestedOperations` retains the original public patch
and edits. Immediately before invoking the worker, the domain captures the exact full normalized
`update_block_logic` request selected for that attempt, including content, explicit format, selector
and original hash. This input remains recorded for worker rejection, transport failure and
`NotSent` dispatch evidence; it is not evidence that dispatch or application occurred. Previews,
host preparation refusals before invocation and skipped items have no resolved member. The audit
input is not abbreviated or budgeted by the public-response limits.

An exception after the lease starts is audited as an `error` record and then rethrown unchanged.
If live apply was interrupted, the record includes the collected batch outcomes, the failed
current item, skipped remaining items, and the same partial-write warnings as an ordinary failure.
Exceptions during verification or response composition preserve an already completed batch.
Caller cancellation propagates after auditing known mutation outcomes. A cancelled call is not
proof that nothing changed; inspect current state and retained audit evidence before any retry.
The recorded error response comes from the pipeline's own report, without calling the domain
again. A failed append is reported on stderr and never hides the write result.

#### Content hash

`plc_read` returns `contentHash` on complete succeeded content values: `xml:sha256:<hex>` or
`source:sha256:<hex>` over exact served text (`ContentHashes.Compute`). It is null for
`withDependencies`; oversized values are omitted whole and supply no hash in that response. This
delivery limit does not prohibit a write with a valid hash from a complete same-format export.

Actual replacement checks the fresh worker export through Contracts `ContentHashRules`; patch
preparation also checks its fresh export before anchors. Malformed/wrong-format hashes are
`validation_error`; mismatches are `state_changed`. An empty fresh export is unavailable concurrency
evidence and fails `worker_operation_failed` before import, even when its empty-text hash matches.
Expected current-state preparation refusals
fail that ordered item; public request validation still precedes execution. XML patch hashes protect
the whole bundle, including companions/separators, while anchors/preview diffs address its
authoritative XML. Submitted replacement content cannot predict the next export hash.

## 9. Diagnostics

`tia-mcp doctor` runs the environment diagnostic pipeline without starting the
MCP host. It supports text or JSON output and reports the resolved access mode.
The command accepts the same access-mode options as normal startup, in addition
to `TIA_MCP_ACCESS_MODE`.

Doctor never attaches to TIA Portal or opens a project. Its project-binding check
validates an absolute, existing file with an extension that `--project` accepts, but
reports a warning because no live project match was inspected. Its installation check uses
the same candidate list as the worker and names a second complete installation when there
is one. Its process check uses the Windows process list: one detected process can pass
that process-only check, while multiple processes produce a Warning. An unbound project
check is a Warning in every mode with remediation naming `bind_project`. Invalid paths
remain failures. These diagnostics prevent an absent path or ambiguous process set from
being reported as fully ready without turning Doctor into an Openness client.

## 10. Testing

`TiaMcpServer.Tests` links selected host and worker source files directly into
the test assembly, allowing policy, parsing, tool metadata, PLC and network
catalog/invoker behavior, diagnostics, and IPC behavior to be tested on .NET 10 without a
live TIA Portal installation. `TiaMcpServer.FakeWorker` covers the linked-source network
requests and forwarded worker methods without a live TIA Portal installation.

The logic of the setup window is linked into `TiaMcpServer.Tests` too and reads the JSON of the real
commands. `scripts/verify-setup-window.ps1` operates the window itself on Windows CI, and
`scripts/verify-installer.ps1` installs, updates and uninstalls the program there.

`TiaMcpServer.FakeWorker` exercises persistent transport behavior. Fake service
implementations isolate filesystem, registry, process, identity, and diagnostic
checks.

The read-only test suite covers:

- CLI and environment resolution;
- malformed-configuration behavior;
- operation-catalog classifications and deny-by-default behavior;
- host and worker authorization;
- conditional tool surfaces;
- doctor output and CLI parity;
- the output contract of every registered tool (§7a).

Rejection of the retired `confirm` and `acknowledge` arguments is covered by the
Network, PLC and HMI guarded-write MCP tests and `McpToolSchemaTests`, not by the read-only suite.

Lifecycle regressions cover read-write/full binding preparation and stale-revision
refusal, all seven guards, mode-derived guard satisfaction, client elicitation outcomes, post-prompt
state changes, typed attempted failures and verification, canonical audit provenance, and removal
of public token inputs. Production-surface protocol tests distinguish actual applied lifecycle
calls from dry-run previews. Network tests cover zero elicitation, exact binding, sparse partial
outcomes and complete-envelope omission. `plc_write` tests cover the planner overlay and every
guard, the content-hash check, dependent items, superseded verification, the payload budget, and
worker preconditions against test-only Siemens object graphs.

Manual integration testing with a live TIA Portal remains necessary to validate
Siemens-specific attachment, confirmation, project-path, packaging, and worker
launch behavior.

Earlier delivery phases used separately authorized, task-specific live acceptance procedures.
Those legacy procedures and their source-inspection tests were removed after their durable
evidence and limitations were recorded under `docs/superpowers/acceptance/reports/` and the
relevant operation references. Their removal does not upgrade offline, stub, or FakeWorker results
to live acceptance. Any future TIA Portal qualification requires a newly reviewed procedure,
separate authorization, and a durable acceptance record.

## 11. Keeping this document current

Update this document when tool registration, operation classification, access
modes, worker launch arguments, binding rules, or write-safety behavior changes.
The architecture must describe the explicitly registered runtime surface, not
only the set of decorated tool classes present in the assembly.

When a change reverses or narrows a recorded decision, add an ADR that supersedes it in the same PR and update the affected sections here; do not edit the old ADR's body.
