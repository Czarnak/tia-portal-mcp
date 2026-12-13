# PLC type create and delete live acceptance

**2026-12-13.** The standalone multi-PLC run recorded 28 passing checks, and a separate single-PLC run passed the unqualified delete case. Native teardown restored the main fixture inventory exactly, and an independent file comparison found the same on-disk project content before setup and after cleanup. Multiuser remains unverified because a local session was unavailable.

## Test scope

The main run used an already-open disposable standalone TIA Portal V21 project (build `2100.0.121.1`) with four PLCs. Native preflight confirmed the primary and secondary test PLCs were offline. The primary PLC had one existing software unit. Setup added a synthetic second unit, a type folder, and the synthetic types, dependent blocks, tag, and library objects needed for the cases. A second PLC hosted the duplicate leaf for the ambiguity test. The tests used the public `plc_write` route for preview and direct apply, with `plc_read` for fresh read-back. The unqualified success case ran against a separate temporary project in a separate Portal process. Native setup confirmed its sole synthetic PLC was offline, and the MCP runner independently verified the single-PLC topology before writing.

The candidate was frozen from `a787d4f5` as `4.6.0-local.107.ga787d4f5`. The timing baseline was frozen from `1c7df5fb` as `4.6.0-local.100.g1c7df5fb`. Both were installed in isolated local directories and reported MCP server version `4.6.0.0`. Windows refused to start the worker from the long installation paths. The verified package payloads were staged in shorter directories, and the staged worker hashes matched the installed binaries.

The authorized Openness access prompts for the baseline worker, candidate worker, and native fixture executables were acknowledged with single-use **Yes**. The InWork deletion raised the blocking Portal dialog **Cannot delete or replace**, code `0026:000074`. The request remained blocked until the dialog was acknowledged with **OK**. It then completed as an item-level `engineering_rejected` with `EngineeringTargetInvocationException`. The standalone native fixture journals recorded zero engineering confirmation events.

## Public cases

A successful create preview reported the requested placement. A successful apply returned verified content, and a fresh export in the submitted format agreed with the verification result. For source preparation refusals, preview described the request and apply returned an item failure with import and compile stages `not_started`. Actual Portal refusals carried a typed `EngineeringTargetInvocationException`.

| Case | Result | Observed outcome |
| --- | --- | --- |
| Create source in root | pass | Preview, apply, and verified source export succeeded. |
| Create source in folder | pass | Preview, apply, and verified source export succeeded. |
| Create source in unit | pass | Preview, apply, and verified source export succeeded. |
| Create XML in root | pass | Preview, apply, and verified XML export succeeded. |
| Create XML in folder | pass | Preview, apply, and verified XML export succeeded. |
| Create XML in unit | pass | Preview, apply, and verified XML export succeeded. |
| Seed the same-path collision | pass | The baseline type was created and freshly verified. |
| Source collision at the same path | pass | Apply returned `validation_error` before import. The existing export matched its baseline. |
| XML collision at the same path | pass | Portal returned `engineering_rejected`. The existing export matched its baseline. |
| Seed the cross-folder collision | pass | The baseline type was created and freshly verified. |
| Source collision across folders | pass | Apply returned `validation_error` before import. The existing export matched its baseline, and the requested folder had no type at the target. |
| XML collision across folders | pass | Portal returned `engineering_rejected`. The existing export matched its baseline, and the requested folder had no type at the target. |
| Source collision differing only in case | pass | Apply returned `validation_error` before import. The existing export matched its baseline, and the requested folder had no type at the target. |
| Same source name in a second unit | pass | Portal returned `engineering_rejected`. The first unit's export matched its baseline, and the second unit had no type at the target. |
| Create in a missing folder | pass | Preview succeeded. Apply returned item-level `target_not_found` before import. |
| Declared source name differs from target | pass | Preview succeeded. Apply returned item-level `validation_error` before import. |
| Create with an unqualified leaf | pass | Preview and apply both returned root `validation_error`. |
| Timed delete preview | pass | One warm-up and three measured `delete_type` previews succeeded with no apply. |
| Delete an unused type | pass | Preview returned `plc_deletes_type` and zero users with complete evidence. Apply succeeded and a fresh read returned `target_not_found`. |
| Delete a type used by DB, FB and nested UDT | pass | Preview listed all three direct users and their reference types. Apply succeeded and a fresh read returned `target_not_found`. |
| Delete a type used by array, FC and tag | pass | Preview listed all three direct users and their reference types. Apply succeeded and a fresh read returned `target_not_found`. |
| Delete a used type in a software unit | pass | Preview listed the unit-local UDT user and its reference type. Apply succeeded and a fresh read returned `target_not_found`. |
| Delete with a PLC-qualified legacy leaf | pass | Preview reported zero complete users and apply succeeded. A fresh read confirmed absence. |
| Delete with an ambiguous unqualified leaf | pass | Preview returned root `target_ambiguous` and apply returned item-level `target_ambiguous`. Fresh exports of both fixture types matched their baselines. |
| Delete a Committed-linked type | pass | Preview reported zero complete users. Apply succeeded and a fresh read confirmed absence. Native follow-up found the Committed version with zero instances. |
| Delete an InWork-linked type | pass | Preview reported zero complete users. Apply returned `engineering_rejected` after the blocking dialog was acknowledged. A fresh read and native follow-up confirmed the instance remained. |
| Delete a missing type | pass | Preview returned root `target_not_found` and apply returned item-level `target_not_found`. |
| Create then delete in one call | pass | The target was absent before preview. Preview linked the second item to the create and reported zero complete users. Apply verified the create as `superseded` and delete as `trusted`. The target was absent afterward. The offline round trip independently checks that the preview makes no usage read. |
| Delete with an unqualified leaf in a single-PLC project | pass | Deterministic create succeeded. Unqualified preview reported zero complete users and apply succeeded. A final deterministic read returned `target_not_found`. The MCP run exited successfully and the on-disk project content matched before and after the run. |
| Create and delete in a multiuser local session | unverified | No local session was available. |

