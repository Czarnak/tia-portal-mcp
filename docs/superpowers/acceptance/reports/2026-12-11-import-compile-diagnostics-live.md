# Owner-attributed import compile diagnostics (#268): live acceptance, 2026-12-11

## Scope

- TIA Portal V21 (UI language English) with a disposable standalone project the owner had open
  in a UI Portal. Its one PLC is a software controller on a PC-based device; the baseline
  whole-PLC `compile_check` succeeded with 0 errors and 0 warnings.
- A first pass ran the installed server built from branch `fix/plc-compile-diagnostics-268` at
  `5d1201ac`. The accepted pass ran a local build of the same branch with the device-frame fix
  (`66d7cd04`), built against the installed V21 assemblies and run in full mode through a minimal
  stdio MCP client; every session started with `bind_project`.
- Throwaway objects: a nested user group pair with an SCL FC inside it, and an SCL FB in the root
  program-blocks group. One existing PLC UDT was re-imported with its own source.
- The project was never saved. The run deleted the throwaway objects; the UDT's source hash after
  the run equals its baseline, and the closing whole-PLC compile again reported 0 errors and
  0 warnings.

## Finding in the first pass: a device node above the PLC node

On this device the compiler message tree starts with the **device** node, then the PLC node, then
the category. The probe project had the PLC node at depth 1. With `5d1201ac`, the target was
therefore never located: rows kept `owner` null, owner counts were null (the D12 fallback held),
and `object` included the category label (`Program blocks/…`). The fix treats the depth-1 node as a
device frame when its label equals the compiled PLC's `deviceName` and the depth-2 label equals its
PLC name; target and object matching then start one level lower. A device named like its PLC
keeps the PLC-rooted shape, and any other depth-1 label stays untagged.

## Results (accepted pass)

| Case | Call                                                               | Kept rows                                                                                                                                                        | Owner counts                              | Result         |
| ---- | ------------------------------------------------------------------ | ---------------------------------------------------------------------------------------------------------------------------------------------------------------- | ----------------------------------------- | -------------- |
| L1   | XML `patch_block_logic` adds `IF THEN END_IF;` to the nested FC    | `Expression expected.` and `Compound part of instruction expected.` as `target`, `object` = group chain + `Name (FC110)`; summary row `other` with `object:null` | `targetErrorCount:2`, `otherErrorCount:0` | pass           |
| L2   | source `update_block_logic` of the valid FB while the FC is broken | FC errors `other` with their own `object`; summary `other`; FB's `Block was successfully compiled.` `target`; unrelated information rows `other`                 | `0` / `2`                                 | pass           |
| L3   | source `update_type_content` of the UDT with the FC still broken   | `The data type was successfully updated.` `target` with `object` = type-group chain + `Name (UDT)`; FC errors `other`                                            | `0` / `2`                                 | pass           |
| L4   | software-unit block                                                | not run: the project has no software unit                                                                                                                        | —                                         | not applicable |
| L5   | `compile_check` on the PLC                                         | rows have only `description`, `path`, `severity`; container rows kept                                                                                            | no owner members                          | pass           |

In every import outcome the container rows were dropped, rows were ranked (errors and warnings
first, target before other), descriptions were Portal's text, and `compileDetailsOmitted` was
`false`. L1's first attempt in the accepted pass failed with `validation_error` because the FC
was still inconsistent from the first pass and Portal refuses its XML export; the case was repeated
on a freshly created FC.

## Not covered

Software-unit targets, localized Portal UI labels, F-blocks under the safety nodes, multiple PLCs
in one report, and truncated walks. See the follow-ups in `docs/IMPROVEMENT_LOG.md`.
