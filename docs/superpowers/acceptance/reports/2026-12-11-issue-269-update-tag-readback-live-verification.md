# Issue #269 PLC tag update read-back live verification

The local candidate reproduced the Portal side effect from issue #269 and reported it as one
`unrequestedChange` on `externalAccessible`. The update and its verification both succeeded.
Both spellings of a standalone UDT name produced an empty difference list on the corrected build.

## Setup

- TIA Portal V21, build `2100.0.121.1`, with an offline S7-1500 CPU 1516-3 PN/DP in a separate
  disposable standalone project. The project already contained a synthetic UDT and a timing tag.
- Both local Release builds used the installed V21 Openness references and ran in `full` mode.
  The baseline was `6b90a98e` with `plc_write` contract `3.0`. The initial candidate was
  `ca90d0b0` and the corrected candidate was `a6c5db59`, both with contract `3.1`.

## Reproduction and controls

A Byte tag at `%MB1000` started with all three external-access flags set to `false`. A single
`update_tag` renamed the tag, set its data type to `Word`, and set `externalWritable` to
`true`. The item returned `succeeded` and the `tagState` check contained one difference.

| Property | Kind | Requested | Before | Observed |
| --- | --- | --- | --- | --- |
| `externalAccessible` | `unrequestedChange` | null | `false` | `true` |

The item result omitted `before`, `observed`, and `readBackError`. A fresh
`list_tag_tables` read showed the new name, `Word`, `%MB1000`, and the final values
`externalAccessible=true`, `externalVisible=false`, and `externalWritable=true`.

| Control | Observed result |
| --- | --- |
| Set an external-access flag to its current value | `tagState` with an empty difference list. |
| Update the same tag twice in one batch | First item `superseded`, second item `tagState`. |
| Rename to another tag's name in the same table | Item failed with `postcondition_failed` and zero verification entries. A fresh read confirmed the original tag and its other requested property retained their starting values. |
| Recoverable read-back failure | No failure was provoked in live Portal. `PlcWriteExecutionEvidenceTests` covers recoverable before and after read failures. `PlcWriteVerifierTests` and `PlcGuardedWriteMcpTests` cover successful `trusted` verification and its diagnostic. |

## Spelling probes

Each request succeeded and returned a `tagState` check. `<UDT>` denotes the same synthetic PLC
type in both UDT rows.

| Requested value | Observed value | Mismatch |
| --- | --- | --- |
| `word` | `Word` | No |
| `<UDT>` | `"<UDT>"` | No |
| `"<UDT>"` | `"<UDT>"` | No |
| `Array[0..1] of Word` | `Array[0..1] of Word` | No |
| `Array [0 .. 1] of Word` | `Array [0 .. 1] of Word` | No |
| `%mw1018` | `%MW1018` | No |
| `%MW 1022` | `%MW1022` | No |

Portal returned the UDT name with quotes in both cases. The initial candidate reported a
`dataType` mismatch for the unquoted request. The owner confirmed that the added quotes are
normal. Commit `a6c5db59` treats one enclosing quote pair as equivalent for a matching
standalone UDT name. The corrected build repeated the entire spelling matrix and controls.
Both UDT requests succeeded and returned empty difference lists.

## Timing

The timing harness ran the same single-item workload on each build. It reasserted the Byte data
type and the existing `externalWritable=false` flag on a timing tag. The corrected candidate
repeated the measurement against the same saved fixture in a new disposable Portal instance.
The harness reopened the fixture before every run and checked the file hash and tag inventory.
Each cohort included
one discarded run followed by 20 measured samples. The per-item times come from the write audit,
and p90 uses the nearest rank among the 20 samples.

The initial baseline attempt exposed a validator assumption that every apply includes one
preview effect per item. PLC direct apply returns `effects:[]`. Commit `c69fd4c4` corrected the
validator for the 3.x PLC contract, and its 13 self-tests passed before both cohorts ran.

| Metric | Baseline median | Candidate median | Median delta | Baseline p90 | Candidate p90 | p90 delta |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Per-item write audit time (ms) | 809.5 | 785.5 | −24.0 | 1,040 | 951 | −89 |
| Total write audit time (ms) | 812.0 | 787.0 | −25.0 | 1,042 | 953 | −89 |

Both cohorts used the same saved fixture hash. The archive validator passed for each cohort
with 21 write/audit pairs, 23 inventory reads, 63 lifecycle checks, and 20 measured samples.
The measured per-item median and p90 both decreased, within the plan's 50 ms increase budget.
The initial candidate's measurements remain in the preceding report revision at commit `0818fbc1`.

## Restoration

Deleted the synthetic acceptance tag table and its nine tags (the renamed Word tag, the collision
target, and the seven spelling probes). A fresh `list_tag_tables` response matched the
pre-test inventory across both original tables. The timing tag kept its starting values, and
the final inventory reads matched across both cohorts. The disposable Portal instance was closed
without saving the last timing operation. The saved project hash still matched both cohorts.
