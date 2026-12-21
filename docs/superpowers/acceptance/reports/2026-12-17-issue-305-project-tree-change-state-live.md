# Issue #305 project-tree change state live verification

`browse_project_tree` gains `includeChangeState`, which defaults to `false`. With the option on,
PLC block nodes carry `ModifiedDate`, `IsConsistent` and `IsKnowHowProtected`, and PLC data type
nodes carry the same fields plus `InterfaceModifiedDate`. Every value was readable in both test
projects. With the option off, the nodes were identical to the released 4.7.1. In the disposable
project, every change that altered a dependent object's export also changed that object's
`ModifiedDate` or set `IsConsistent` to `false`.

The report covers two runs. Run B tested the opt-in code from an exact commit. Run A, earlier,
tested a candidate that always read the change state; its timing and size now apply only to
`includeChangeState: true`.

## Setup

- TIA Portal V21.1, `Siemens.Automation.Portal.exe` file version `2101.0.147.1`.
- The baseline was the released tool 4.7.1.
- Run B (2026-12-21): Release build of commit `06813d2ed6bc5505a4a9964aabafaaf4603fa74c` from a
  clean working tree, built against the installed V21 Openness references. The server reported
  `1.0.0+06813d2ed6bc5505a4a9964aabafaaf4603fa74c` as its version. The only later code change on
  the branch before this report is the expected argument list in `StrictArgumentsToolTests.cs`.
- Run A (2026-12-17): local Release build of an uncommitted working tree on top of `ef60691f`,
  built against the same references. Its exact source was not recorded. It read the change state
  on every browse, and review fixes changed the walker afterwards.
- Read checks used `read-only` mode. The change experiment used `read-write` mode in a separate
  disposable project with a CPU 1512SP F-1 PN (`6ES7 512-1SM03-0AB0`, V4.2).
- Run A also read a second, larger existing project. It held 160 blocks and 75 PLC data types
  (278 tree nodes), had been compiled, and was not modified. Run B did not read it.

## Values

| Check | Run | Observed result |
| --- | --- | --- |
| Option off | B | Disposable project, 42 nodes: all nodes identical to 4.7.1. The only addition was the `"includeChangeState":false` member of `result.query`. |
| Option on | B | All 28 blocks reported all three block fields, the PLC data type all four type fields. This includes 21 know-how protected blocks, among them F-system blocks. |
| Continuation | B | A cursor continued with the option omitted. Repeating the cursor with `includeChangeState: false` on a snapshot taken with `true` returned `cursor_filter_mismatch`. |
| Writes | B | Creating the test objects and every step of the change experiment ran through `plc_write` without errors. |
| Date format | A, B | All date values ended in `Z`. In run A, objects created at 08:58 local time (UTC+1) reported `07:58` UTC. |
| Readability | A | No value was omitted in the larger project either. Know-how protected blocks and system blocks, including F-system blocks, reported all three block fields. |
| Unchanged output | A | Node identities, order, parents and all previous detail values were identical to 4.7.1 in the larger project. |

## Change experiment

The disposable project held a UDT, an FB with a static member of that UDT, a global DB with a
member of that UDT, an instance DB of the FB, and an FC that called the instance with a PLC tag as
input. After an initial compile, each step wrote one change and then compiled. Before and after the
compile, the harness read every object's details with `includeChangeState: true` and its
whole-export `contentHash`. "Export" is the `xml` export for blocks and the `source` export for the
UDT. Runs A and B gave the same result.

| Step | Export changed | `ModifiedDate` changed |
| --- | --- | --- |
| UDT: add a member (`update_type_content`) | UDT | UDT (both dates), FB, global DB, instance DB, FC |
| FB: add an input (`patch_block_logic`) | FB, instance DB, FC | FB, instance DB, FC |
| Rename the PLC tag the FC uses (`update_tag`) | FC | FC, but only after compiling |
| FB: change code only (`patch_block_logic`) | FB | FB, instance DB, FC |

The tag rename changed the FC's export at once, and the compile changed it again. Its
`ModifiedDate` stayed the same until the compile, while `IsConsistent` was `false`. In every other step the dates changed when the write
completed, and the compile changed no further date or export. The UDT and code-only steps also
changed dates of objects whose export stayed the same. Renaming a block was not tested, because
`plc_write` has no block rename. Only S7-1500 CPUs were tested; other CPU families were not.

## Timing and size

Each build read all pages three times in a fresh process. The first page includes the snapshot
walk. Characters were counted on the responses re-serialized by the test harness, with a space after
each separator.

| Project | Build | Snapshot and all pages | Characters, all pages |
| --- | --- | --- | --- |
| Larger, run A | 4.7.1 | 1.37 to 1.40 s | 52,345 |
| Larger, run A | Change state always on | 2.27 to 2.44 s | 80,609 |
| Disposable, run B | 4.7.1 | 0.36 to 0.43 s | 9,221 |
| Disposable, run B | `06813d2e`, option off | 0.41 to 0.82 s | 9,250 |
| Disposable, run B | `06813d2e`, option on | 0.43 to 0.49 s | 12,270 |

In run A, the always-on build cost about 4 ms and 120 characters per block or type in the larger
project; this was not measured again with the option. The disposable project is too small to show a
timing difference; the single 0.82 s value did not recur in the other two runs. `plc_write` planning
never sets the option, so its snapshot reads no change state.