## Direct usage and native postconditions

All seven listed direct users were returned with complete usage evidence. The preview emitted the `plc_deletes_type` guard for each successful usage lookup.

| Delete case | Direct user | Reference type |
| --- | --- | --- |
| DB, FB and nested UDT | Global data block with a UDT member | `TypeInstance` |
| DB, FB and nested UDT | SCL function block with a UDT input | `UsedBy` |
| DB, FB and nested UDT | Nested PLC data type | `TypeInstance` |
| Array, FC and tag | PLC data type whose member is an array of the deleted UDT | `TypeInstance` |
| Array, FC and tag | SCL function with a UDT parameter | `UsedBy` |
| Array, FC and tag | Structured PLC tag in a tag table | `TypeInstance` |
| Unit-scoped usage | Unit-local nested PLC data type | `TypeInstance` |

Before the structured tag was created, the native I/O inventory checked two declared tag ranges and 302 hardware address ranges and identified a disjoint 16-byte reservation. The created synthetic tag returned the expected address and UDT. The public preview verified the tag as a direct user. Native post-delete consistency and compile evidence cover the other six direct users. Each was inconsistent, and each object's scoped compile returned `Error` with one missing-data-type diagnostic.

Native setup verified that each library test type had exactly one linked PLC instance of version 0.0.1 in its intended Committed or InWork state. Separate native observation after the public deletes found that the Committed version still existed with zero instances. The InWork version still existed with one instance. The [native observation receipts](inputs/2026-12-13-plc-type-native-observations.jsonl) retain the setup and follow-up fields.

The earlier direct Openness probe established the untreated native source overwrite, XML duplicate refusal, and linked and referenced deletions. Its [selected native receipts](inputs/2026-12-12-plc-type-native-probe.jsonl) record each native call and its fresh postcondition separately.

## Timing

Both workloads ran in the same project through freshly bound stdio sessions. Each used one discarded warm-up and three measured dry runs. The baseline previews deletion of an existing block. The candidate previews deletion of an unused synthetic type with a usage lookup.

| Workload | Median MCP round trip | Median server audit duration | Measured round trips |
| --- | ---: | ---: | --- |
| Baseline `delete_block` | 13,818.17 ms | 13,812 ms | 13,818.17, 14,603.52, and 13,374.49 ms |
| Candidate `delete_type` | 17,533.68 ms | 17,533 ms | 17,533.68, 15,766.35, and 31,456.92 ms |

The observed median round trip differed by 3,715.51 ms across these two fixture workloads. The calls exercised different targets and planning paths.

## Teardown

The native cleanup removed the synthetic unit and other test objects. Its exact inventory comparison returned `inventoryRestored:true` with zero added or removed entries across the observed software units, groups, types, blocks, sources, tag tables, and library folders. The native run reported `projectSaved:false`, and the independent on-disk comparison agreed.

The isolated Portal was closed after its public run. The temporary changes were discarded at the save prompt, and the verified scratch project directory was removed. The original Portal remained open and the private acceptance logs were preserved.
