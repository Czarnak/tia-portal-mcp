# Type updates succeed independently of the whole-PLC compile (#261): live acceptance, 2026-12-10

## Scope

- TIA Portal V21 with a disposable standalone project that the owner had open in a UI Portal.
- A locally built server from branch `fix/plc-compile-evidence-261-268` (commit `7055739e`),
  built against the installed V21 assemblies and run in full mode. A minimal stdio MCP client
  drove it, one session per call group, each session starting with a default `bind_project`.
- One existing top-level PLC UDT (three members with comments, start values and attributes) on an
  F-capable S7-1500 PLC. The baseline whole-PLC compile succeeded with 0 errors.
- To reproduce #261, the run added a throwaway SCL FC, then replaced its body with an assignment to
  an undeclared variable. After that, `compile_check` on the PLC reported `Error` with one error,
  located in that FC.
- The project was never saved. The run's own cleanup restored the starting state; see below.

## Results

Each type update changed only a comment and was followed in the same call by `create_tag_table`.

| Case                                 | Type item                     | `importOutcome`                                                                                                                                    | Next item                        | Verification vs. fresh `get_type_content` |
| ------------------------------------ | ----------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------- | -------------------------------- | ----------------------------------------- |
| XML, type comment changed            | succeeded                     | `completed`/`success`, `targetMutationCommitted:true`, `compileStage:"failed"` (plc-scope report, 1 error), final read succeeded, `not_applicable` | ran (see note)                   | `contentHash` equal                       |
| Source, member comment added         | succeeded                     | as above, `temporarySourceState:"removed"`                                                                                                         | succeeded                        | `contentHash` equal                       |
| XML, repeated with a valid next item | succeeded                     | as the first row                                                                                                                                   | succeeded                        | `contentHash` equal                       |
| XML, unknown `AttributeList` element | failed `engineering_rejected` | `importStage:"unknown"`, `importResultState:"unavailable"`, `compileStage:"unavailable"`, final read succeeded, `targetPresent:true`               | skipped `earlierOperationFailed` | `contentHash` reported, unchanged         |

- Root `success` was true for the two clean success rows, and false for the rejection and for the
  first XML row (see note). Every call returned `phase:"applied"`, `error:null`, `isError:false`.
- The rejection carried `engineeringError` `EngineeringTargetInvocationException`, verbatim from
  `PlcTypeComposition.Import`. The message named the unsupported attribute at
  `SW.Types.PlcStruct`. `failure.message` stayed the fixed summary.
- Note: the first XML row's `create_tag_table` omitted `plcName` and failed `target_ambiguous`,
  because the project has several PLCs. That was a request error in the run, not a product defect.
  The item was still attempted after a type update whose compile had failed. The third row
  repeated the case with a valid next item.

## Cleanup

One call restored the original UDT XML and deleted the throwaway FC and the two created tag tables.
In that call the restore item again succeeded with `compileStage:"failed"`, because the broken FC
was deleted after it, in the same call. Afterwards:

- `compile_check` on the PLC reported `Success` with 0 errors.
- Both XML and source hashes of the UDT equalled their baseline values exactly.

The first, failed `create_tag_table` created nothing.

## Observations

- Each successful outcome reported `compileDetailsOmitted:true`. The bounded outcome keeps 20
  compiler messages, errors first; Portal returned more for the whole PLC. The error that mattered
  stayed in the outcome.
- The type route's fixed summaries still say "Block import did not complete.", even for a PLC
  data type.
- Successful type calls took 81–132 s end to end, including the whole-PLC compile and the
  verification export. Timing was not the subject of this run.

## Not covered

- Portal loss during the final type read (unit-tested only).
- Library-linked types, nested-folder types, and a rejected source-format type generation.
