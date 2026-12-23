# Improvement Log — tia-portal-mcp

Engineering follow-ups for this project, started 2026-07-15. The priority index follows the
[roadmap](../ROADMAP.md). The detailed notes below it stay grouped by topic so that related
observations and their evidence remain together. Completed entries appear at the end.
History lives in the ADRs, the acceptance reports and the archive tag; see
[the documentation map](README.md). Workstream C follow-up merge identities and verification
are recorded in the [orchestration ledger](https://github.com/Czarnak/tia-portal-mcp/blob/docs-archive-2026-10-30/docs/superpowers/plans/2026-10-24-workstream-c-followups-orchestration.md).
An accepted implementation does not establish unexecuted native or plant acceptance.

## Priority index

Follow the numbered order within each milestone. An entry can point to just one finding in a
larger section. Other observations in that section keep their existing scope and evidence limits.

### M1 · Write reliability

1. [#300](https://github.com/Czarnak/tia-portal-mcp/issues/300) — fixed in [PR #308](https://github.com/Czarnak/tia-portal-mcp/pull/308): later preview items and duplicate checks account for deleted type groups.
2. [Block import](#completed-portal-loss-during-block-import-2026-12-16) — fixed Portal-loss reporting and binding invalidation. Live verification remains open.
3. [#301](https://github.com/Czarnak/tia-portal-mcp/issues/301) — fixed in [PR #310](https://github.com/Czarnak/tia-portal-mcp/pull/310): type read-back is retained when a later group creation fails.
4. [HMI and Network](#completed-superseded-writes-with-an-unreadable-name-2026-12-22) — fixed superseded writes that stayed `trusted` when a resulting name was unavailable. Offline coverage only.
5. [Partial tag updates](#completed-partial-update_tag-failures-2026-12-22) — fixed: a failed `update_tag` lists the properties already applied. Verified live, except for an unsupported flag.
6. [Lifecycle preview (O3)](#open-hmi_read-follow-ups-2026-10-12) — surface the existing open project in `open_project` previews.
7. [Delete previews](#open-usage-evidence-in-delete-previews-issue-271-2026-12-11) — extend usage evidence across PLC, Network and Library objects.
8. [PLC block test review](#open-plc-block-test-review-follow-ups-2026-12-24) — write guards that no test protects, and an apostrophe case that can hide a second declaration.

The two type-group issues are code-review findings from [PR #299](https://github.com/Czarnak/tia-portal-mcp/pull/299).
Neither has a recorded live reproduction.

### M2 · TIA Portal V21.1

1. [#290](https://github.com/Czarnak/tia-portal-mcp/issues/290) — V21.1 installations are found by `doctor` and the server without a manual path override. Implemented and verified live.
2. V21.1 Openness and project compatibility were [verified live](#open-tia-portal-v211-follow-ups-2026-12-23), except Multiuser. A [regression check on V21](superpowers/acceptance/reports/2026-12-23-tia-portal-v21-regression-check.md) passed with the same exception.

### M3 · PLC content accessibility

1. [#291](https://github.com/Czarnak/tia-portal-mcp/issues/291) — address vendor type names containing `/`. The limitation could be in path parsing or native access.
2. [#292](https://github.com/Czarnak/tia-portal-mcp/issues/292) — read LAD/FBD documents without the larger SimaticML payload.
3. Reassess [paged reads](#open-large-plc-block-follow-ups-issue-127-2026-10-15) against any remaining client or response limits.

### M4 · Diagnostics and operational reliability

1. [HMI validation (O6)](#open-hmi_read-follow-ups-2026-10-12) — unexplained slowdown and worker crash.
2. [Library-instance refusals](#open-library_write-follow-ups-2026-11-08) — whether modal dialogs block unattended writes.
3. [#293](#completed-diagnosis-address-messages-in-hardware-reads-2026-12-17) — fixed noisy diagnostic-address messages in `read_hardware_config`.
4. [Per-item read validation](#open-per-item-read-validation-in-the-other-batch-read-tools-2026-12-09) — HMI, Library, Network and VCI.
5. [PLC exporters](#open-plc_write-native-rejections-follow-ups-2026-10-26) — native error details.
6. [Import compile diagnostics](#open-import-compile-diagnostics-follow-ups-issue-268-2026-12-11) — target attribution and truncation.
7. [Author metadata](#open-author-metadata-input-caps-across-all-object-kinds-2026-11-09) — remaining input paths.
8. Network read completeness and size — [tag-match evidence](#open-json-contract-phase-1b-follow-ups) and [device-scoped results](#open-network_write-live-defect-follow-ups-2026-10-05).

### M5 · Performance

Use measurements to judge the benefit of each change.

1. [Repeated type exports after writes](#open-remove-the-second-type-content-export-after-write).
2. [Repeated HMI traversal (O1)](#open-hmi_read-follow-ups-2026-10-12).
3. [Shared compilation across PLC selector aliases](#open-shared-source-compilation-follow-ups-issue-238).
4. [Library listing](#open-library_read-follow-ups-2026-11-06) and [preview cost](#open-library_write-follow-ups-2026-11-08).
5. [Project-tree resolution](#open-deeper-project-tree-resolver-optimization-issue-32-follow-up).
6. [VCI throughput](#open-vci-follow-ups-2026-10-16).

### M6–M11 · Engineering capabilities

| Milestone                                                                         | Working order, highest priority first                                                                                                                                                              |
| --------------------------------------------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| M6 · Hardware and Network                                                         | [Public IO-system editing](#open-network-phase-5-public-io-system-editing) → topology → communication connections → advanced device and module configuration                                       |
| M7 · [Unified HMI](#open-hmi_read-follow-ups-2026-10-12)                          | Connection editing → tag binding and acknowledgment → alarm text and parameters → object and import/export coverage                                                                                |
| M8 · Libraries                                                                    | [Read access](#open-library_read-follow-ups-2026-11-06) → [metadata](#open-library_write-follow-ups-2026-11-08) → master-copy operations → updating type instances                                 |
| M9 · [Multiuser and Project Server](#open-multiuser-successor-operations)         | [Local-session identity](#open-reliable-local-session-distinction-for-one-server-project-2026-10-07) → session state and markings → locking and mark changes → discard and commit → server changes |
| M10 · [VCI](#open-vci-follow-ups-2026-10-16)                                      | Export and recovery reliability → workspace connections, groups and settings → additional object scopes → local sessions                                                                           |
| M11 · [Organization blocks](#open-create_block-ob-follow-ups-issue-75-2026-10-09) | Event parameters and triggers → numbering → remaining OB classes subject to IO prerequisites                                                                                                       |

### Outside the milestone sequence

- **Ongoing maintenance** covers CI and coverage, Linux support, test isolation and runtime,
  internal duplication, minor contract fixes, documentation and skill maintenance.
- **[#224](https://github.com/Czarnak/tia-portal-mcp/issues/224)** is considered addressed by
  `patch_block_logic` and preview reuse. The issue remains open for reporter feedback and can
  close if none arrives. No extra measurements are required for release. File-backed working
  copies remain deferred.
- **[#252](https://github.com/Czarnak/tia-portal-mcp/issues/252)** remains deferred, including
  download and RUN/STOP for PLCSIM and physical PLCs.

## Open: usage evidence in delete previews (issue #271, 2026-12-11)

Done for `plc_write delete_type` in issue #271. The preview resolves the type from the caller's
`typePath` with the apply resolver and reads its `CrossReferenceService`. `hmi_write` tag deletes already do the same
(`hmi_deletes_referenced_tag`). The other deletes do not yet show usage in their preview:

- **`plc_write`**: `delete_block`, `delete_block_group` (each block inside), `delete_tag_table`
  (each tag and user constant inside), `delete_tag`, `delete_user_constant`. Use the `delete_type`
  pattern: the worker resolves the operation's own path with its apply resolver, so the preview and
  apply lookups cannot drift.
- **`network_write`**: `delete_subnet`. First check whether `CrossReferenceService` reports subnet
  users; if it does not, the connected nodes are the usage evidence.
- **`library_write`**: `delete_type`, `delete_type_version`, `delete_master_copy`, `delete_folder`
  report blocking instances, not where an instance is used in the project. Library UDTs have no
  `plc_write` path, so the `typePath` route does not apply to them. Their only route is a
  `browse_project_tree` selector sent to the existing `read_cross_references` worker method.
- **Shared limits**: cap the cross-reference queries per call, as `HmiWritePlanner.MaxReferenceQueries`
  does, and mark the preview incomplete rather than treating unread usage as unused.
- **Which references count**: probe each object kind first. For a UDT, an FB interface member is
  reported as `UsedBy` but a global DB member and a nested UDT member as `TypeInstance`; the HMI
  rule (`UsedBy` only) would miss them.

## Open: remove the second type-content export after write

`create_type` and `update_type_content` export once in the worker to observe the import
postcondition and again for the host's ordered write verification. Investigate reusing the first
export when the execution ledger proves later items could not have changed that target. Preserve
verification of possible mutations and fresh read-back when an earlier export cannot establish
the final state.

## Open: import compile diagnostics follow-ups (issue #268, 2026-12-11)

Import outcomes tag compile rows by tree shape ([ADR-0030](adr/0030-import-compile-diagnostics-owner-and-exposure.md)).
Two shapes are live-verified: the PLC node at the root, and a device node above it (PC-based
controller). Unrecognized shapes leave rows untagged with null counts.

- **Unprobed label shapes.** Software-unit targets (always untagged today), localized Portal UI
  labels, F-blocks under the safety nodes, and reports covering several PLCs.
- **Truncated walks.** Past 200 messages or the text limits the walk stops in tree order, so target
  rows after that point are lost and the counts become null. Add target-priority traversal if this
  shows up in practice.

## Open: per-item read validation in the other batch read tools (2026-12-09)

`plc_read` now fails an item with an invalid field (format, inapplicable/missing/blank field) as a
per-item `validation_error` and runs the other items (issue #267). `hmi_read`, `library_read`,
`network_read` and `vci_read` still reject the whole call for such an error, although their tool
descriptions say reads run independently: each passes a catalog `ValidateRead` that collects item
field errors into one root error to the shared `BatchReadTool.RunAsync` gate.

- **Standardise the split.** Keep the call-level gate to count, operationId envelope and a known
  operation of the right direction; move item field rules into a per-item check run in the tool's
  execute delegate, as `PlcOperationCatalog.ValidateReadItem` does. `LibraryWorkerInvoker` already
  repeats `LibraryReadCatalog.Check` per item, so library mainly needs its call-level gate narrowed.
- **Re-pin the tests** that assert whole-call rejection for item field errors (for example
  `HmiOperationCatalogTests`, `LibraryReadToolsTests`, `NetworkIntrospectionContractTests`).

## Open: PR6 lifecycle native follow-ups (2026-12-05)

The [PR6 acceptance matrix](superpowers/acceptance/reports/2026-12-05-pr6-write-milestone-acceptance.md)
records the installed-reference tests for both standalone modes, the authorized local session, all
22 Library writes, and the paired measurements. Archive restoration, dirty borrowed-source
replacement, and an accepted read-write ALS opener are outside the tested scope. Existing broader
Library follow-ups are listed below. Keep new raw captures in the private working area.

## Open: Linux test support follow-ups (2026-11-29)

From [ADR-0022](adr/0022-windows-path-semantics-off-windows.md). The default suite is green on
Linux with 33 skips; these could become platform-neutral later:

- Registry-sourced installation tests (`OpennessAssembliesCheckTests`, `TiaPortalInstallationCheckTests`,
  six tests) inject a fake registry, but `TiaPortalInstallationLocator` reads it only when
  `OperatingSystem.IsWindows()`. Moving that guard into `RegistryService` would let them run everywhere.
- `OpennessGroupCheckTests.FirstMappedSid_*` call `WindowsIdentityService` directly; an injected
  SID translator would make them platform-neutral.
- `WindowsPathParityTests` run only on Windows CI. Any divergence it reports is fixed in
  `WindowsPathEmulation`, never by changing the BCL expectation.

## Open: library_read follow-ups (2026-11-06)

Found while building and live-accepting [`library_read`](SupportedOperations/LIBRARY_OPERATIONS_SUMMARY.md)
([ADR-0015](adr/0015-portal-scope-reads-under-binding-gate.md),
[live report](superpowers/acceptance/reports/2026-11-06-library-read-live-verification.md)). The
following remain open.

**Read surface**

- **Unbound global reads.** Global reads need a verified binding today, like every content tool. Reading
  global libraries with no project open needs its own decision (a Portal selector or a Portal-only route) and
  would revisit ADR-0015.
- **Local-session project-library reads.** They are refused with `unsupported_capability` and need a
  separate probe. The reference stub declares `ProjectLibrary` on `Project`, but real V21 declares it on
  `ProjectBase`; move it when this lands.
- **Strict item member casing (repo-wide).** Item member names in every batch tool are matched
  case-insensitively by the SDK item deserializer; only unknown names and miscased root keys are
  rejected. Consider strict item member casing across all batch tools.
- **Not live-verified.** A local session; a rebind cursor (`cursor_binding_mismatch`); a library closed,
  changed, or a Portal lost between pages; duplicate global library names (`target_ambiguous`). All are
  covered offline only.
- **`list_global_libraries` cost.** Each page re-reads every opened library's path for each info row
  (rows times opened libraries native reads). Compute canonical paths once per page if this becomes slow.
- **Disposed `GlobalLibraryInfo`.** A disposed info fails the whole item rather than one "no longer
  exists" row. Add per-row liveness if live evidence shows infos can be disposed.

## Open: library_write follow-ups (2026-11-08)

[`library_write`](SupportedOperations/LIBRARY_OPERATIONS_SUMMARY.md#writes-library_write) delivers 20
lifecycle, folder, master-copy and versioned FB/FC/PLC UDT operations. [ADR-0016](adr/0016-library-write-staging-and-lifecycle-prompt.md)
records staging/lifecycle confirmation; [ADR-0017](adr/0017-library-writes-apply-without-planning.md)
records conditional planning and type conversion. The original [live report](superpowers/acceptance/reports/2026-11-07-library-write-live-verification.md)
qualifies the first 12 operations; the [type report](superpowers/acceptance/reports/2026-11-08-library-types-live-verification.md)
records scoped conversion/content-version/default, synchronization, placement, deletion, discard and corrected
global deletion-preview cases; see the report for exact limits.

The type slice supplies name/GUID and number/GUID selectors, transactional plain-object conversion,
operation-owned SimaticML staging and hash checks for content version creation, guarded release numbering,
default receipts and resolved-identity supersession. `replaceInWork` makes replacement explicit; no edit
operation is exposed. Only previews and prompting calls plan; native apply owns its target refusals and
delete decisions. The old contribution's broad collision/unsaved/read-only guards and verify RPC were not ported.

Remaining work:

- Adopt `PlansBeforeApply` in other write domains only after their own adjacent checks, receipts and
  acknowledge-guard requirements are established.
- Batch library planning calls if measured timing justifies it; there is one Observe call per preview item.
- Consider an optional `keepDefault`; current release/synchronize return before/after and never restore the
  previous default. Callers can add `set_default_type_version` explicitly.
- Consider requiring a dry run before any delete. This PR leaves preview optional and lets Portal decide
  apply-time deletion; preview observations are sequential and non-atomic.
- Measure whether an unattended `plc_write` blocks behind Portal's library-instance refusal dialog. InWork
  instance content replacement and InWork block or mixed nested-group deletion showed `0026:000074` (then
  `0080:000028` for groups) in both the [native matrix](superpowers/acceptance/reports/2026-11-28-plc-native-write-behavior.md)
  and the [public-tool run](superpowers/acceptance/reports/2026-11-28-plc-native-authority-candidate-verification.md).
  The dialog raises no Openness `Confirmation` event, and both runs had a person dismiss it, so whether the
  native call returns before acknowledgement was not recorded. If it waits, an unattended call holds the worker
  until the request timeout, the worker restarts and the binding is invalidated. Record the native return time
  relative to dismissal; a demonstrated hang is the silent-failure evidence [ADR-0021](adr/0021-native-evidence-before-write-guards.md)
  accepts for a scoped guard.
- The [public-tool run](superpowers/acceptance/reports/2026-11-28-plc-native-authority-candidate-verification.md)
  qualifies its 13 representative cases only. Graphical/SimaticSD content, edited InWork variants, local
  sessions, races and fatal paths remain unqualified; uncertainty alone is not a guard basis under
  [ADR-0021](adr/0021-native-evidence-before-write-guards.md). The earlier
  [guard report](superpowers/acceptance/reports/2026-11-28-plc-library-instance-guards-verification.md) is history.
- Determine Portal's release-number range safely. `0.0.0` killed Portal in T7Z and is rejected; exactly three
  numeric Int32 parts are required (maximum 2147483647 each), but this representation bound is not evidence
  that arbitrary large accepted numbers are safe. Larger release parts remain unprobed.

**Still deferred after PR 3:** `update_type_instances` (`UpdateProject` removed 56 unused instances despite
`DoNotDelete`; needs a transaction with an inventory check), `replace_master_copy`, `move_master_copy`,
`move_master_copy_folder`. Library upgrade on open/retrieve, project-library writes on local sessions and unbound (Portal-only)
global operations are also outside the delivered slice. Global comment/language editing is delivered
by PR B; [scoped acceptance](superpowers/acceptance/reports/2026-11-09-library-metadata-pr-b-live-verification.md)
and [ADR-0019](adr/0019-library-metadata-transactions.md) record its limits. Language removal, an optional
expected-text hash for comments and project-library metadata remain follow-ups; none is implemented.

**Not live-verified (offline tests only):** a native master-copy rename (`postcondition_failed` with
`actualName`); `Close` throwing after a save; `library_state_unverifiable`; a delete preview over 200 entries;
master-copy `plcType`/`tagTable` sources, `typeGroup`/`tagTableGroup` destinations and nested `plcFolderPath`;
a types folder with dependents; save/close/archive on a non-user global library; an open mode change; Portal
loss during a library write. The newer type cases qualify FB/FC/UDT type operations; they do not extend the
older master-copy source/destination or failure limits listed here. The uncompiled-export refusal remains
offline-covered and was not reproduced in this fixture: uncompiled ordinary/changed-FB exports succeeded,
while stale preconversion/prechange hashes failed `state_changed`. A compile-first workflow remains recommended;
compilation state alone is not an exportability check.

## Open: author metadata input caps across all object kinds (2026-11-09)

Owner direction: cap every writable/caller-supplied author metadata field, across all object kinds, at
255 UTF-16 code units (`string.Length`). Reject overlength input before worker dispatch with a clear
`validation_error` naming the author field, maximum 255 and actual length, without echoing its text.
Apply defensive worker validation before native calls where applicable; never truncate, trim or
normalize accepted text. Preserve existing author values returned by reads exactly, including values
longer than the input cap: reads are observations, not input admission.

PR A now implements the reusable `AuthorMetadataRules` helper in
`TiaMcpServer.Contracts/Shared`, called by shared library validation for both `create_global` and
`release_type_version` before host dispatch and defensively before native calls. Offline boundary
regressions pass. Creation keeps its nonblank rule; release text/blank handling otherwise stays
unchanged. [PR A live acceptance](superpowers/acceptance/reports/2026-11-09-library-metadata-pr-a-live-verification.md)
verified creation at the ASCII boundary, mixed LF/CRLF preservation and host rejection of creation/release
authors of 256 and 10,000 code units. Native Unicode boundary and release mutation are not qualified by
these checks. The shared helper is the adoption point for future author fields.

Inventory all remaining author input paths, including any project/block or other object author fields,
whether supplied as arguments or embedded in imported content. Record which
surfaces exist, their shared admission points and boundary tests before implementing the remaining caps.
The owner resolution recorded in commit `dbcb07d3` supplies the creation-author evidence and the shared
creation/release cap decision; it does not independently qualify every object's native limit. The broader
inventory and remaining caps stay open here; PR A's scope includes creation and release author caps only.

## Open: TIA Portal V21.1 follow-ups (2026-12-23)

The design is in [ADR-0033](adr/0033-tia-portal-versions-and-openness-api.md) and the results are in the
[live report](superpowers/acceptance/reports/2026-12-23-tia-portal-v21-1-live-qualification.md). Still open:

- **Portal crash on VCI mappings.** `vci_read` `list_workspaces` counts mappings, which ended the Portal
  process in one real V21.1 project. The folder of one workspace in that project did not exist. The same
  condition did not crash [Portal V21](superpowers/acceptance/reports/2026-12-23-tia-portal-v21-regression-check.md#missing-vci-workspace-folder);
  it was not isolated on V21.1.
- Verify Multiuser local sessions on V21.1 and the inferred `.amc21_1` extension.
- Check the default selection on a machine with both versions.
- Portal reports a mapped tag table as `Equal` after a tag is only renamed, so `sync_to_workspace` skips it.
- The probes under `scripts/probes` and the write-timing script accept only V21 paths and `.ap21`.

## Open: VCI follow-ups (2026-10-16)

The [VCI reference](SupportedOperations/VCI_OPERATIONS_SUMMARY.md) documents the delivered
standalone-only surface and the [live report](superpowers/acceptance/reports/2026-10-16-vci-tools-live-acceptance.md)
keeps the frozen candidate's failed verdict separate from the repaired candidate's scoped pass.
The following remain open:

- Library scopes and `connect` for unlinked workspace files; workspace groups and VCI settings.
- Local-session support, software units and system blocks. Mapping inventory may show excluded
  mappings, but current write scopes cannot select those owners.
- MCP progress notifications for long operations.
- Consolidating the VCI path policy with the existing private path guards only after their
  reserved-name and containment rules can be reconciled without weakening them.
- Native `Find` complexity and general whole-project throughput remain unknown. The explicit
  per-leaf collision scans over all mappings were removed by the [native-rejection contract](#completed-vci_write-native-rejections-2026-11-01);
  the measured export improvements do not establish a general throughput guarantee.
- UI layout parity (issue #145) was observed for S7-1500, ET 200SP, a Unified panel, a generic
  PC station and an IPC. PC stations are recognized by device type pattern only; other PC-based
  families, devices inside project-tree device folders, and non-English workspace-language
  category names (`Program blocks`, …) remain unverified against UI exports.
- Native `SimaticSD` exporter crash, abrupt-crash recovery timing, Unknown status, arbitrary
  thrown-leaf rollback, concurrent live remapping/status races and current-candidate HMI import/runtime
  behavior remain unqualified. The [current report](superpowers/acceptance/reports/2026-11-01-vci-write-native-rejections-live-verification.md)
  qualifies only its observed malformed-XML/two-candidate import outcome and targeted compiles.
- **F28 — XML read after VCI re-import returns `.s7dcl`.** Deferred Stage 0 observation;
  investigate the content-format/read path. It was reproduced on V21.1 for a LAD block on
  2026-12-23. Root cause and fix are not established.
- **F29 — counters appear to carry over between items.** Deferred Stage 0 observation;
  investigate before treating the appearance as an established accounting defect. The current
  run establishes neither root cause nor a fix.

## Open: large PLC block follow-ups (issue #127, 2026-10-15)

The value and response budgets became startup options (`--max-item-chars`/`--max-document-chars`,
`TIA_MCP_MAX_ITEM_CHARS`/`TIA_MCP_MAX_DOCUMENT_CHARS`; raise-only, defaults 60,000/180,000, at most
1,000,000), so a block above 60,000 characters can be read with its `contentHash` and written back.
Not yet live-verified; the issue reporter offered to test. Left out by design:

- **Paged content reads.** Reassess `plc_read` slices carrying the whole-export hash in M3 after
  the smaller LAD/FBD reads in #292. Small edits are delivered by
  [`patch_block_logic`](SupportedOperations/PLC_OPERATIONS_SUMMARY.md); it reassembles the full
  update on the host under the existing hash precondition.
- **Per-block file-backed working copies.** This option was deferred while the small-edit patch
  path was implemented and measured. It could avoid repeated full-document reads for clients with
  file tools. Before implementation, settle pinned-binding resolution and transition invalidation,
  Windows-safe unique names and XML target identity, reparse-point containment, atomic locked
  directories, strict UTF-8 decoding and a hash distinct from `contentHash`, and race-safe refresh.
  Crash leftovers, re-reading over local edits, and whether read-only `plc_read` may write files
  still need explicit design decisions.
- **Doctor and installer.** `tia-mcp doctor` neither accepts nor reports the budget options, and
  `tia-mcp install` does not write them; users edit the client configuration by hand.
- **Fixed limits.** Project-tree pages, `network_read` hardware pages and the worker compile report
  keep their own 60,000-character limits.
- **Large-block evidence (#224).** The relaxed JSON encoder reduces escaping without changing
  decoded values or export `contentHash`. Audit hashes follow the delivered text (see
  [architecture §7a](ARCHITECTURE.md#7a-the-opt-in-canonical-json-seam-and-the-network-phase-23-structured-contract)).
  [Partial Codex measurements](superpowers/acceptance/reports/2026-11-26-issue-224-pr2-relaxed-json-client-verification.md)
  cover controlled comparisons and candidate reads. Baseline reads in Codex, live non-ASCII BMP
  delivery, model input, token cost and latency remain unmeasured. No further work is scheduled.

## Open: create_block OB follow-ups (issue #75, 2026-10-09)

Left out of [OB creation](adr/0001-plc-content-exchange-and-creation.md) by design; none blocks
the shipped behavior.

- **Renumbering.** No `set_block_number` operation exists: a created OB keeps the number the server
  picked, and a wrong or unwanted number needs TIA Portal. Add it when a workflow needs caller-chosen
  or changed OB numbers.
- **OB event parameters.** Created OBs use TIA defaults. `CyclicInterrupt` cyclic time and phase
  offset, priority, the `TimeOfDay` schedule and `HardwareInterrupt` triggers cannot be set (the
  live compile of a new hardware-interrupt OB reports the "no triggers defined" warning).
- **`SynchronousCycle`.** Not offered: it does not compile on any CPU that accepts it until an
  isochronous IO system is assigned, which no tool here can configure.
- **Live evidence limits.** The S7-1200 G2 PLC was not exercised in the 2026-10-09
  [live acceptance](superpowers/acceptance/reports/2026-10-09-ob-creation-live-acceptance.md); the
  Phase 0 spike covered it by import only.

## Open: Multiuser successor operations

PR 2 implements the internal active project context and typed lifecycle owners on the merged
PR 1 foundation. Its frozen standalone candidate is offline qualified and live accepted within
the bounds in the [acceptance report](superpowers/acceptance/reports/2026-10-05-multiuser-pr2-active-project-context-live.md).
PR 3 implements six explicit discovery/inventory actions through `bind_project` without a new
tool or binding mutation. Its combined offline qualification is recorded in the
[PR 3 report](superpowers/acceptance/reports/2026-10-06-multiuser-pr3-offline-validation.md).
PR 3 live acceptance was subsequently finished and passed by maintainer decision on 2026-10-06;
the [live report](superpowers/acceptance/reports/2026-10-06-multiuser-pr3-live-verification.md)
preserves executed observations and non-blocking unexecuted cases. Successor Multiuser operations remain open.
The [Multiuser boundary](SupportedOperations/MULTIUSER_OPERATIONS_SUMMARY.md) distinguishes
this partial delivery from Issue #65 completion. PR4 now delivers exact `.amc21` adoption,
basic local status/startup assertions and explicit `.als21` opening. Its
[October 8 report](superpowers/acceptance/reports/2026-10-08-multiuser-pr4-live-verification.md)
records offline qualification and scoped maintainer live acceptance; both noninteractive
offline read-write opens failed because Siemens dialogs required dismissal. Full offline,
headless/race and other matrix rows remain unexecuted. PR5 delivers local-session content reads
and fixes the unmapped `hmi_*` capability check that refused `hmi_read` for every container; see the
[October 9 report](superpowers/acceptance/reports/2026-10-09-multiuser-pr5-live-verification.md).
PR6 delivers local-session PLC/Network writes, `compile_check` and `LocalSession.Save()` through
`save_project`; the
[PR6 report](superpowers/acceptance/reports/2026-10-09-multiuser-pr6-live-verification.md)
covers Multiuser and Exclusive sessions in `full` mode. Read-write local-save confirmation,
worker-opened and offline sessions are unexercised live. Markings, terminal actions and server
mutation remain later work. Preserve
`bind_project`, host binding ID/revision, configured-selector checks, detach ownership, guarded
lifecycle confirmation, and audit v2. Capability descriptions remain descriptive, not permission.

## Open: Reliable local-session distinction for one server project (2026-10-07)

The PR 4 prerequisite probes distinguished two observed local owners by their different typed
`LocalSession.Project.Path` engineering `.amc21` paths. This does not establish a durable local
session ID or a supported join to Project Server inventory. Qualify a supported owner/session
identity for different local sessions associated with the same server project before relaxing
PR 4's fail-closed handling of same/ambiguous paths, owner replacement, or unknown remote identity.
An explicit `.als21` opener remains provenance; filenames and directory hierarchy establish
neither cold-adoption identity nor engineering/exclusive mode.

Distinguishing multiple sessions bound to the same server project remains future work;
PR4's observed AMC paths and successful opens do not close this follow-up or Issue #65.

## Open: totally-integrated-claude tia-portal-mcp skill migration

Update the plugin's source `tia-portal-mcp` skill in a separately authorized plugin change to teach
the current 9/20/20 tool counts (`plc_read` and `read_cross_references` replace the retired `execute_read_batch`;
`plc_write` replaces `preview_write_batch`/`apply_write_batch`, with `content` plus
`expectedContentHash` instead of `yamlContent`/`sourceContent` and no safety token; full adds no
tools and PLC run/stop is gone), `bind_project` for already-open projects, no implicit opens, per-call
read-write lifecycle confirmation, full policy confirmation, removed startup switch/agent
confirmation arguments, audit v2, and binding-scoped tree cursors. Preserve the distinction between
functional live evidence and human dialog observations. This repository task changes no installed
plugin cache or user configuration.

## Open: PLC read and cross-reference follow-ups (PR A)

Found while finishing [PR A](adr/0004-guarded-single-call-write-pipeline.md); none blocks it.

- `totally-integrated-claude` skill: tracked in the skill-migration entry above.
- `list_tag_tables`: when `tableName`/`folderPath` match nothing but part of the tree was unreadable, the incomplete inventory is returned without an explicit "not found among readable tables" message.
- `read_cross_references` budget: the trim never recurses inside a kept child; a bare source over budget (pathological names or messages) is still withheld by the renderer; the standalone fallback guidance omits `filter`.
- `read_cross_references`: a `maxResults` cut does not count into `omittedSourceCount`; the shared incomplete message mentions "unused-object audit" for every filter.
- `read_cross_references`: legacy `referencedAsName` is kept beside `referencedAs` (it carries call-site text when `referencedAs` is null); decide whether to keep it.
- The Plc protocol diagnostic duplicates Network's private `TryWriteProtocolDiagnostic` (missing `validators` field, 512 cap); share one helper.
- `CrossReferenceTargetResolver.MatchOne` duplicates `ProjectTreeFilter.ResolveOne`'s predicate (drift is pinned by a round-trip test).
- Unverified cross-reference owner kinds (spec Appendix B): technology objects are verified but not shipped; TO instance DBs and Classic HMI tags were not present in the spike project. Unified `HmiTag` shipped on 2026-10-12 through the provisional `{hmi}` selector.

## Open: hmi_read follow-ups (2026-10-12)

Found while building and live-accepting [`hmi_read`](adr/0009-hmi-read-contract.md)
([live acceptance report](superpowers/acceptance/reports/2026-10-08-hmi-read-live-acceptance.md)) and
its [completion track](adr/0009-hmi-read-contract.md)
([live acceptance report](superpowers/acceptance/reports/2026-10-12-hmi-read-completion-live-acceptance.md),
observations O1-O6); none blocks it. Known limits are also listed in the
[HMI operations summary](SupportedOperations/HMI_OPERATIONS_SUMMARY.md#known-limits). Items the
completion track closed remain in its linked acceptance report.

- **Every item re-locates its HMI (O1, open).** The historical large-project baseline measured about
  6 s per `validate screenItems` item and 20.6 min for 180 screens. The HMI-write track retains locator
  entries, but cache hits still freshly traverse for current project membership and selector
  uniqueness. Entries clear on next locator use after an owner change. The planned traversal saving
  is not delivered; a safe invalidation/reuse design and measured benefit remain follow-ups.
  The maintainer explicitly chose "Retain current cache; leave O1 open." The
  [acceptance report](superpowers/acceptance/reports/2026-10-14-hmi-write-live-acceptance.md) keeps
  archival-baseline performance observations separate from functional acceptance; strict matched
  write comparisons and repeated owner-transition gates remain unqualified, and the single-trace
  10% memory-return condition was not met.
- **`get_tag` dotted-name hint (O2).** `get_tag` with a dotted UDT member name fails
  `target_not_found` without the "UDT member paths are not supported" hint the `{hmi}`
  cross-reference selector gives.
- **HMI-write scope follow-ups.** Connection creation/edit, acknowledgment tags, `EventText1`–`9`
  and alarm-text parameter fields remain unsupported. HMI write 2.0 removes the host's member-binding
  refusal and its required second-call workaround; native assignment determines acceptance. A successful
  existing-tag rebind followed by a new-member alarm has not been demonstrated live. Direct case-only tag rename can fail at the
  Siemens setter; caller-owned intermediate-name renames are explicit operations, not server magic.
- **Read-side native error evidence.** `HmiReadLog.Guard` and `HmiTagLookup.FindUnique` preserve their
  earlier read messages (`describe=false`); write paths opt into typed `engineeringError` evidence.
  Qualify a separate read-contract change before exposing equivalent native details from `hmi_read`.
- **Delete-planning alarm inventory.** L4's four successful cross-reference reports alone identify all
  four expected alarm trigger users. Evaluate removing the additional alarm read from delete planning,
  retaining incomplete-evidence blocking and the initial 200-query cap. The current implementation
  still performs that read; one fixture does not prove every reference kind is covered.
- **Connection-only native assignment.** The public request rule still requires `plcTag` with
  `connection`. The underlying setter's behavior for a connection-only assignment remains unprobed;
  do not remove that request rule without a separate native probe.
- **`open_project` dry run misses an open project (O3, pre-existing).** A dry run while another project
  is open in the same Portal reports no guard and `willCloseSource:false`; the actual call then fails
  `worker_operation_failed` "Another project is already open."
- **Slowdown and worker crash with a validation error in the project (O6, unexplained).** With a
  broken tag binding in the project, every Openness call slowed sharply (one-screen `validate
screenItems` 172-189 s instead of about 6 s), and a 21-screen batch ended `worker_crashed` on its
  second screen; run alone, that screen succeeded. Hypothesis (not established): an unfinished
  background compile.
- **Last page keeps its snapshot.** A cursor continuation that reaches the last page leaves its
  snapshot in the worker store until LRU eviction or the 10-minute idle expiry, so it still takes one of
  the 4 slots.
- **Worker `{hmi}` resolver trusts the host.** `CrossReferenceTargetResolver` passes `hmiName` to
  `HmiSoftwareLocator.FindUnique`, where null means "the only HMI"; the required, nonblank `hmiName`
  is enforced only by host validation. Reject a null `hmiName` in the worker as well.
- **Non-integral `Double` not observed live.** A tag's non-integral initial value arrives as
  `System.String`; the explicit `G15`/`G17`, `G7`/`G9` encoding is still covered offline only.
- **Live evidence gaps.** Non-default connection drivers (no OPC UA connection was available), live
  validation warnings, non-default Object values, and a held object deleted between two pages
  (covered offline by the snapshot store tests).
- **Redaction coverage for unseen drivers.** The secret-name denylist (`password`, `passwd`,
  `passphrase`, `pwd`, `secret`, `token`, `credential`, `privatekey`) is inference, not observed: only
  S7-1200/1500 drivers were seen live. Check OPC UA and third-party drivers' property names and
  `InitialAddress` forms (for example credentials embedded in a URL) when such a project is available.
- **Portal exit after detach.** In spike run 2, TIA Portal exited about 4 s after the worker detached.
  The cause (a user close, or an exit on detach) was not determined and it was not reproduced; a
  possible crash-on-detach hazard to watch for.

## Open: shared source compilation follow-ups (issue #238)

`plc_write` groups committed source imports by the PLC selector parsed from each block path.
The compile scope remains the same as the former per-operation source compile.

- **Deduplicate selector aliases.** Software-name and device-name selectors for one PLC currently
  form separate compile groups; only case differences are deduplicated. Resolve equivalent aliases
  without broadening or narrowing the existing compile scope.
- **Group by resolved targets.** Evaluate grouping by verified destination identity rather than
  request spelling. Preserve the deliberate null-selector behavior: an unqualified path currently
  compiles every PLC in the bound project, not only the block's resolved PLC.

## Open: plc_write follow-ups (PR B, 2026-10-07)

Found while building and live-accepting [PR B](adr/0004-guarded-single-call-write-pipeline.md)
([validation report](superpowers/acceptance/reports/2026-10-07-plc-write-validation.md)); none
blocks it. Known limits are also listed in the
[PLC operations summary](SupportedOperations/PLC_OPERATIONS_SUMMARY.md#known-limits).

- **Per-target inventory completeness (D7).** Completeness exists only at the inventory root, so
  one unreadable table or device item makes `plc_state_unverifiable` fire for every item in the
  call. Track completeness per PLC/table so unrelated targets can plan.
- **User-constant null-value conflation.** An unreadable constant value is reported only as
  `Value == null`, which cannot be told apart from a genuinely empty value; update and delete of
  such a constant block conservatively. Add an explicit readability marker to the worker payload.
- **`plc_read` content reads became unique-PLC (D5).** The shared block/type target resolvers now
  use `FindUnique`, so a content read on a project with several PLCs and no `plcName` fails
  `target_ambiguous` instead of reading the first match. Intended (the read hash and the write check
  hit the same object); record it in release notes.
- **Network write messages still use the unconditional 512-character compaction** that `plc_write`
  dropped. Align Network with the PLC budget, which omits only whole values.
- **Guard reservation ceiling.** `MeasureProtectedCore` reserves two guards per item, but a PLC item
  can fire about four, so `Compose` could throw after mutation. Network has the same ceiling.
- **Diagnostic strings are not counted by `AnyOverItemLimit`.** One diagnostic over 60,000
  characters inside a document under 180,000 is delivered intact instead of omitted.
- **Result echo differs from the effect.** `create_block` reports `blockType:"GLOBALDB"` and a group
  path without `Blocks/` in its result, unlike the effect. `removes.blocks` order is
  enumeration-dependent between a dry run and the apply.
- **Pipeline note: late acknowledge guards.** A late acknowledge guard identical to one the user
  already accepted still blocks the dependent item in read-write (`GuardDecisions.DecideLate`). No
  PLC guard is acknowledge-level today, so `plc_write` is unaffected.
- **plc_write review minors (Tasks 1–8),** one line each:
  - `PlcSoftwareLocator` keeps two near-identical device walkers and a duplicated name filter.
  - Nested system-block group recursion remains a qualification gap; the old-value readability gate is removed from actual apply.
  - Behavioural stale-hash tests cover importer routes; replace the remaining brittle `IndexOf` source-order contracts where they add no distinct guarantee.
  - Duplicated "No block exists at…" message; the XML path resolves the target twice.
  - `blockImportOutcome` on failures sits outside the document-budget drop order.
  - `ConditionalMemberRegisterTests` scans one host type by hand.
  - Preview working-state `Apply` re-runs `Resolve`; actual direct apply no longer uses that simulation. Review remaining duplicate target lookup separately.
  - The `"Type"` kind is a string literal instead of a `PlcNameRules` constant.
  - The `StaleContentHash` test's "before any write" assertion can never fail.
  - Preview `HiddenAt` is conservative: a skipped sibling can make a miss in a fully read group unverifiable. This descriptive inventory gate no longer vetoes actual apply.
  - Effect-presentation omission reason is ambiguous (diff versus whole effect).
  - The `uiOpen` list was not edited for the `plc_write` probes (default branch used).
  - Revisit rename `Start`→`Go` then create `Start` against execution-derived identity/alias keys. The original supersession observation used planned keys; it is not proof of current behavior.
  - `WorkerTransportFailureGuidanceTests` rows for retired names only test the unknown-operation path.

## Open: plc_write native rejections follow-ups (2026-10-26)

Left open by the [ADR-0012 (native rejections)](adr/0012-portal-as-rejection-authority.md)
and its [live verification](superpowers/acceptance/reports/2026-10-26-plc-write-native-rejections-live-verification.md).

- **PLC content exporters still flatten Siemens errors.** The block and type exporters keep local
  `worker_operation_failed` wrapping without `engineeringError`. A fresh export after a native
  failure must not convert that failed attempt into success.
- **`engineeringError` bounds are silent.** `WorkerExecution.Describe` cuts a message at 4,000
  characters and the inner chain at 8 entries without a marker, which contradicts "verbatim". Drop the
  caps or add a truncation marker.
- **Singleton-OB native scope remains limited.** The host/worker veto is removed by
  [ADR-0023](adr/0023-direct-plc-apply-with-execution-evidence.md), applying the
  [ADR-0021](adr/0021-native-evidence-before-write-guards.md) policy to existing evidence. The
  [October 8 spike](superpowers/acceptance/reports/2026-10-08-ob-creation-spike.md) T4b imported occupied
  DiagnosticErrorInterrupt OB82 with `ImportOptions.None` and no `AutoNumber`; creation succeeded,
  followed by an explicit full-PLC multiplicity error. October 9 L4 and October 26 L6 were host
  refusals. Other event classes and containers are not exhaustively qualified; that uncertainty
  does not justify a block. Block creation still compiles only the created block, so it does not
  detect the demonstrated multiplicity; preview informs with `plc_ob_singleton_number_held` and
  completed singleton creations warn to run a whole-PLC `compile_check`. Candidate direct-apply acceptance remains separate from
  this native policy evidence.
- **Namespace coverage remains scoped.** Additional probes cover cross-table tag creation, a constant against an existing tag, a tag against an FC and child-folder tag-table creation against an existing root-table name. Cross-group block duplicates, the reverse cross-kind directions and arbitrary pairs of child
  folders remain unverified; do not generalize those four rejection cases.
- **`update_tag` remaining cases.** An unsupported external-access flag has not been exercised live;
  the S7-1500 used for the test accepted all three. The rename read-back compares ordinally; if Portal ever
  normalised the case of a requested name, a case-only rename would fail `postcondition_failed`.
- **`update_user_constant` partial application.** The data type is set before the value, so a refused
  value can follow an applied type change. The failure does not report it.
- **Failed non-content items have no verification entry** in PLC (except `update_tag`), Network or HMI. Add a `not_verified`
  check only if a visible entry is wanted; inspect actual state before retrying a partial failure.
- **Verification wording and tests.** `BlockMutationService` still logs "resolved and compiled" and
  sets `reExportSucceeded:true` without a re-export; a comment in `PlcWriteRoundtripScenario.cs`
  still says "failed verification"; the FakeWorker `update_tag` allows a colliding rename, so no MCP
  test pins the `postcondition_failed` item shape; the mapping test lacks an
  `EngineeringObjectDisposedException` row and host-side absence of `engineeringError` is asserted
  only for one rejection kind.
- **Short-path block key.** The "undetermined" block key in `PlcWriteVerifier` is a path-shape
  heuristic (two segments) tied to `PlannedPath`; the conservative rule is documented in code.
  The unreachable independent-item replan cache and its direct no-op test were removed at closeout.
- **Post-write `contentHash` is not reproducible from content** (the export carries a generated id).
  Documented; callers take it from the verification or a fresh `plc_read`. Making it deterministic
  would need the sanitizer to cover the generated id.
- **Pre-existing flake.** 14 CLI startup tests (`RemovedOptionTests`, `WorkerTimeoutStartupTests`)
  fail under parallel load and have no `[Collection]`.

## Open: Deeper project-tree resolver optimization (Issue #32 follow-up)

The user accepted the combined offline and read-only live v3 evidence on 2026-09-12, with an
explicit live ambiguity waiver. The
[accepted report](superpowers/acceptance/reports/2026-09-06-issue-32-project-tree-v3-live.md)
records the timing distributions, multi-page completion, evidence boundaries, and waiver.

The shipped v3 initial browse performs one net48 typed/scoped walk, then strict host decode,
post-filter flattening, bounded immutable snapshot storage, and canonical page projection;
continuations use the authenticated process-local cursor and cached snapshot with zero worker calls.
A deeper direct Openness selector resolver and depth-pruned walk is a measured follow-up only. It is
not shipped behavior and should proceed only if additional measurements justify its benefit without
changing the approved public contract. Acceptance of the current implementation does not complete
this optimization.

## Open: Network Phase 5 public IO-system editing

PR 2's 2026-09-26 guarded worker-only V21 matrix verified exact PN/DP controller interface
owners, their distinct master PLC hardware compile targets, baseline compiles, and one-field
edit/restoration evidence. The [qualified contract](adr/0003-network-domain-identity-and-subnet-lifecycle.md)
admits PN/DP `Name` and `Number` plus PN `UseIoSystemNameAsDeviceNameExtension` for later
public planning. PN `MultipleUseIoSystem` remains excluded after linked PN-name evidence became
unavailable following a committed edit; `MaxNumberIWlanLinksPerSegment` remains unproved.
The [acceptance report](superpowers/acceptance/reports/2026-09-24-network-phase5-pr2-qualification.md)
records two reverse `Name` runs whose worker edit/compile succeeded but whose final harness
status failed solely on transient project-size drift, and the clean close-without-save/reopen
result. No failed hardware compile was induced. `update_io_system` remains unshipped. The next
public slice still needs a fresh plan from merged `main`, strict TDD, the canonical safety and
audit gate, and its own live public-path acceptance. The qualification worker route is retired;
future IO-system work uses the preserved historical evidence rather than calling that route.
The live Portal matrix ran at `03bf387`, not at the later branch HEAD. After
the post-live host/test project-reference and CI changes, no `.cs` or `.ps1`
file changed; the rebuilt dependency manifest still matched, although five
of 53 core PE files differed. The user accepted the changes as having no live
impact. A fresh full coverage run passed 3,371/3,371 at line rate 0.9409
against the 0.80 threshold, and both serial builds passed with zero errors
and seven existing warnings. PR 2 is merge-ready by the explicit
source/behavioral-equivalence carry-forward, not by binary identity or a
current-HEAD Portal rerun. No merge was performed.

## Open: JSON contract Phase 1b follow-ups

These came out of the Phase 1b final review ([plan](https://github.com/Czarnak/tia-portal-mcp/blob/docs-archive-2026-10-30/docs/superpowers/plans/2026-09-28-json-contract-phase1b-required-members.md)).
None of them blocks the merge.

- **Tag-match null path (predates Phase 1b).** `TagTableReader` → `HardwareTagIndexResolver` →
  `HardwareIoMapReader` pass Openness strings unguarded into the non-nullable `IoTagMatchInfo`
  members `Name`, `DataType`, and `TableName`. A null from Openness makes the whole
  `read_hardware_config` result `protocol_error`. That fails closed, as before the branch. A worker
  fallback with a message would keep the read usable.
- **Worker version mismatch.** The host now requires the network payloads to write explicit
  nulls, so the payloads of a worker built before Phase 1b are rejected as `protocol_error`. Host
  and worker ship in one package, so this fails safe. An optional protocol capability would turn
  it into an explicit version-mismatch message.
- **`update_subnet` null or blank read-back name.** If Openness reads back no name after the update
  has committed, the host rejects the result as `protocol_error`. `postcondition_failed` would
  describe it better, but that is new behavior and was kept out of Phase 1b.
- **File sizes.** The original review flagged `NetworkPayloadContract` and its tests for size and
  repeated full selector/evidence fixtures. Reassess the current split before choosing a refactor.
- **Test precision.** The five tag-match rejection cases in `NetworkIoMapPayloadContractTests` have
  no accepted control. `NetworkPayloadContractTests.Rules.cs` asserts that the validator appears
  anywhere in the diagnostic chain; asserting `chain[0]` would be tighter.

## Open: network_write live-defect follow-ups (2026-10-05)

Deferred by user decision while fixing the live `network_write`/`network_read` defects; none
blocks that branch.

- **A5 null `DeviceItem` TypeIdentifier in selectors.** TIA reports a null type identifier for some
  device items. The hardware read no longer reports it as a message; whether a null
  `typeIdentifier` is optional selector evidence is still undecided.
- **Device-scoped subnet scoping for `read_hardware_config`.** A `deviceName`-filtered read still
  returns every project subnet. The message fixes shrank the unfiltered test-project read from
  108,229 to 87,512 characters, still above the 60,000-character per-item limit. Measure before
  scoping subnets to the selected device.

## Open: earlier binding and test-maintenance follow-ups

Unresolved notes retained from the July reviews after removing their completed parent entries:

- **`ProjectPathNormalization` exception fallback.** Pin the trimmed-literal fallback when
  `Path.GetFullPath` throws. Its behavior differs between net48 (the worker) and net10.0 (host
  tests), so a host test alone cannot characterize every worker path failure.
- **FakeWorker scenario keys are literal Windows paths.** `projectPath` doubles as a dispatch
  key; a separate scenario key remains a possible test-harness cleanup.
- **`Stamp` stderr timing.** Its comment claims a diagnostic stderr write lands in the current
  response's warnings, which depends on drain timing. Verify or soften that claim.
- **Duplicate binding tests.** `DifferentProjectPathIsRejectedAfterBinding` and
  `TryResolve_StillRejectsADifferentPathOnceBound` still cover the same rejection path.
- **Direct batch dispatch.** The Phase 3 proposal to remove near-identical worker-client wrappers
  remains deferred; the [current review findings](adr/records/2026-10-17-codebase-simplification-review-findings.md)
  describe the surviving worker-client duplication (HOSTCORE-15).

## Open: CI coverage and workflow follow-ups

- **Coverage follows namespaces rather than assembly identity.** The linked-source test project
  uses include-minus-exclude namespace filters, so a misplaced production class can be silently
  excluded and a misplaced test helper included. Consider a real stub-safe host project reference,
  or an interim guard rejecting test-bearing classes in the measured production scope.
- **Worker sources are outside the coverage gate.** `coverage.runsettings` excludes
  `[TiaMcpServer.Tests]TiaMcpServer.OpennessWorker.*`, the worker sources linked into the test project.
  Measured on 2026-12-24 without that exclusion, they reach 90.0% line coverage and the total is 93.1%
  (95.5% with it), so the 80% gate would still pass. Keep the exclusion of the real worker assembly.
  Worker files that the test project does not link stay invisible either way.
- **Inline `- run:` YAML shorthand.** `CiWorkflowTests.ReadRunCommandBlocks` rejects the leading
  `- ` marker, so that syntax would bypass its serial-build enforcement. Current workflows do not
  use it; widen the parser if the style is introduced.
- **Duplicate repository-root helpers.** `CiWorkflowTests` and `CoverageThresholdScriptTests`
  repeat a four-level parent walk that assumes the standard `bin/<config>/<tfm>/` layout.
- **Nonfinite coverage rates.** `verify-coverage-threshold.ps1` accepts parsed `NaN`/`Infinity`;
  the less-than threshold check does not reject them. Real Cobertura output has not exposed this.
- **Sequential process stream reads.** `CoverageThresholdScriptTests.RunScript` reads stdout then
  stderr before waiting, which can deadlock if either buffer fills. Its present one-line output is
  small; switch to concurrent reads if output grows.
- **Threshold diagnostics use the current culture.** Cosmetic on the en-US CI runners; use an
  invariant format if those diagnostics become machine-consumed.
- **OS-adapter coverage.** The original review identified `EnvironmentVariableService`,
  `FileSystemService`, `ProcessEnumerationService`, `RegistryService` and `WindowsIdentityService`
  as future coverage targets. Re-measure before carrying forward the old zero-coverage claim.

## Open: PLC block test review follow-ups (2026-12-24)

A review of the 38 files in `TiaMcpServer.Tests/Block` broke production code on purpose to see which
tests notice. Unless an item says otherwise, the described breakage passed the full offline suite.
The current code is correct in these places; the tests would not catch a regression. The existing
Siemens doubles can drive `BlockImporter`, `BlockMutationService` and `PlcTypeImporter`, so most
items need a test in `Worker/PlcLibraryInstanceImporterTests` and at most a small fixture hook.

**Possible production gap**

- **Apostrophes in free text.** `SourceDeclarationScanner` treats a stray apostrophe outside quoted
  names and comments as the start of a string, for example in a `REGION Motor's state` name or a
  `TITLE`. Everything up to the next apostrophe is then hidden, including a further declaration.
  Found by reading the code, not reproduced with a Portal export. Ending a string at the line break
  would fix it, but first check on a live Portal whether an SCL string can span lines, because
  `A_declaration_inside_a_string_literal_is_ignored` assumes that it can.

**Missing protection, write paths**

- **SIMATIC SD result.** Reporting a non-success `ImportFromDocuments` result as success is not
  caught, and the throw in `BlockImporter` never runs in a test. The double only returns `Success`.
  `BlockPostconditionVerifier.VerifyImport`, the second line of defense, has no such case either.
- **Deferred compile.** A source import that ignores `deferCompilation` is not caught. The refusal of
  XML with deferred compile never runs in a test.
- **Companion documents.** Neither an added `.s7dcl`/`.s7res` companion nor the importer's call to the
  companion check is covered, so such an edit could be ignored silently.
- **Staged encoding.** `BlockImportStagerTests` uses only ASCII. Writing the staged file as ASCII, which
  turns other characters into `?`, is not caught.
- **Generated-object count.** Nothing proves that the importer raises the warning when Portal
  generates zero or several blocks.
- **OB interface.** `BlockSourceGeneratorTests` reads its expected interface through the same
  `ObFixtureStore` call as production. Using the `ProgramCycle` interface for every class is not
  caught. Use literal member names per event class.
- **SCL compile-unit language.** `BlockSourceValidator` accepting another language is not caught.
- **Address parsing.** `BlockAddressTests` lacks case-insensitive `Blocks`/`Units`, trimming, rejection
  of `PLC_1/Units` and a direct `ToDisplayPath` round trip. `PlcTypeAddressTests` has these cases.

**Missing protection, reads and evidence**

- **Portal loss.** Absorbing `NonRecoverableException` in `TagTableReader` or
  `CrossReferenceTargetResolver` is not caught. `BlockExporterVerification` depends on one
  integration row for this and for its default staging cleanup.
- **Unreadable siblings.** `CrossReferenceTargetResolver` failing on one unreadable neighbor is not
  caught.
- **Incomplete tag inventory.** A narrowed read must not report `target_not_found` while part of the
  tree is unreadable. Nothing tests that rule.
- **Compile report trimming.** Dropping the first rows instead of the last is not caught, although
  import reports rank target errors first.
- **Compile availability and omission.** `CompileObserved` losing `invocationAvailable` or
  `detailsOmitted` is not caught.
- **State across PLCs.** Ignoring an earlier PLC's `Error` in the overall state is not caught.
- **Counts with unreadable details.** Publishing error counts when a message severity is unreadable is
  not caught.
- **Compile state.** `BlockCompileObservationTests` sets the `Error` state and the error count together,
  so it does not protect either condition alone. `SessionAvailable` needs an assertion too.
- **Compile owner.** Passing `null` as the owner in the import routes is not caught;
  `CompileOwnerTests` only checks the source text.
- **Cross-reference fields.** Device, address, `ReferenceLocation` and `ReferencedAsName` are never
  asserted against `CrossReferenceReader`.
- **Final-read evidence.** `BlockImportOutcomeValidator` accepting a succeeded read without
  `targetPresent` is not caught.

**Tests to correct or trim**

- **`BlockImporterRouteSourceTests`.** Replace the source pins with importer tests for the items above,
  then keep only pins on code that tests cannot run, such as `Program.PlcDispatch`.
- **`SourceTextEncodingTests`.** The second-BOM test uses a culture-sensitive `StartsWith` and passes
  with the BOM still present. Compare the exact string.
- **`BlockSourceValidatorTests`.** Two refusal tests submit XML that also lacks a language and are
  refused for that reason instead. Assert the message. Remove the duplicate missing-compile-unit test.
- **`BlockImportStagerTests`.** The path-escape test checks a fixed shared temp path and can stay red
  after one real failure. Use a unique parent folder per test.
- **`BlockImportBundleParserTests`.** Remove three facts that repeat rows of the unsafe-name theory, and
  assert which rule refused the bundle.
- **`BlockPostconditionVerifierTests`, `BlockMutationPostconditionTests`.** Five tests use the operation
  `update`, which production never passes. Merge the two compile-failure tests and remove the
  legacy-verifier test.
- **`BlockExporterVerificationTests`.** Remove the test whose name contradicts its assertion, and let the
  other one run the default cleanup.
- **`CompileCheckInfoTests`, `CrossReferenceInfoTests`.** Drop the plain round trips and name counts. Keep
  the explicit-null, legacy-JSON and filter normalization checks.
- **`CrossReferenceTargetResolverTests`.** Remove `PlcTypeSelector_RoutesBeforePathResolution`; it fails on
  a renamed local variable and behavior tests cover the rest.
- **Duplicates.** Merge the two SCL compile-unit theories in `BlockSourceGeneratorTests` and add a name
  that needs XML escaping. Merge the two captured-bundle tests in `BlockBundleFormatTests` and
  build their fixture path from `AppContext.BaseDirectory`.
- **Names.** Split `CompileReportProjectionTests` by the class under test, and rename
  `BlockImportOutcomeInfoTests` to `BlockImportOutcomeValidatorTests`.

**Proposed: replay captured Openness behavior.** Pilot on PLC block import and export with 10–15 cases
taken from past live defects: success, refusal, partial change and Portal loss. Replay native results
through the Siemens doubles and real worker replies through FakeWorker, each tagged with the TIA
version and date. Then revert several past fixes. If the replays do not fail, stop there. Close the
missing-protection items first, because most of them lack an assertion and not a capture. The raw
captures in `docs/superpowers/acceptance/reports/inputs/` are a starting point, but many keep only
selected fields.

## Open: test-suite runtime, possible improvements (2026-10-25)

Ideas left over from the [test-suite runtime design](https://github.com/Czarnak/tia-portal-mcp/blob/docs-archive-2026-10-30/docs/superpowers/specs/2026-10-24-test-suite-runtime-design.md).
None is planned; each is a candidate to weigh against its cost and risk if the serial part of
the suite becomes a problem again.

- **Per-worker FakeWorker environment.** Most of the serial tail ("Real worker process" and
  "Mcp protocol serial") is serial only because FakeWorker reads its scenario from process-wide
  environment variables, which `FakeWorkerBinding` and the other helpers set. Passing those
  settings to each launched worker instead (for example an opt-in extra-environment parameter on
  `PersistentWorkerTransport`/`OpennessWorkerClient`) could let most of those classes run in
  parallel. It would touch about 50 test classes and the transport, so the gain needs to justify
  the change.
- **Guard blind spot.** `ProcessEnvironmentIsolationTests` recognizes `McpProtocolTestHarness`
  binding a startup project only from the named `startupProjectPath:` argument. No test passes it
  positionally today.
- **PowerShell scripted workers.** `NetworkObjectPaginationCoordinatorTests`,
  `LifecycleIdentityContinuityTests` and `WriteSafetyLeaseConcurrencyTests` stay serial for
  PowerShell start-up contention; replaying their scripts through FakeWorker could remove that reason.
- **Concurrent full suites.** One run peaks at about 1.4 GB, which limits running several full
  suites at once (for example in parallel worktrees).

## Open: native qualification and deferred scope

- **External attributes on `create_tag`.** Only `update_tag` accepts `externalAccessible`,
  `externalVisible` and `externalWritable`; `create_tag` rejects them. Qualify whether native V21
  creation can set them before adding support. Multilingual per-tag comment binding remains
  outside the earlier tag-scope acceptance.
- **Property read-back for other PLC tag writes.** Qualify native behavior for `create_tag`
  and user-constant operations before adopting the `update_tag` evidence pattern.
- **Network reflection paths.** `NetworkDeviceConfigurator` still marks subnet and IO-system
  connection calls `UNVERIFIED SDK CALL`. Pin their supported V21 signatures and decide whether
  `deviceItemName` has a meaningful configuration use before changing that surface.
- **Block-path device qualifiers containing `/`.** The parser splits that character, so such a
  device name cannot qualify a block path; use the PLC software name. The grouped-PLC compile
  fix did not address this case.
- **Standalone canonical producer qualification.** The
  [Phase 2 offline report](superpowers/acceptance/reports/2026-09-30-json-contract-phase2-offline-validation.md)
  did not claim full live producer compatibility. Later scoped status/compile observations do not
  establish unexecuted producer cases or plant acceptance.
- Authentication/authorization-event subscriptions, server-push/long-polling MCP notifications
  and an MCP-callable `doctor` remain deferred; `doctor` is CLI-only.
- Splitting `WorkerRequest` into per-operation DTOs remains deferred while the protocol is stable.

## Completed: plc_write native rejections (2026-10-26)

[ADR-0012](adr/0012-portal-as-rejection-authority.md), [live verification](superpowers/acceptance/reports/2026-10-26-plc-write-native-rejections-live-verification.md).
`plc_write` stopped pre-checking create collisions; the recorded duplicate tag/table/block/group
cases, four additional namespace directions and default-table delete failed `engineering_rejected` with a bounded
`engineeringError`. Write contract `2.0`; `plc_read` stays `1.0`. Final fix `e7803a4` clarifies uncertainty after a failed later non-content item, removes unreachable independent-item replan storage and narrows tool claims; the final default suite passed 7717 tests with 7 pre-existing warnings. Its host changes are offline-qualified; the added native probes used installed `7445c5f`, whose worker code is unchanged.

- **Removed** (`534937a..7445c5f`, production files): 492 lines removed, 280 added. Largest:
  worker `PlcWritePreconditions.cs` -209/+8, `PlcWriteVerifier.cs` -101/+37, `PlcWorkingState.cs`
  -74/+64, `PlcNameRules.cs` -34/+2, `PlcWritePlanner.cs` -14/+32. Tests: -258/+658 lines (plus +576 in the
  regenerated `output-schemas.json` snapshot); FakeWorker -7/+38. Guards `plc_name_collision`,
  `plc_block_exists`, `plc_default_tag_table` and `plc_attribute_unreadable` are gone; verification
  keeps only the content-hash re-export.
- **Timing** (audit `durationMs`, `full` mode, `PLC_1` of a disposable copy with 1 block, 2 tag tables,
  2 tags; 4 PLCs and 111 top-level tree nodes in the project; medians in ms; Inspector wall-clock not
  measured). Before = `main` at `02ffe5a`; Set C = `7445c5f`, the protocol-complete quiet run.

  | Case                    | Root before | Root after     | Item sum before | Item sum after | Remainder before | Remainder after |
  | ----------------------- | ----------- | -------------- | --------------- | -------------- | ---------------- | --------------- |
  | T1 `create_tag`         | 17,826      | 11,442 (-36%)  | 5,201           | 5,178          | 12,673           | 6,264 (-51%)    |
  | T2 10 items             | 137,669     | 119,732 (-13%) | 124,185         | 112,428        | 13,484           | 6,437 (-52%)    |
  | T3 `update_block_logic` | 54,933      | 55,378 (+1%)   | 37,318          | 38,335         | 18,356           | 17,073 (-7%)    |
  | T4 `delete_block_group` | 18,814      | 12,017 (-36%)  | 5,325           | 5,472          | 13,718           | 6,545 (-52%)    |
  | T5 T2 `dryRun`          | 5,975       | 6,308 (+6%)    | 0               | 0              | 5,975            | 6,308           |

  Sets A (noisy machine) and B (off-protocol replicate) are in the report as context. The remainder
  (planning plus verification) roughly halves for T1, T2 and T4; the content path (T3) is unchanged.

- **Retained limits:** cross-folder duplicate tag tables untested (L2); Portal's duplicate singleton OB
  rejection unreachable through the tool (L6); an `update_tag` unsupported-flag failure can follow an
  applied rename or type change; a create into a missing parent group or folder now fails at mutation;
  14 CLI startup tests are flaky under parallel load (pre-existing).

  Scope clarification (2026-11-28): L6 describes the October 26 guarded-tool run. Earlier October 8
  T4a/T4b native imports accepted duplicate OB82 instances and full PLC compile failed; that evidence
  remains the reason to retain singleton protection.

## Completed: network_write native rejections (2026-10-29)

[ADR-0012](adr/0012-portal-as-rejection-authority.md),
[live verification](superpowers/acceptance/reports/2026-10-29-network-write-native-rejections-live-verification.md).
`network_write` is contract `2.0`; `network_read` stays `1.0`. Planning reads one initial hardware
snapshot. Per-item replanning and immediate/final native read-back verification are removed;
successful prefix items use `TrustedWriteVerifier`, shared with PLC through separate domain policies,
and report `trusted` or `superseded`. Failed/skipped items have no verification entry. Configure stops
at its first native rejection and retains typed `appliedSettings`; native exception type determines
`engineering_rejected` or `worker_operation_failed`, with bounded `engineeringError`.

- **Removed** (Task 6, `8090ded..a353ab8`, production files only): 1,387 lines removed, 423 added,
  net −964. Largest removals: `NetworkWriteVerifier.cs` -286, `NetworkWritePayloadBudget.cs`
  -223/+52, `NetworkMutationVerifier.cs` -194, `NetworkPayloadContract.cs` -182/+34 and
  `PlcWriteVerifier.cs` -125. Shared `TrustedWriteVerifier`, `IWriteVerificationPolicy` and the two
  domain policies replace duplicated verifier logic. The later scoped L3 rename fix adds seven
  production lines: the live-qualified stage `8090ded..75c0568` is 1,387 removed / 430 added,
  net −957. The later host-only boundary fixes bring the current aggregate to 1,387 removed /
  455 added, net −932. L3 compares
  the already-read subnet name before transaction commit and fails `postcondition_failed` when a
  colliding rename was ignored; it adds no getter or RPC.
- **Qualification:** installed `4.2.0-local.79.g75c0568` passed all 17 expected functional outcomes.
  The Task 7 fixture/offline closeout before the host follow-up changed only FakeWorker and tests; its full Release
  non-packaging suite passed 7,665 tests with no failures or skips. Linked host/contracts coverage
  was 12,530/13,174 lines (95.11%, above the 80% gate); this aggregate excludes worker code.
- **Host-only review follow-up:** raw Network outcomes and worker-response carriers are checked
  before permissive decoding. Malformed responses fail without request replay or worker replacement.
  Twelve malformed-wire regression cases were observed failing before the fixes; sixteen new
  controls and the focused 517-test set then passed. Worker/contracts source remains the live-tested
  `75c0568` version. These host changes have offline evidence only; they were not installed,
  live-tested or timed again. The [report](superpowers/acceptance/reports/2026-10-29-network-write-native-rejections-live-verification.md)
  records their final full-suite/coverage gate separately.
- **Timing** (audit `durationMs`, `full` mode, disposable fixture; medians in ms): five discarded
  warm-ups and three measured rounds of N1–N5 used installed source `75c0568`, before the host
  follow-up. The
  [before input](https://github.com/Czarnak/tia-portal-mcp/blob/docs-archive-2026-10-30/docs/superpowers/acceptance/reports/inputs/2026-10-27-network-write-timing-before.md)
  and [after input](https://github.com/Czarnak/tia-portal-mcp/blob/docs-archive-2026-10-30/docs/superpowers/acceptance/reports/inputs/2026-10-29-network-write-timing-after.md)
  retain the frozen requests, project inventory and collection protocol.

  | Case        | Root before | Root after | Item sum before | Item sum after | Remainder before | Remainder after |
  | ----------- | ----------: | ---------: | --------------: | -------------: | ---------------: | --------------: |
  | N1          |     113,088 |     72,668 |             968 |            681 |          112,120 |          71,987 |
  | N2          |     627,273 |     81,174 |         516,709 |         11,385 |          114,207 |          69,790 |
  | N3          |     115,959 |     75,940 |           6,945 |          1,319 |          109,932 |          74,267 |
  | N4 `dryRun` |      57,230 |     70,591 |               0 |              0 |           57,230 |          70,591 |
  | N5          |     113,739 |     74,545 |           4,383 |          5,638 |          109,356 |          68,907 |

  Each column's median is independent; remainder is root duration minus item-duration sum for
  each sample, not a direct planning measurement. N2 root time fell 87.1%, while N4 root time
  rose 23.3% and N5 item time rose 28.6%. Cache and machine/session state were uncontrolled
  between collection windows, so these observations do not establish universal or causal gains.

- **Retained limits:** a same-call connect then delete uses the initial snapshot for the delete
  guard; it does not include the new connection. Fresh duplicate-IP/PROFINET-name writes were
  accepted and public `compile_check` was silent; that tool compiles PLC software only. The
  maintainer separately observed hardware-compile collision diagnostics. The literal
  `Invalid PN Name!` was accepted/normalized, with a prior maintainer clean-compile observation.
  These accepted/compile-silent observations remain evidence, not new native-rule emulation.
  Native acceptance outside the recorded matrix and HMI/VCI migration remain open; inspect failed
  items with `network_read` before retrying because applied properties can remain.

## Completed: hmi_write native rejections (2026-10-30)

The [ADR-0012](adr/0012-portal-as-rejection-authority.md) and
[scoped acceptance report](superpowers/acceptance/reports/2026-10-30-hmi-write-native-rejections-live-verification.md)
record write contract 2.0, read contract 1.1, typed Siemens errors with conditional partial outcomes,
three retained guards and shared `trusted`/`superseded` verification. Planning uses initial,
sequential public-read evidence and caller-order simulation, with no per-item re-plan or automatic
post-write reads/Validate. Callers inspect state, Validate and compile in the HMI UI separately.

- **Removed:** Task 5's frozen production/FakeWorker count was +215/-564. The final aggregate
  against analysis baseline `0b2640a` is +255/-569 across 19 production/FakeWorker files, net -314.
  `HmiWriteVerifier.cs` removes 277 lines; the domain policy adds 40. Later changes include the R1
  shared-verifier fix and captured fixtures, so these totals describe different checkpoints.
- **Qualification:** all 35 standalone cases ran on installed `.112`/`96a28b7`: 21 O1 rejections,
  three O2 accepted invalid alarms, five healthy controls, two worker refusals and L1–L4. R1's
  outcome-bearing `target_not_found` partial update is separately live-qualified on `.113`/`31d1a44`:
  earlier success becomes `superseded`. R2 bounds reuse of the 35-case evidence; it is not a full
  `.113` rerun. R3 records the maintainer's six repeated-compile waivers. Five fresh standalone UI
  compiles and the L5 local-session compile are captured; L4's two missing-tag errors are expected.
  L5 restores its full inventory without save/check-in. Its terminal helper exit is unknown after
  interruption; canonical cleanup/restoration evidence and subsequent maintainer actions remain distinct.
- **Offline gate:** 7,644 Release default tests pass with no failures/skips; linked host/contracts
  coverage is 12,311/12,952 lines (95.05%, above 80%). The serial stub build has no errors and the
  existing seven warnings. The real-assembly package/verifier pass; packaging-category tests were
  not required because packaging/product project files did not change.
- **Timing:** five discarded warm-ups and 15 measured calls replay the frozen H1–H5 workloads on
  `.113`. The [before input](https://github.com/Czarnak/tia-portal-mcp/blob/docs-archive-2026-10-30/docs/superpowers/acceptance/reports/inputs/2026-10-29-hmi-write-timing-before.md)
  used installed `75c0568`, not analysis baseline `0b2640a`; the
  [after input](https://github.com/Czarnak/tia-portal-mcp/blob/docs-archive-2026-10-30/docs/superpowers/acceptance/reports/inputs/2026-10-30-hmi-write-timing-after.md) records
  that deviation, the two client changes and unchanged workload bytes. Medians are in milliseconds:

  | Case        | Root before | Root after | Item sum before | Item sum after | Remainder before | Remainder after |
  | ----------- | ----------: | ---------: | --------------: | -------------: | ---------------: | --------------: |
  | H1          |     119,492 |     12,117 |          12,775 |          6,365 |          106,717 |           5,385 |
  | H2          |     574,416 |    128,725 |         363,268 |         69,850 |          170,527 |          34,924 |
  | H3          |     160,490 |     33,934 |          16,995 |          6,843 |          143,325 |          28,036 |
  | H4 `dryRun` |      95,049 |     34,542 |               0 |              0 |           95,049 |          34,542 |
  | H5          |     142,877 |     17,824 |          16,124 |          5,862 |          126,753 |          11,962 |

  Each median is computed independently; remainder is root minus item sum per sample. Root medians
  are 63.66–89.86% lower in these observations. Three samples, variable native/cache/session state
  and the non-equivalent baseline prevent universal or isolated causal performance claims. All 107
  client calls succeed; final independent status, saved hash and installed binary hashes are unchanged.

- **Retained limits:** no native O3 was detected in the captured comparisons. Broader races, Portal
  loss during HMI mutation and cleanup/transport faults were not induced. Connection-only assignment,
  the read-side error-evidence gap and optional delete-planning alarm-read removal remain open above.
  A setter may partially mutate before its stage appears in `appliedProperties`; inspect failed items
  before retrying. PLC content-importer error flattening remains open.

## Completed: vci_write native rejections (2026-11-01)

[ADR-0014](adr/0014-vci-write-native-rejection-contract.md) records why VCI adopts the native-rejection
and shared-verifier policy. The [scoped report](superpowers/acceptance/reports/2026-11-01-vci-write-native-rejections-live-verification.md)
qualifies local-branch source commit `4057b44a` and the installed matching package; live evidence was
committed locally as `7e704176`. These are local branch commits, not a published PR or release.

- **Delivered:** write contract `2.0`, read `1.0`, typed engineering failures and bounded leaf
  diagnostics; the VCI error-contract and shared-verifier follow-ups above are closed. The former
  explicit export collision scans are removed: Portal owns overwrite behavior. Exact shared roots,
  directory segments and containment remain guarded, and the complete XML path diagnostic is
  corrected. Dependents are not planned or re-planned; shared verification uses workspace-wide
  `trusted`/`superseded` without native read-back.
- **Qualification:** all 20 final variants across C1–C10/L1–L6 pass. All 21 measured timing calls
  qualify under the unchanged Stage 0 validators, with 103 exact canonical-document/audit pairs.
  Final observations preserve six workspace inventories, all 216 base mapping records (`Equal`),
  1,249 file hashes and the independently checked saved-project hash; the project remained open
  and unmodified. Two stopped setup attempts were corrected and retained separately, as the report
  describes; no candidate product source changed.
- **Timing:** root medians in seconds, baseline → candidate: T1 3.313 → 0.528 (−84.1%),
  T2 12.726 → 10.103 (−20.6%), T3 15.797 → 11.151 (−29.4%), T4 0.039 → 0.042 (+3 ms),
  **T5 74.073 → 87.047 (+17.5%)**, **T6 22.214 → 25.124 (+13.1%)**,
  T7 261.084 → 154.438 (−40.8%). Synchronization regressed in these measurements. Three samples
  per workload on one machine do not establish universal gains or an isolated causal effect.
- **Retained limits:** the occupied-key candidate cases used matching valid file copies, whose
  bytes stayed unchanged; destructive overwrite of differing content and companion deletion were
  not newly exercised. No live 25-failure/cap/trimming case, broader-format/directory-name matrix,
  crash, timeout, race or Portal-loss probe ran. The malformed-XML import qualifies only the
  observed two-candidate outcome, followed by targeted compiles. F28/F29 remain open observations
  above; independent reads remain necessary before retrying failed or possibly partial items.

## Completed: Q1 Network qualification probe retirement (2026-11-02)

Retired the worker-only `probe_network_object_attributes`, `probe_io_system_qualification`, and
`probe_subnet_lifecycle_mutations` routes and their probe-only request/result members, services,
and probe-specific tests. Historical acceptance reports, raw evidence inputs, and frozen review
records remain unchanged. This supersedes Q1's earlier retention decision in
[ADR-0011](adr/0011-fail-closed-surface-and-portal-loss.md).

Public Network operations and their native execution paths are unchanged. `update_io_system`
remains unshipped and needs its own guarded-pipeline implementation and scope-specific public-path
live acceptance. Future IO-system work can use the retained qualification evidence; the retired
worker routes are unavailable.

## Completed: Q5 redundant worker confirmation removal (2026-11-02)

Removed `WorkerRequest.Confirm`, the host's constant assignments, and the worker's
Network, PLC and lifecycle confirmation fences, including the obsolete
"Set confirm=true" diagnostics. Worker requests no longer carry a confirmation flag.
Host and worker access-policy authorization, project-binding checks, native Portal
confirmation handling and lifecycle user confirmation in the guarded host pipeline remain.

The request-serialization regression covers the retired wire member; existing access-policy,
Multiuser selector, public-schema and lifecycle confirmation tests cover the retained boundaries.
Obsolete subnet fence/forwarding assertions, the fake-worker confirmation fence and the retired
Multiuser selector case were removed. Qualification is offline because this removes a constant
internal gate without changing native engineering calls.
The frozen simplification review remains a historical record.

## Completed: Portal loss during block import (2026-12-16)

Portal loss during temporary source registration or deletion, final target lookup or re-export
reaches the worker's `portal_lost` classification. The worker also rechecks cached evidence of
Portal disposal during the current execution for wrapped block import failures and preserves any
available `blockImportOutcome`. When compilation establishes Portal loss, the worker preserves
the import outcome and skips the final read. When source generation establishes Portal loss,
the worker keeps the original failure even if native cleanup also fails and removes local staging.

Offline worker tests inject Portal loss during block import and final checks. Fake-worker tests
cover binding invalidation, batch stop and refusal of the next project write with `binding_conflict`
until an explicit rebind. Live Portal interruption during a block update remains unverified.

## Completed: diagnosis-address messages in hardware reads (2026-12-17)

`read_hardware_config` with `includeIoDetails` no longer adds one or two messages per interface
and port ([#293](https://github.com/Czarnak/tia-portal-mcp/issues/293)). A negative start address
or length on a `Diagnosis` address is null without a message; on other I/O types it keeps its
message. A `Context` that Portal reports as not supported (`EngineeringNotSupportedException`)
is null without a message, as in `TagTableReader`. Offline tests cover both helpers; a read-only
live check on TIA Portal V21.1 through the V21 API is described in the pull request.

## Completed: superseded writes with an unreadable name (2026-12-22)

An HMI create or rename, or an `add_network_device`, can succeed while its resulting name cannot be
read back. Such an item is now identified by the name it requested, so a later change to the same
object marks it `superseded` instead of leaving it `trusted`. A later tag table delete also checks
these tags. A failed `add_network_device` without an observed device still supersedes nothing,
because it may not have created one.

The fallback can match too much if Portal chose another name. That is the safe direction: a
superseded entry keeps `success:true` and only asks the caller to inspect current state.

Offline tests cover the HMI and Network cases. No recoverable name-read failure has been observed
live. If a tag's name is still unreadable when its table is deleted, the worker cannot confirm that
the tag belongs to the table and the tag write stays `trusted`.

## Completed: partial `update_tag` failures (2026-12-22)

When Portal rejects one property of an `update_tag`, the changes made before it stay in the project.
The worker now reads the tag again after such a failure, and the failed item reports a `tagState`
check whose `applied` rows list those changes. An earlier write to the same tag in the call points
to that check. The original error is unchanged and nothing is rolled back. See
[ADR-0032](adr/0032-failed-plc-tag-updates-report-applied-properties.md).

Refused addresses, data types and names were
[verified live](superpowers/acceptance/reports/2026-12-22-update-tag-partial-failure-live.md) on an S7-1500. An
unsupported external-access flag was not. If the tag cannot be read before the update or after the
failure, the item still has no verification entry.
