# TIA Portal V21.1 live qualification

The server found the V21.1 installation without an override and completed the tested project,
PLC, Network, Unified HMI, library and VCI workflows on V21.1. Two defects appeared. Portal crashes
when it lists the VCI mappings of one real project. A GRAPH block import was reported as failed
although it succeeded; that is fixed and was verified live.

## Setup

- TIA Portal V21.1, build `2101.0.147.1`, with a user interface. V21 was not installed.
- Release build of commit `c6e54fda`, compiled against the installed `21.0.0.0` references. Host
  SHA-256 `5b04f771…2dd55`, worker SHA-256 `bf4ceab7…ed70`. Calls went through an MCP stdio client in
  `read-only` and `read-write` mode. The client answered the confirmation prompts.
- Project A: a large real V21.1 project (name withheld) with two ET 200SP PLCs and Unified HMIs. The
  original was only read. All writes went to a copy.
- Project B: a copy of a small V21 `.ap21` project with an S7-1500 PLC and a Classic HMI, later saved
  as `.ap21_1`.

## Discovery and binding

- `doctor` selected Portal V21.1 through the registry key `Openness\21.1` and reported no failure.
- `list_portals` failed before the change because `Siemens.Engineering.Base, Version=21.0.0.0` could
  not be loaded. It now lists the running Portal.
- `bind_project` bound with no path and with the `.ap21_1` path. The same path ending in `.ap21` returned
  `target_not_found` and attached to nothing.

## Workflows on V21.1

| Area        | Passed                                                                                                                                                                    |
| ----------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Lifecycle   | Save, save-as, close, open and create with `.ap21_1`; compressed archive as `.zap21_1` and uncompressed archive; a requested `.zap21` suffix was replaced with `.zap21_1` |
| Prompts     | A declined save and a declined library creation changed nothing                                                                                                           |
| PLC reads   | Tree, SCL, OB, data block and type content, cross-references. Three large XML exports and one full tag list were omitted by the response budget                           |
| PLC writes  | Create SCL, LAD, GRAPH and OB blocks, a type, tag table, tag and constant; update, patch and delete                                                                       |
| Compile     | Whole PLC in both projects and one block                                                                                                                                  |
| Network     | Hardware, object and catalog reads; create, rename and delete a subnet; add a device; set its address, PROFINET name and subnet                                           |
| Unified HMI | Device, connection, alarm-class, screen and alarm reads; create, update and delete a tag table, tag and discrete alarm                                                    |
| Library     | Create, save, archive (`.zal21_1`), close, open and retrieve a global library (`.al21_1`); create a folder and a master copy; create and release a project type           |
| VCI         | Create and delete a workspace; export; list mappings with status; sync in both directions; delete a mapping; keep the workspace across save and reopen                    |

Exports from V21.1 carry `<Engineering version="V21.1" />`. Portal imported them back, and it imported
the server's embedded V21 templates.

A duplicate block name, an invalid IP address, an unknown device type and a duplicate HMI tag each
returned `engineering_rejected` with Portal's message. An outdated content hash stopped the write
before the import.

## V21 projects in V21.1

- The `.ap21` project opened without a prompt. Saving it unchanged succeeded and left the file unchanged.
- After a change, `save_project`, and `close_project` and `archive_project` with saving enabled, failed with
  `worker_operation_failed`. Portal reported that saving "would change the minimum required version from
  TIA Portal V21 to TIA Portal V21.1". The file, the open project and the binding stayed as they were.
- `save_project_as` then wrote an `.ap21_1` copy that contained the change. The `.ap21` file kept its hash.
- Archiving the unchanged project produced a `.zap21` that contains an `.ap21`.

## Portal crash while listing VCI mappings

`vci_read` `list_workspaces` ended the Portal process in project A and again in its copy. The server
returned `portal_lost` and invalidated the binding. The original project file kept its hash and had no
unsaved changes.

Portal's crash reports for both runs name `Siemens.Automation.Vci.Openness.ProjectNavigationExtensionProvider`:
`GetWorkspaceMappedObjects` → `HandleInvalidOperationException` → `CreateMappedWorkspaceObjectBrowsable` →
`First`, with `Sequence contains no elements`. The worker reaches it by reading
`workspace.MappedObjects.Count`. `list_mappings` for an unknown workspace name returned normally in the same
project, so listing workspace names alone did not crash Portal.

The same calls worked in project B, so the crash depends on the project's mapping data. Which mapping
causes it is unknown. Whether V21 crashes on the same data was not tested.

## GRAPH block import

Writing a GRAPH block's own XML back imported and compiled, but the item failed with
`postcondition_failed` and stopped the call. The read-back used only `ExportAsDocuments`, which Portal
refused for this block. Commit `e8c81494` also accepts the SimaticML export. New offline tests failed
before the fix and pass after it.

A build of that commit (host SHA-256 `6f61ebb2…1214`, worker SHA-256 `a7c6b321…15e8`) repeated the
update in project B. The item succeeded with `finalReadStage: succeeded`. A patch of the same block also
succeeded, its new version was read back, and the next item in that call ran.

## Other observations

- Renaming a tag in a mapped tag table left Portal's VCI status at `Equal`, so `sync_to_workspace` skipped
  it. Changing a type or adding a tag was detected.
- Replacing a mapped block with `plc_write` removed its VCI mapping, as already recorded on V21.
- After `sync_to_project` imported a LAD block, an XML read returned only the `.s7dcl` document.

## Not covered

- Multiuser local sessions on V21.1, including `.als21_1` and `.amc21_1`.
- A machine with V21, or with V21 and V21.1. V21 has only the automated tests for this change.
- `SimaticSD` export, Safety changes and hardware downloads.

## Restoration

The original of project A kept its SHA-256 and stayed closed after the crash. No test library or
workspace was created in it. All copies, archives and libraries were in a temporary folder.
