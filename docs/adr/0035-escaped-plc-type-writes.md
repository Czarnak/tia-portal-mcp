# ADR-0035: PLC type reads and writes share one escaped path syntax

**Status:** Accepted
**Decided:** 2026-12-27 **Recorded:** 2026-12-27
**Area:** plc
**Supersedes:** [ADR-0034](0034-escaped-slashes-in-plc-type-paths.md)
**Current home:** [PLC operations](../SupportedOperations/PLC_OPERATIONS_SUMMARY.md#plc-data-type-creation-and-deletion)

## Context

The read fix for [#291](https://github.com/Czarnak/tia-portal-mcp/issues/291) left writes closed.
A type named `A/B` and a type named `B` inside folder `A` can coexist. Joining raw names loses that
distinction in deletion previews and execution evidence. A successful mutation could then fail
verification or supersede an unrelated write. Update staging also used the type name as a filename.

## Decision

Keep the single-pass read syntax for every PLC type and type-group operation. Escape each raw
segment when building a path. Compare resolved names as individual segments and keep the original
names in tree selectors, declarations and Openness calls. Use fixed temporary filenames for imports.

Decoding only at dispatch would leave previews and verification ambiguous. A second selector
format would still require an unambiguous representation for paths returned to the caller.

## Consequences

- A caller can reuse a type path across preview, apply and read-back.
- A name containing a literal escape sequence must protect its percent sign on every path input.
- This decision covers PLC type paths only. Other domains keep their own path and filename rules.

## Evidence

- [Read verification on V21.1](../superpowers/acceptance/reports/2026-12-25-issue-291-type-path-slash-live.md)
- [Write verification on V21.1](../superpowers/acceptance/reports/2026-12-27-issue-291-type-writes-live.md)
