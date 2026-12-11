# ADR-0030: Import compile diagnostics carry compiler text, owner and object

**Status:** Accepted
**Decided:** 2026-12-11 **Recorded:** 2026-12-11
**Area:** plc
**Current home:** [block-update outcome evidence](../SupportedOperations/IMPORT_EXPORT_OPTIONS_SUMMARY.md#block-update-outcome-evidence)

## Context

The wave-2 truthful block-import outcome rule (ADR-0001) redacted compiler descriptions and paths
from `importOutcome.compileReport`; callers had to run `compile_check` to learn why compilation
failed. Source block imports and type updates compile the whole PLC, so their report also mixes
errors from unrelated blocks. A caller could not tell from the outcome whether its own object
failed (issue #268). `compile_check` already returned compiler text through a sanitizer, and the
compiler's `Path` is only each node's own label, so ownership must come from the tree shape.

## Decision

- Import outcomes keep compiler descriptions and paths at `compile_check` parity, through one
  shared sanitizer for both tools: worker staging names and drive/UNC paths are removed, control
  characters become spaces, project labels stay. This supersedes ADR-0001's description-redaction
  rule, as ADR-0029 narrowed its exception rule.
- Ownership is structural. The PLC node is the depth-1 node, or the depth-2 node below a depth-1
  node labelled with the compiled PLC's device name (PC-based controllers). The node two levels
  below it is the UI-language category, never compared. The target is the node whose labels below
  the category equal the target's exact user-group chain and whose own label is
  `Name (<letters><digits>)` for a block or `Name (UDT)` for a type. Its subtree is `target`.
- When the target is located, every kept row gets `owner` `target` or `other`, and the PLC gets
  `targetErrorCount`/`otherErrorCount` (other errors count only rows with an `object`). When it is
  not located (software units, unprobed label shapes), rows stay untagged and the counts are null:
  the server never claims `other` it cannot prove.
- Each kept row gets a conditional `object`: the nearest object label with its group chain
  (`Group/Sub/Name (FC1)`), never the category. Container rows with empty descriptions are dropped
  and rows are ranked (target problems, other problems, target information, rest).
- The outcome uses fixed worker limits (1,024 characters per field, 32,000 diagnostic text,
  200 messages, 48,000 serialized) under the 60,000 item-budget floor. Budgets are not passed to
  the worker. `compile_check` rows and `sharedCompilations` are unchanged.
- Rejected: matching owners by message text or by `Path` alone, which is localized and not unique.

## Consequences

- One `plc_write` result says whether the written object compiled, with Portal's own text.
- Counts are walk facts: later size trimming does not change them, but a truncated walk nulls
  them, and target rows past the message limit can be lost.
- New tree shapes fail safe to untagged rows; each needs live evidence before it is recognized.

## Evidence

- [Live acceptance, 2026-12-11](../superpowers/acceptance/reports/2026-12-11-import-compile-diagnostics-live.md):
  XML patch, source block update and type update on TIA Portal V21, the device-node tree shape,
  and unchanged `compile_check` rows.
