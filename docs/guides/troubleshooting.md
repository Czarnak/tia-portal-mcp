# Troubleshooting

Common failures and their causes, plus TIA Portal V21 behaviors verified against a real
installation that are surprising but expected.

## Troubleshooting

- `System.Runtime.Remoting.RemotingException` / `TypeLoadException` in .NET 10: Siemens Openness must run in the net48 worker. Rebuild the solution and make sure the host output contains `openness-worker\TiaMcpServer.OpennessWorker.exe`.
- Openness DLL not found: verify TIA Portal V21 or V21.1 is installed with the Openness option. The default folders of both versions are found without configuration. For another install path, set `TiaPortalLocation` to the installation root. See [TIA Portal discovery](installation.md#tia-portal-discovery).
- Build uses `ref/` on a developer machine: verify `TiaPortalV21Dir` points to the `PublicAPI\V21\net48` folder of the local V21 or V21.1 installation, or force local references with `/p:UseTiaPortalReferenceStubs=false`.
- No running TIA Portal instance: start TIA Portal V21 or V21.1 before calling tools that attach to the current project. If it is already running, see [V21 and V21.1 selection](#v21-and-v211-selection).
- `worker_timeout`: the worker exceeded the configured request limit (five minutes by default). See [worker timeout](mcp-client-configuration.md#worker-timeout) to raise it and allow client-side headroom. A timed-out mutation's outcome can be unknown; inspect the current project and lifecycle/write audit before retrying.
- Access denied or attach failure: confirm the Windows user belongs to the `Siemens TIA Openness` user group, then sign out and back in.
- `dotnet` selects the wrong SDK: install a stable .NET 10 SDK (`10.0.400` or newer in the .NET 10 feature bands), or update `global.json` to a locally installed stable .NET 10 feature band.
- `get_block_content` on an S7-300/S7-400 CPU returns a warning that the s7dcl rung text is unavailable: expected. Those CPU families do not support Siemens document export at all. The Simatic ML XML document is exported by a separate API and is present, so the payload is complete for reading and for `update_block_logic`; only the supplementary human-readable rung text is missing.
- `get_block_content` or `get_type_content` returns `status:omitted` with `reason:"resultExceededItemCharLimit"`: the export is larger than the value budget (60,000 characters by default), so it has no `contentHash` and cannot be updated. Restart the server with `--max-item-chars` (or `TIA_MCP_MAX_ITEM_CHARS`) at or above the reported `originalChars`, raise `--max-document-chars` above that with headroom, and read the block in its own call. See [response size limits](mcp-client-configuration.md#response-size-limits).

### V21 and V21.1 selection

[TIA Portal discovery](installation.md#tia-portal-discovery) explains the search order and both
variables. Restart the MCP server after you change a variable.

- Leftover `Portal V21` folder next to V21.1: the server skips the folder when its `PublicAPI\V21\net48` lacks `Siemens.Engineering.Base.dll` or `Siemens.Engineering.Step7.dll`, and uses V21.1. If both files are still there, the server selects the leftover folder. Set `TiaPortalLocation` to the V21.1 installation root.
- Both versions installed, but the wrong Portal processes are visible: the server uses V21 by default and sees only the processes of the installation it uses. A running V21.1 Portal is then missing from the `bind_project` candidates, or a call fails with `No running TIA Portal V21 or V21.1 instance found. Please start TIA Portal before using the MCP server.` Doctor names the other installation with `is also complete, but only Portal processes of the selected installation are visible`. Its process check uses the Windows process list, so it can pass anyway. Set `TiaPortalLocation` to the installation you work with, and clear `TiaPortalV21Dir` if it is set.
- `TiaPortalV21Dir` points at `PublicAPI\V21.1\net48`: that folder holds Openness version 21.1.0.0. Doctor fails with `Openness assemblies in <folder> have version 21.1.0.0, but 21.0.0.0 is required.` The worker fails with `The TIA Portal Openness assembly in '<folder>' does not match the requested one`. Set the variable to the `PublicAPI\V21\net48` folder of the same installation, or clear it.

### Saving a V21 project in V21.1

`save_project` fails and Portal reports that saving "would change the minimum required version from
TIA Portal V21 to TIA Portal V21.1". The `.ap21` file is unchanged. Portal suggests
`ProjectSaveMode.SaveAsNewVersion`, which this server does not offer. Call `save_project_as` to write
an `.ap21_1` copy with your changes, or make the changes in V21. V21 cannot open the copy.

### Portal closes during a VCI read

In one V21.1 project, `vci_read` `list_workspaces` ended the Portal process because Portal could not
resolve a stored mapping. The call returns `portal_lost`. Save the project before the first VCI call. If
Portal closes, do not repeat the call on that project; check its workspaces in the TIA Portal UI.

### Bound-project failures

- `binding_conflict` on a content read, write or compile: there is no verified project binding. Content tools are gated on the verified binding and may also read Portal-scope global libraries of the bound Portal; with no verified binding (a configured `--project` is grounded by status first) they fail closed with `binding_conflict`; call `bind_project` first. After path, PID or generation drift, call `bind_project` with `forceRebind:true`.

### Hardware pagination cursor failures

- `invalid_cursor`: the cursor is malformed, has an unsupported shape/version, failed signature validation, or came from a previous MCP host process. Host restarts intentionally invalidate every hardware cursor. Start again without the cursor.
- `cursor_filter_mismatch`: `deviceName`, `plcName`, `includeIoDetails`, or `includeTagMatches` changed. Retry the unchanged request at the same cursor, or start a new sequence with the new fields; never combine the old cursor with changed fields.
- `cursor_binding_mismatch`: the host binding/path changed, or the live worker session changed. Confirm the current project and start a new sequence.
- `cursor_snapshot_mismatch`: matching devices/subnets or their stable order changed. Start a new sequence against the new project snapshot.
- `cursor_out_of_range`: the saved combined offset is no longer valid. Start a new sequence.
- `protocol_error`: the worker response omitted its authoritative session identity or returned malformed/incoherent page evidence. Do not use the page; inspect host/worker diagnostics before starting over.

An omitted hardware page has not advanced. For `hardwarePageDiagnosticsExceededItemCharLimit` or
`hardwarePageEntityExceededItemCharLimit`, retry the unchanged request at the same cursor, or
start a new sequence with narrower filters or fewer detail options. A page may contain fewer
entities than `pageSize` because the host keeps only the largest complete canonical prefix at or
below 60,000 characters; continue until `nextCursor` is absent. The independent response budget (180,000 characters by default)
can also omit a complete page, so place large hardware reads in their own call.

## Verified TIA Portal V21 behavior

The Phase 5 acceptance record documents the verified recovery guidance for these previously
problematic paths. Multi-document `update_block_logic` round trips are verified: submit the
exported SIMATIC ML document bundle through `plc_write` with its `expectedContentHash`, expect one import followed by compile
and re-export verification, and treat a structural/unsafe-document rejection as a no-change result.
An edited bundle is likewise compiled and re-exported. Do not automatically retry a write with an
uncertain worker outcome; inspect the current block instead.

SCL `create_block` calls are verified: the generated SCL source contains a non-empty compile unit,
the requested block resolves at its requested path, and `compile_check` confirms it compiles. The
same guarded `plc_write` flow applies to SCL and GlobalDB block creation.

S7-300/S7-400 block reads are verified against a CPU 314C-2 PN/DP (`6ES7 314-6EH04-0AB0/V3.3`).
`PlcBlock.ExportAsDocuments` is rejected outright by those CPU families, but `PlcBlock.Export`
produces the authoritative Simatic ML XML for GlobalDB, InstanceDB, STL FC and LAD FC blocks on the
same CPU. `get_block_content` therefore succeeds with `format=xml` and carries one warning naming
the missing document package. `format=source` remains restricted to global data blocks and
SCL-language FB/FC/OB.

`save_project_as` with `rebind: false` is rejected up front with a `validation_error` response,
before Siemens `SaveAs` dispatch. Guarded lifecycle rejections are audited. `rebind: true` is required;
see the [lifecycle reference](../SupportedOperations/PROJECT_OPERATIONS_SUMMARY.md#lifecycle-operations).
A supported SaveAs rebinds both host and worker to the
worker-reported copied project path; verify it with a subsequent status or read call.

## Guarded lifecycle failures

- Local `unsupported_capability`: local sessions support adoption, open, basic status, content
  reads and writes, compile and `save_project`; standalone-only create/save-as/archive/close
  remain unavailable, even in full or a dry run. Do not use generic `close_project` to clean up a local session.
- Invalid local selector: use the observed typed `.amc21` or `.amc21_1` owner path for
  bind/status/startup; an existing file-only `.als21` or `.als21_1` path belongs to
  `open_project`. Inventory directories and guessed filename relationships cannot resolve an
  owner or its opener provenance.
- `local_session_requires_terminal_operation`: a different open would replace a worker-owned
  local source. It blocks even when clean and with force/full. Preserve it until a separately
  authorized supported terminal operation is available.
- `local_session_source_preservation_unproved` or ambiguous owner/headless refusal: preservation
  or exact duplicate identity is unproved. Inspect exact Portal/AMC state and retain a UI/client;
  do not override, dispose a sole headless owner or reconstruct ALS provenance.
- Offline ALS opening can show a Siemens/TIA connection dialog. Both scoped read-write opens
  completed after operator dismissal; the original noninteractive checks failed. The MCP
  confirmation prompt is separate. Inspect the target before another request after a timeout
  or unresolved dialog; full policy confirmation does not guarantee no vendor dialog.
- Generic Project Server inventory failure is not typed proof of unavailability/authentication
  failure. A healthy local status does not prove remote connectivity or session mode; explicit
  endpoint observations cannot populate the currently unjoined active remote identity.

- `access_denied` naming elicitation: every actual lifecycle call in read-write requires one form
  acceptance with boolean `confirm:true`, even with no guards or only info guards. Decline, cancel,
  timeout, unsupported capability, or transport failure blocks mutation. Use a supporting client;
  full runs lifecycle under policy without server elicitation. Audit `confirmation.by:client` records
  the MCP client's response, not a verified human decision; it does not prove that a person saw the
  form. An `accept` without `confirm:true` is recorded as `unconfirmed`, not `declined`. If no form
  appeared, check the client's elicitation/permission behavior before retrying.
- `guard_blocked`: inspect `guards`. An existing create/save-as destination, archive inside the
  project folder, or forced close of a modified worker-owned source blocks in every mode. A dirty
  no-save close fires the acknowledge-severity `discards_unsaved_changes` guard, satisfied by client
  acceptance in read-write or policy in full. A dry run shows the guard without mutation or prompting.
- `binding_conflict` or changed-state refusal after a prompt: the target or prepared revision
  changed. Inspect current project identity/state and submit a new intentional call.
- `portal_lost`: the worker lost its TIA Portal connection. This category is shared
  across domains when a fatal Openness exception reaches the execution boundary,
  or an escaping engineering error follows an unexpected Portal disposal observed
  during that execution. Ordinary engineering errors keep `worker_operation_failed`;
  error message text alone does not establish Portal loss.
  Inspect the Portal and any attempted mutation, restart/reopen the intended target
  as needed, then explicitly `bind_project` before resuming content access. Binding
  evidence and old cursors are invalidated; the failed request is never replayed.
  Existing typed post-mutation failures and cleanup warnings can retain their own
  categories, so inspect their outcome evidence too. The B-16/Q3 change has a
  [verification report](../superpowers/acceptance/reports/2026-10-20-b16-q3-worker-portal-loss-live-verification.md)
  covering scoped Network, PLC, VCI and local-session interruption/recovery evidence.
  Candidate `e804e6f` exposed two HMI gaps: locator errors can retain
  `worker_operation_failed` after disposal and delay host invalidation; fresh HMI
  reads after Portal recovery can fail on a disposed cached project. A worker
  restart followed by explicit rebinding restored HMI reads in the recorded run.
  Offline fixes on 2026-10-20 preserve strict-discovery exceptions and evict the
  locator cache on a different root handle without comparing the old native proxy.
  Installed `2fb5e9a` passed the scoped HMI read retest: `portal_lost`, immediate
  old-cursor rejection and fresh reads after Portal restart/reopen and explicit
  binding, with the same worker process throughout. This is one fixture and
  interruption timing; broader fault locations and native write interruptions
  remain untested.
  The maintainer accepted B-16/Q3 live testing as finished within the documented
  scope on 2026-10-20, retaining those limits.
- `success:false` with `error:null` and MCP `isError:false`: dispatch or verification was
  attempted. Read the typed `result` and `verification` failures; a successful mutation can
  precede failed verification. After timeout, crash, disconnect, or uncertain mutation, inspect
  the project and destination artifacts before retrying. Lifecycle writes are never replayed
  automatically.

The former lifecycle agent confirmation array and the public `confirm` and safety-token inputs are removed.
Network now uses `dryRun:true` for preview and executes by default, without server elicitation, as does `plc_write`; no tool uses safety tokens. Removed Network root inputs fail before entry with the tool's canonical document (`validation_error`, `isError:true`) and no audit record. Entered denials are canonical and audited once; inspect typed partial/verification/omission outcomes before retry. The removed startup switch fails with:

```text
--confirm-with-user was removed. Confirmation follows the access mode: read-write asks for every lifecycle call; use --access-mode full to run lifecycle tools without prompts.
```

Use `bind_project` to adopt or switch to an already-open project; a different configured or
previously bound path requires `forceRebind:true`. No request implicitly opens a project: only
`open_project` and `create_project` can open one. TIA's Openness access dialog may appear on
reattachment and requires a human answer; it is separate from lifecycle elicitation. Worker
ownership is lost across detach. Read-only never opens, creates, saves or closes, but explicit
binding can switch its session. Doctor's unbound-session Warning names `bind_project` as remediation.
Project-tree `cursor_binding_mismatch` means the binding ID/revision changed; start a cursor-free
browse, including after returning to the original path.

The [2026-10-03 live report](../superpowers/acceptance/reports/2026-10-03-lifecycle-tiers-bind-project-live-validation.md)
replaces the valid older 2026-10-01 lifecycle evidence for this candidate. All three functional
groups passed, including read-write confirmation refusals and full policy audit provenance. The
maintainer reported no new TIA dialog in read-only, completing the separate human observation. Offline/FakeWorker checks
and programmatic acceptance do not prove that a human saw a dialog or establish hardware acceptance.
