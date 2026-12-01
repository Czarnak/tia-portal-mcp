# HMI direct apply live verification

## Candidate and fixture

PR4 `d7b8a8cf` and its pre-PR4 baseline `72e33eb6` were published separately in Release against the installed TIA Portal V21 Openness assemblies. Both the Portal executable and `Siemens.Engineering.Base` had file version `2100.0.121.1`. The benchmark selected between the two frozen builds by their host DLL and worker SHA-256. Both apphosts reported server version `1.0.0.0` and had the same executable hash. The baseline exposed HMI write contract `2.0` and PR4 exposed `3.0`. HMI read remained `1.1`.

| Build | Host DLL SHA-256 | Worker EXE SHA-256 |
| --- | --- | --- |
| Baseline | `a0556ca14002e9fdd3bed14ee94008f4e829a7cdb4a4e5ef8ce71023ca84a545` | `d83010e054a9be0bb59b5806330ad7c137ca02daec2a615a99096a21e200e7d0` |
| PR4 | `ff95c29430d33d7a6948e396fb9af2acf0e4120fdc81aba696711339625a354e` | `d5e9ca577e3555445dc4f95a6ac47bf75276a370026a06dd010ece40293ec867` |

The live run used the already-open, clean disposable standalone `.ap21` from the [October acceptance](2026-10-30-hmi-write-native-rejections-live-verification.md). The exact path, Portal PID, saved file hash, request arguments, raw MCP results and audit records are retained locally. The selected Unified HMI started with nine tag tables, 101 tags and four alarms. The other Unified HMI provided a separate owner control. All calls were serial through MCP stdio.

## Candidate functional checks

| Case | MCP result and fresh observation |
| --- | --- |
| L1, all nine writes | Eleven items succeeded across the nine operation names. The batch created and renamed a table and a tag, updated a discrete alarm, and deleted the intended tag, analog alarm and table. It returned four trusted and seven superseded entries and empty effects. Both device and software selectors resolved to the same owner. The surviving discrete alarm had the expected trigger tag, bit and priority and passed named Validate. The old page cursor returned `snapshot_unavailable`, and a fresh page succeeded. |
| P15-create, native setter rejection | The attempted bound-tag create reported `engineering_rejected` with `EngineeringTargetInvocationException` at `DataType` after `Create`, `Connection` and `PlcTag`. The outcome reported `cleanup:deleted`; fresh `get_tag` confirmed absence and the selected HMI inventory matched the baseline. |
| P14, native delete rejection | Deleting the built-in table reported `engineering_rejected` with `EngineeringTargetInvocationException` at `Delete`, with an empty completed stage list. Fresh inventory confirmed the table and children were unchanged. |
| L2/L3, ordered stop and matched preview | The preview returned 12 effects and left the project clean with an unchanged HMI inventory. Apply kept five successful prefix items, failed item six at duplicate tag `Create`, and skipped the six-item suffix. The failure carried `engineering_rejected` and `EngineeringTargetInvocationException`; apply returned empty effects and the shared partial-write guard. Fresh reads confirmed the renamed prefix tag and the original duplicate target. |
| R1, partial multilingual update | Rename completed, and the next `Comment` stage reported `target_not_found` on the unavailable culture. Fresh reads confirmed the new name and first culture's updated text, with the other cultures unchanged. The existing discrete alarm's trigger followed the renamed tag. The earlier update was superseded and the final table creation was skipped. |
| L4, referenced deletes | Preview returned the table-contents and referenced-tag advisories. Both deletes succeeded with empty effects and no preview guards. Fresh reads confirmed that the table and both tags were gone. Separate Validate calls on the two surviving alarms reported the missing `RaisedStateTag` references. |
| P19, accepted unresolved reference | Portal accepted a discrete alarm with a nonexistent alarm class. It landed with the submitted class, and named Validate reported `AlarmClass`. The test used a free trigger bit so the class finding was isolated. |
| Current owner and target | An omitted HMI selector with two Unified owners produced `target_ambiguous` without a change. A separate batch created a table in an existing group, reported `target_not_found` on the next item's absent tag, and skipped the final item. Fresh inventory showed only the new grouped table. |
| Analog, read-write control | Create and update succeeded with no elicitation. The original trigger remained in place, the threshold read back as `System.Double` 41 and the priority as 2. Named Validate returned no findings. A separate read-write delete succeeded. |

The 13 functional HMI receipts comprise 11 applies and two previews. Apply outcomes total 24 successful, six failed and eight skipped items. Expected item failures returned `phase:applied`, `success:false`, root `error:null` and MCP `isError:false`. All HMI receipts matched audit v2, including requested operation order and item statuses. The decoded canonical text matched structured content, and the response hash matched the exact returned UTF-8 bytes. The two read-write writes had `confirmation.by:none` and `outcome:not_requested`.

