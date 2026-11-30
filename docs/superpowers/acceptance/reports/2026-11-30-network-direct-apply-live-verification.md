# Network direct apply live verification

November 30, 2026. TIA Portal V21 build `2100.0.121.1`. The frozen PR3 candidate was built from `ba7dbbbb` against the installed V21 Openness references. The frozen contract `2.0` baseline used product source `079bc42c`. The MCP runs used the same disposable standalone project in `full` mode. [Network operations reference](../../../SupportedOperations/NETWORK_OPERATIONS_SUMMARY.md)

## Direct Openness and MCP replay

Eight direct Openness cases covered all five public Network write operations. Duplicate device and subnet names and a malformed address raised `EngineeringTargetInvocationException`. Repeating deletion on the disposed test subnet handle raised `EngineeringObjectDisposedException`. An incompatible connection raised after the address and mask changed. A colliding subnet rename and its native transaction commit returned normally, while the original name remained. Assigning a duplicate IP returned normally and both test nodes then had that IP. The native probe restored the fixture after each case. Duplicate IP detection remains a TIA hardware compilation responsibility. The [October Network report](2026-10-29-network-write-native-rejections-live-verification.md) records the maintainer's prior hardware compilation result.

The five MCP replay cases passed on both frozen builds.

| Case | Verified behavior |
| --- | --- |
| L11c | The address and mask landed before the incompatible subnet connection was rejected. MCP retained the typed partial settings and skipped the following item. |
| L3 | The colliding rename returned `postcondition_failed`. A fresh read confirmed the original name. |
| L12 | All five writes completed in caller order. The later subnet deletion superseded rename verification. |
| L13mini | The successful create survived the malformed address rejection. The final item skipped. |
| L14 | Preview retained five effects and the connected-delete advisory. The full hardware snapshot and project status matched preflight. |

PR3 returned empty apply effects and retained preview effects. Canonical responses matched the recorded audit texts and SHA-256 values. Each apply was discarded without saving, and the project was reopened and verified against its original hardware snapshot and saved hash.

## Matched benchmark

The four workloads were one valid IPv4 change, the L12 mixed apply, a connected subnet deletion, and the exact L12 request with `dryRun:true`. Each build and workload had one discarded warm-up and three recorded trials. Workload order rotated by round and build order alternated within pairs. Every sample used a fresh host with identical settings. Client timing covers the MCP write request and response capture. Startup, readbacks and restoration are outside the timed interval.

| Workload | MCP elapsed, 2.0 → 3.0 | Audit root / summed items, 2.0 → 3.0 | Canonical response bytes, 2.0 → 3.0 |
| --- | ---: | ---: | ---: |
| IPv4 only | 75.191 → 0.870 s | 75.163 / 0.781 → 0.849 / 0.792 s | 1,535 → 803 |
| Mixed apply | 80.709 → 8.420 s | 80.684 / 6.955 → 8.368 / 8.219 s | 6,397 → 2,473 |
| Connected delete | 77.639 → 2.294 s | 77.618 / 1.208 → 2.270 / 2.206 s | 2,322 → 721 |
| Mixed preview | 74.664 → 72.165 s | 74.629 / 0.000 → 72.140 / 0.000 s | 4,106 → 4,106 |

These medians describe this fixture and schedule. The client and audit intervals differ. The audit item total is the median of the summed item times for each trial. The private captures retain each sample and the item-level durations.

## Offline worker traces

The same requests ran through the frozen hosts with a FakeWorker and synthetic project binding. The counts cover calls inside `network_write`.

| Workload | Worker methods on both builds | `read_hardware_config`, 2.0 → 3.0 | Total calls, 2.0 → 3.0 |
| --- | --- | ---: | ---: |
| IPv4 only | `configure_network_device` once | 1 → 0 | 2 → 1 |
| Mixed apply | `create_subnet`, `add_network_device`, `configure_network_device`, `update_subnet`, `delete_subnet` once each | 1 → 0 | 6 → 5 |
| Connected delete | `delete_subnet` once | 1 → 0 | 2 → 1 |
| Mixed preview | Hardware snapshot only | 1 → 1 | 1 → 1 |

## Restoration and scope

All 32 trials passed. Each of the 24 applies was discarded without saving. The next trial started against the exact verified clean binding and saved project hash. Focused reads checked that edits had landed and that the relevant state was restored. The eight previews left the project clean. Full hardware snapshots before and after the schedule matched the archived fixture. A separate file read confirmed the original saved SHA-256 after the run, and the project remained open and unmodified.

An initial warm-up sourced an intentionally malformed IPv4 from a historical preview. TIA refused it with an empty applied subset. A fresh read confirmed the fixture was clean with the original address and saved hash. The complete benchmark used the valid address previously observed landing before the L11c connection refusal. The interrupted warm-up contributed no measurements to the benchmark.

Live scope was standalone Portal in full mode. Local sessions, read-write mode, hardware compilation, Portal crashes and a later item targeting a newly allocated native ID from the same request were outside this run. The offline suite covered direct apply, ordered failures, worker evidence, budget handling and same-call dependencies. The final stub suite passed 9,689 non-packaging tests.
