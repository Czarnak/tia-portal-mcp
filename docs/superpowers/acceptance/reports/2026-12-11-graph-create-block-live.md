# GRAPH `create_block` (#260): native probes and live acceptance, 2026-12-11

## Scope

- TIA Portal V21 Update 3 with a disposable standalone project that the owner had open in a UI
  Portal. The project holds four PLCs; the run used `Software_PLC` (PC-based S7-1500 software PLC)
  and `PLC_1` (S7-1500 in an ET 200MP station).
- Native probes: the standalone helper in `scripts/probes/plc-graph-create/`, built against the
  installed V21 assemblies, attached to the exact Portal PID. It calls Openness directly, with no
  MCP host or worker. Raw output is kept in
  [inputs/2026-12-11-plc-graph-create/](inputs/2026-12-11-plc-graph-create/README.md).
- MCP acceptance: the `tia-mcp` global tool installed from branch `fix/graph-create-260` (commit
  `6f2da89b`, version `4.6.0-local.80.g6f2da89b`) in full mode, driven through the client's
  `tia-portal` tools after a default `bind_project`.
- The project was never saved. Every probe and MCP run deleted the blocks it created; see Cleanup.

## Native findings

The native outcome and the fresh postcondition (lookup, language, number, consistency) were
recorded separately. Compiles ran on the single block and only as diagnostics.

| Case | Native call | Native outcome | Postcondition |
| --- | --- | --- | --- |
| P1 | `PlcBlockComposition.CreateFB(name, true, 1, ProgrammingLanguage.GRAPH)` | `EngineeringTargetInvocationException`: "The action "Create block" only supports the programming language 'ProDiag'." | no block |
| P3 | `Blocks.Import` of the FB document the generator emitted before the fix (no compile unit) | `EngineeringTargetInvocationException`: "The CompileUnit of a GRAPH block should not be empty." | no block |
| P2 | `Blocks.Import` of a renamed export of a GRAPH FB the owner created in the TIA UI, same CPU and cross-CPU in both directions | returned an `FB` | GRAPH, inconsistent until compiled; compile 0 errors, 2 warnings (empty step, empty transition) |
| P4 a | as P2, reduced: no `DocumentInfo`, multilingual items self-closed, member `Comment`/`StartValue` marked `Informative` removed, full interface kept | returned an `FB` | as P2; export after compile equals the UI-created block's export apart from `Created`, `Name`, `Number` |
| P4 b, d | as a, with an empty interface (with or without the `GRAPH_BASE` section) | returned an `FB` | compile fails: "The input parameter ACK_EF is not declared in the interface." |
| P4 c, e | empty interface and no `Supervisions`/`Interlocks`/`AlarmsSettings` | schema rejection: `Step` requires `Supervisions` | no block |
| P4 f | as a, with members flattened to `Name`/`Datatype`/`Version` | returned an `FB` | compile 0 errors, but the 24 system parameters lose `ExternalAccessible/Visible/Writable=false` |
| P4 g1, g2 | the production template (variant a, `AutoNumber` instead of `Number`), twice per PLC | returned an `FB` | free numbers assigned (15, 16 and 2, 3); compile 0 errors, 2 warnings; export after compile equals the UI-created block's export apart from `Created`, `Name`, `Number` |

The UI-created block's exports from the two PLCs differ only in `Created` and `Number`, so one
template serves both CPU families. No case raised a Portal confirmation.

## MCP acceptance

| Call | Result |
| --- | --- |
| `plc_write` dryRun, `create_block` FB GRAPH on `Software_PLC` and `PLC_1` | `phase:"preview"`, two `create_block` effects, a `previewId` |
| apply by that `previewId` | both items succeeded: FB14 on `Software_PLC`, FB1 on `PLC_1`; the creation postcondition compile reported no errors |
| dryRun and apply, `create_block` FC GRAPH | root `validation_error` "GRAPH is supported only for function blocks (FB).", no effects, no `previewId` |
| dryRun `create_block` OB `graph` (lower case), apply OB GRAPH | the same root `validation_error` |
| `plc_read` `get_block_content` of both new blocks | succeeded with a `contentHash`: `ProgrammingLanguage` GRAPH, `GraphVersion` 6.0, `Step1` (initial) and `Trans1`, the system parameters with their `SystemDefined` access flags; Portal restored the parameter comments in the four project languages |

`plc_read` also warned that the human-readable document export failed because Portal reported
the GRAPH block as know-how-protected. This is Portal's `ExportAsDocuments` message for any GRAPH
FB and is outside #260.

## Cleanup

- Probe runs deleted their own `ZZ_P260_*` blocks in a `finally`. One probe run stopped on a
  malformed prepared input after its first case, before cleanup; its block was deleted on both PLCs
  by the helper's `--cleanup-only` mode. The helper now parses every input before any mutation.
- The MCP run deleted both `ZZ_L260_GraphFb` blocks with `delete_block`; fresh `get_block_content`
  then reported `target_not_found` for both. A final read-only helper scan found no GRAPH FB in any
  PLC, and `Software_PLC` held its original 569 blocks.
- The two GRAPH FBs the owner created in the UI as the template source were removed by the owner.