## Offline worker traces

Each frozen host received the exact tracked [H1–H4 workload JSON](../../../../scripts/timing/workloads/hmi-write.json) through MCP while a synthetic FakeWorker replaced the native worker. A relay adapted only the fake-side project path and HMI alias. The counts exclude handshake, binding and fixture setup and measure host-to-worker RPCs. The traces preserved mutation method order and the H4 planner read order.

| Workload | HMI 2.0 planner reads | HMI 3.0 planner reads | Mutation RPCs in each build |
| --- | ---: | ---: | ---: |
| H1, internal tag create | 1 | 0 | 1 |
| H2, mixed ten-item apply | 6 | 0 | 10 |
| H3, referenced table delete | 5 | 0 | 1 |
| H4, exact H2 input preview | 6 | 6 | 0 |

## Matched live benchmark

Each workload uses the tracked H1–H4 arguments on the same saved fixture. The schedule uses one excluded warm-up and three measured trials per build and workload. Workload order rotates and build order alternates within pairs. Each trial starts a fresh host with identical settings. Client time covers the MCP request and response. Startup, binding, independent state reads and restoration are outside the timed interval. The audit wall and item times come from the corresponding write audit. Each sample records the exact canonical response length in UTF-8 bytes.

Times are median seconds with the observed minimum and maximum in brackets. The sample size is three per row. Byte lengths were constant within each row.

| Workload | Contract | Client seconds | Audit wall seconds | Summed audit item seconds | Canonical UTF-8 bytes |
| --- | --- | ---: | ---: | ---: | ---: |
| H1 | 2.0 | 12.9 [11.1–17.2] | 12.9 [11.1–17.2] | 6.6 [6.0–9.1] | 1,257 |
| H1 | 3.0 | 6.1 [5.9–9.4] | 6.0 [5.9–9.4] | 6.0 [5.8–9.3] | 837 |
| H2 | 2.0 | 120.4 [118.2–160.0] | 120.3 [118.2–159.9] | 87.1 [86.3–108.6] | 10,325 |
| H2 | 3.0 | 81.6 [79.3–93.4] | 81.6 [79.3–93.4] | 81.5 [79.2–93.3] | 5,461 |
| H3 | 2.0 | 32.8 [32.3–51.0] | 32.8 [32.3–50.9] | 6.2 [6.2–8.4] | 1,831 |
| H3 | 3.0 | 6.2 [5.9–10.9] | 6.2 [5.8–10.9] | 6.1 [5.7–10.8] | 850 |
| H4 | 2.0 | 32.1 [31.1–51.5] | 32.1 [31.1–51.5] | 0.0 | 5,042 |
| H4 | 3.0 | 37.6 [32.5–51.3] | 37.6 [32.4–51.3] | 0.0 | 5,042 |

All 32 trials passed, and all 32 captured response hashes matched audit v2. The three apply workloads ran faster and returned smaller responses on this fixture. Across all four H4 pairs, `contractVersion` was the sole changed response field. The recorded H4 time ranges overlap.

## Restoration and scope

The functional cases used the same saved project SHA-256 and exact verified Portal binding. After independent landed-state reads, each of the nine case groups was discarded without saving and the same project was reopened. Rebound status was clean and the selected HMI inventory matched the baseline. The second Unified owner's inventory matched its baseline in the captured checks. The L1 and analog clients stopped after completed apply responses because of read-back assertion errors. Fresh sessions inspected the existing results and completed cleanup without replaying either write.

Each of the 24 benchmark applies was discarded and restored. Complete selected-HMI inventories after each reopen matched the baseline and the eight previews left that inventory and the clean project status unchanged. A separate file read confirmed the original saved SHA-256 after the benchmark. A fresh candidate client bound to the exact same Portal PID and project path after the benchmark client exited. It confirmed the project remained open and clean and the selected-HMI inventory still matched. Each frozen build still matched its 60-file SHA-256 manifest.

The standalone live run covers all nine operation names and three representative native rejections on this V21 fixture. The previous qualification covered the [wider native behavior matrix](2026-10-29-hmi-write-checkpoint-probes.md). PR4's full offline suite passed 9,753 non-packaging tests, covering local-session routing, injected Portal loss, transport faults and other paths outside these live cases. This run used public Validate for the named HMI checks. Candidate HMI UI compilation, a live local session, isolated connection-only assignment and broader member rebinding remain unqualified here.
