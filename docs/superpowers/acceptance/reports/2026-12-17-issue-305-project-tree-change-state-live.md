# Issue #305 project-tree change state live verification

The local candidate added `ModifiedDate`, `IsConsistent` and `IsKnowHowProtected` to PLC block
nodes and the same fields plus `InterfaceModifiedDate` to PLC data type nodes. Every value was
readable in both test projects. All other nodes and details were unchanged. In the disposable
project, every change that altered a dependent object's export also changed that object's
`ModifiedDate` or set `IsConsistent` to `false`.

## Setup

- TIA Portal V21.1, `Siemens.Automation.Portal.exe` file version `2101.0.147.1`.
- The baseline was the released tool 4.7.1. The candidate was a local Release build of this branch
  on `ef60691f`, built against the installed V21 Openness references.
- Read checks used `read-only` mode. The change experiment used `read-write` mode in a separate
  disposable project with a CPU 1512SP F-1 PN (`6ES7 512-1SM03-0AB0`, V4.2).
- A second, larger existing project was read only. It held 160 blocks and 75 PLC data types
  (278 tree nodes), had been compiled, and was not modified.

## Values

| Check | Observed result |
| --- | --- |
| Date format | All 310 date values in the larger project ended in `Z`. Objects created in the disposable project at 08:58 local time (UTC+1) reported `07:58` UTC. |
| Readability | No value was omitted. Know-how protected blocks and system blocks, including F-system blocks, reported all three block fields. |
| Unchanged output | Node identities, order, parents and all previous detail values were identical to 4.7.1 in the larger project. |
| `skipped` | Empty in both builds. |

## Change experiment

The disposable project held a UDT, an FB with a static member of that UDT, a global DB with a
member of that UDT, an instance DB of the FB, and an FC that called the instance with a PLC tag as
input. After an initial compile, each step wrote one change and then compiled. Before and after the
compile, the harness read every object's details and its whole-export `contentHash`. "Export" is
the `xml` export for blocks and the `source` export for the UDT.

| Step | Export changed | `ModifiedDate` changed |
| --- | --- | --- |
| UDT: add a member (`update_type_content`) | UDT | UDT (both dates), FB, global DB, instance DB, FC |
| FB: add an input (`patch_block_logic`) | FB, instance DB, FC | FB, instance DB, FC |
| Rename the PLC tag the FC uses (`update_tag`) | FC | FC, but only after compiling |
| FB: change code only (`patch_block_logic`) | FB | FB, instance DB, FC |

The tag rename changed the FC's export at once. Its `ModifiedDate` stayed the same until the
compile, while `IsConsistent` was `false`. In every other step the dates changed when the write
completed, and the compile changed no further date or export. The UDT and code-only steps also
changed dates of objects whose export stayed the same. Renaming a block was not tested, because
`plc_write` has no block rename. Only S7-1500 CPUs were tested; other CPU families were not.

## Timing and size

Each build read all pages of the larger project three times in a fresh process. The first page
includes the snapshot walk.

| Build | Snapshot and all pages | Characters, all pages |
| --- | --- | --- |
| 4.7.1 | 1.37 to 1.40 s | 52,345 |
| Candidate | 2.27 to 2.44 s | 80,609 |

Per block or type, the walk took about 4 ms longer and the response grew by about 120 characters.
`plc_write` planning reads the same snapshot, so its cost grows in the same way. In the disposable
project, the snapshot took about 0.25 s with either build.
