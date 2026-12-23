# TIA Portal V21 regression check

The V21.1 change did not break any tested workflow on V21. The project, PLC, Network, Unified HMI,
library and VCI checks passed. A missing VCI workspace folder did not crash Portal V21. This check
complements the [V21.1 live qualification](2026-12-23-tia-portal-v21-1-live-qualification.md).

## Setup

- TIA Portal V21 Update 3, build `2100.0.121.1`, with a user interface. V21.1 was not installed.
- The packed tool built from commit `8bf9a1c1`, in `full` mode. Host SHA-256 `0aea7968…02bc`, worker
  SHA-256 `c5c6d17c…e573`.
- One disposable `.ap21` project (name withheld) with several S7-1500 PLCs, Unified and Classic HMIs, and
  six VCI workspaces. Test objects were created in the open project, which was then saved under a new
  name. The remaining writes went to that copy.
- A second Portal process with an unrelated project was running. It was listed but never attached.
- The offline suite, built against the installed V21 assemblies, passed (10,537 tests, without the
  packaging tests).

## Discovery and binding

- `doctor` selected Portal V21 through the registry key `Openness\21.0` and reported no failure. This is
  the first observation of that key on a V21 machine.
- With two Portal processes running, `bind_project` bound the requested path. An unbound
  `get_project_status` returned `target_ambiguous`.
- The path of an open `.ap21` project with the suffix `.ap21_1` returned `target_not_found`. The binding
  stayed as it was.

## Workflows on V21

| Area        | Passed                                                                                                                                                                           |
| ----------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Lifecycle   | Save, save-as, close, open and create with `.ap21`; compressed and uncompressed archive; a requested `.zap21_1` suffix was replaced with `.zap21`                                |
| PLC         | Tree, block, type, tag and OPC UA reads; cross-references; create SCL, LAD, GRAPH, STL and OB blocks, a data block, a type, a tag table, a tag and a constant; update and delete |
| Compile     | Whole PLC, with no errors                                                                                                                                                        |
| Network     | Hardware, object and catalog reads; create, rename and delete a subnet; add a device; set its address, PROFINET name and subnet                                                  |
| Unified HMI | Device, tag, alarm, screen, connection, log and runtime-setting reads; create, update, read back and delete tags and a discrete alarm in a new tag table                         |
| Library     | Create, save, archive (`.zal21`, after a requested `.zal21_1`), close, open and retrieve a global library (`.al21`); a master copy; create, release and delete a project type    |
| VCI         | Create and delete a workspace; export; list mappings with status; sync in both directions; delete a mapping                                                                      |

A duplicate block name and an invalid IP address each returned `engineering_rejected` with Portal's
message. An outdated content hash returned `state_changed`.

## GRAPH block import

Portal V21 also refused `ExportAsDocuments` for a GRAPH block that the server had created. A patch of
that block was the first item of a seven-item call. It succeeded with `finalReadStage: succeeded`, and the
other six items ran. The fix in commit `e8c81494` is therefore needed on V21 too.

## Missing VCI workspace folder

The owner reported that the V21.1 crash happened in a project where the folder of one listed VCI workspace
did not exist. That condition did not crash Portal V21:

- `list_workspaces` returned all six workspaces of the project, with 902 mappings, while none of their
  folders existed. `list_mappings` with status returned `WorkspaceFileMissing` for the mappings read in
  three of them.
- In the copy, a new workspace had four mappings with the status `Equal`. After its folder was deleted,
  `list_workspaces` still returned it and the four mappings changed to `WorkspaceFileMissing`. The result
  was the same after the project was saved, closed and opened again.

This does not show whether a missing folder causes the crash on V21.1, or whether V21 would crash on the
data of that project.

## Not covered

- Multiuser local sessions, `SimaticSD` export, Safety changes and hardware downloads.
- A machine with both V21 and V21.1.

## Restoration

The original project was never saved with the test changes and was opened again afterwards. Its file kept
its modification time. All copies, archives, libraries and test workspaces were in a temporary folder.
