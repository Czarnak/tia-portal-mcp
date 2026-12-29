# Compiler invocation failures on TIA Portal V21.1 (#304)

**2026-12-29 · [Issue #304](https://github.com/Czarnak/tia-portal-mcp/issues/304) · [PR #327](https://github.com/Czarnak/tia-portal-mcp/pull/327)**

A real source import succeeded while the subsequent whole-PLC compiler invocation failed.
The import report preserved the same safety-permission explanation as a direct `compile_check`.
Both calls returned the PLC software name, device name and fixed diagnostic note.

## Setup

The installed `tia-mcp` package was `4.8.0-local.48.g1b5dedcb`, built from `1b5dedcb`.
The project reported TIA Portal V21.1 and STEP 7 Professional V21.1. The installed V21.1
`Siemens.Automation.Portal.exe` file version was `2101.0.147.1`. The client bound by path and
process ID to an already open project copy. Project and controller identifiers are withheld.

The initial whole-project `compile_check` returned all three PLCs with zero errors and 77 warnings.
TIA skipped the already consistent safety program. A direct `compile_check` on the main safety
FB then returned `state: "Error"`, zero counts, no message rows and a 228-character
`plcs[].engineeringError` string. The normal program block returned a compiler result with one
warning and no `engineeringError`.

## Four live imports on the same F-CPU

Each `plc_write` contained a single source-format `update_block_logic` for a temporary, uncalled
standard SCL function. Each used a fresh source export hash and a preview. This route ran a
whole-PLC compile after each import. The project owner made the safety edits between trials.

| Source and safety state | `compileStage` | Compiler evidence |
| --- | --- | --- |
| Valid assignment, safety program already consistent | `succeeded` | TIA skipped safety recompilation. 0 errors, 77 warnings. |
| Undeclared local variable, safety program already consistent | `failed` | 1 error, 75 warnings. TIA attributed the undefined tag to the temporary function (`owner: "target"`). |
| Valid assignment after a safety edit, compilation permitted | `succeeded` | TIA compiled the main safety FB and four related blocks and checked the F-runtime group. 0 errors, 77 warnings. |
| Same valid assignment after another safety edit and logout before compilation | `unavailable` | The invocation threw before returning a compiler result. The PLC entry carried the safety-permission reason. |

All four imports returned `importStage: "completed"`, `importResultState: "success"`,
`targetMutationCommitted: true` and `finalReadStage: "succeeded"`. Fresh source reads matched
the verification hashes. The first three reports omitted `engineeringError`, including the
report with the ordinary compiler error.

## Logged-out case

The write item succeeded and its `result.importOutcome.compileReport.plcs[0].engineeringError`
matched the direct safety-block failure character for character. The reason included this sentence.

> The requested action cannot be performed because permission to modify the safety program is missing either on F-CPU or project level.

The PLC state was `Error` with no message rows. The zero error and warning counts were fallback
values because TIA supplied no compiler result. The fixed note remained
“Compilation failed; compiler details are unavailable.” The outcome reported
`compileDetailsOmitted: false`. The root error and item failure were both null.
The MCP text and structured representations agreed.

## Cleanup and limits

The worker reported `temporarySourceState: "removed"` for every import. After each test sequence,
the temporary function was deleted and a fresh PLC-wide lookup returned `target_not_found`.
The project remained open and unsaved with its last saved timestamp unchanged. The client
did not edit safety logic, download to hardware or run another compile after the logged-out case.

The live exception contained no filesystem path. Unquoted drive and UNC paths with spaces,
Unicode truncation and report overflow were tested with offline fixtures. The live imports
covered single SCL source updates on V21.1. XML imports, type imports, shared compilation,
V21 and persistence after saving and reopening remain outside this check.
