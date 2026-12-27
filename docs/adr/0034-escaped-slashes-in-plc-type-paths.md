# ADR-0034: PLC type paths escape a slash inside a name, for reads only

**Status:** Superseded by [ADR-0035](0035-escaped-plc-type-writes.md)
**Decided:** 2026-12-25 **Recorded:** 2026-12-25
**Area:** plc
**Current home:** [PLC operations](../SupportedOperations/PLC_OPERATIONS_SUMMARY.md)

## Context

PLC data types can have a `/` in their name; vendor device libraries ship such types. `typePath` uses
`/` as its separator, so these types could be listed but not read
([#291](https://github.com/Czarnak/tia-portal-mcp/issues/291)). The reporter showed on V21.1 that
Openness itself finds and exports them. The limit was the path syntax of this server.

## Decision

Inside a `typePath` segment, `%2F` is a slash and `%25` a percent sign. Every other `%` stays literal,
so existing paths keep their meaning unless a name holds one of these two sequences. The escape is
accepted for reads. `plc_write` rejects it.

Rejected alternatives:

- `\/` or `//`: they keep a `/` inside a segment, which breaks every place that splits a path string, and
  JSON decodes `\/` to a plain `/`.
- A `{ nodeType, name }` selector as in `read_cross_references`: it adds a second address field, while
  results and write evidence still need an unambiguous string.
- Matching literal names when a folder is missing: folder `A` with type `B` and type `A/B` can both exist,
  and the caller could not choose between them.

## Consequences

- `PlcTypeAddress` holds real names. A path built from them must be escaped before it is parsed again.
- Writes stay closed because worker evidence, planned paths and staging file names carry raw names. A
  write could change the project and then fail its own evidence check. This is a limit of the server,
  not a claim about TIA Portal; XML import with
  `ImportOptions.None` accepted such names, other native writes are untested.
- Block paths, tag folder paths and HMI group paths have no escape.

## Evidence

- Reporter's direct Openness test: [#291](https://github.com/Czarnak/tia-portal-mcp/issues/291).
- [Live verification](../superpowers/acceptance/reports/2026-12-25-issue-291-type-path-slash-live.md) on V21.1.
