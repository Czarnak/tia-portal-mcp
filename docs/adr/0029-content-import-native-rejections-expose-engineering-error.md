# ADR-0029: Content-import native rejections expose a bounded engineering error

**Status:** Accepted
**Decided:** 2026-12-09   **Recorded:** 2026-12-09
**Area:** plc
**Current home:** [PLC failures from TIA Portal](../SupportedOperations/PLC_OPERATIONS_SUMMARY.md#failures-from-tia-portal); [block-update outcome evidence](../SupportedOperations/IMPORT_EXPORT_OPTIONS_SUMMARY.md#block-update-outcome-evidence)

## Context

The block import coordinator translated every recoverable failure of a content import into
`worker_operation_failed` with a fixed summary and the typed `blockImportOutcome`. This followed
the wave-2 truthful block-import outcome rule (ADR-0001): do not echo raw Siemens exceptions.
Other mutation paths already used the shared `WorkerExecution` classification and returned the
bounded `engineeringError`. A caller whose block content Portal refused learned only that the
import did not complete, not why, while other writes, and a refused type import, reported
Portal's reason.

## Decision

- A recoverable Siemens `EngineeringException` from the target invocation of a content import
  (native `Import` or `GenerateBlocksFromSource`, for `update_block_logic` and resolved
  `patch_block_logic`) uses `WorkerExecution.Classify(ex, mutates: true)`:
  `EngineeringTargetInvocationException` is `engineering_rejected`, any other engineering
  exception `worker_operation_failed`.
- It carries `engineeringError` from `WorkerExecution.Describe`, verbatim and bounded (message
  cut at 4,000 characters, inner chain at 8), alongside the unchanged typed outcome.
- `error.message` stays the fixed sanitized summary and warnings stay sanitized. Pre-target
  refusals and post-import observation failures stay `worker_operation_failed` without
  `engineeringError`. `portal_lost` still wins and keeps the outcome without `engineeringError`.
- This narrows the wave-2 rule: verbatim Siemens text appears only inside the bounded
  `engineeringError`, never in `error` or warnings. Compile-report redaction inside the outcome is
  unchanged by this decision.
- Rejected: parsing or rewriting Portal's message, because messages follow the Portal UI language
  and classification uses the exception type only.
- Rejected: redacting the temporary source name from `engineeringError`, because the member is
  verbatim on every write tool.

## Consequences

- Block content imports report native refusals like every other PLC, Network, HMI and VCI
  mutation. A later type-import change can keep `engineeringError` on the same coordinator path.
- Portal's generation message can name the temporary external source node
  (`<block>_tiamcp_<8 hex>`). That name reaches the caller inside `engineeringError`; no file path
  is included. `temporarySourceState` still exposes no node name or path.
- A source with statement-level SCL errors can still generate an inconsistent block and import
  successfully with `compileStage:"failed"`; no `engineeringError` applies there.
- Compile-report redaction remains open for a separate decision (issue #268).

## Evidence

- [Live acceptance, 2026-12-09](../superpowers/acceptance/reports/2026-12-09-content-import-engineering-error-live.md):
  XML import and source generation rejections on TIA Portal V21, the statement-level control case,
  and the temporary-source name in the generation message.
