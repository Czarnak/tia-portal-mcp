# ADR-0031: PLC tag updates report property read-back

**Status:** Accepted
**Decided:** 2026-12-11   **Recorded:** 2026-12-11
**Area:** plc
**Supersedes:** [ADR-0012](0012-portal-as-rejection-authority.md) for PLC `update_tag` property read-back
**Current home:** [PLC execution and verification](../SupportedOperations/PLC_OPERATIONS_SUMMARY.md#execution-verification-and-audit)

## Context

In issue #269, TIA Portal enabled `externalAccessible` when a caller enabled
`externalWritable`. The update succeeded and returned `trusted`, so callers had to
read the tag separately to discover the change. The worker already held the tag when
it ran the setters.

## Decision

- For successful `update_tag` calls, the worker reads name, data type, logical address,
  and the three external flags immediately before and after the setters. The typed
  evidence stays in the worker response and is removed from the public item result.
- When both snapshots are available, PLC write contract `3.1` reports a `tagState`
  verification check for a completed, non-superseded item. Differences are observational and leave
  execution and verification success as reported by the existing pipeline.
- Compare names ordinally and data types case-insensitively. Treat one enclosing quote
  pair as equivalent for a matching standalone UDT name. Compare addresses after
  removing whitespace and uppercasing. Skip and count unreadable flags.
- A recoverable failure of either snapshot leaves the item successful with a `trusted`
  diagnostic. Portal loss and non-recoverable failures still propagate. A failed
  update has no verification entry. This exception to ADR-0012 applies to `update_tag`.
- A separate host read was rejected because it adds a call and another observation window.
- Failing the operation on a difference was rejected because an update can succeed with
  a Portal-chosen spelling or side effect.

## Consequences

- Callers can distinguish values Portal kept differently from changes the request did
  not specify. The existing rename postcondition still handles silent collision refusals.
- Partial failure evidence and adoption by other PLC tag or user-constant operations
  remain follow-ups.

## Evidence

- [Issue #269 live verification](../superpowers/acceptance/reports/2026-12-11-issue-269-update-tag-readback-live-verification.md)
  records the side effect, spelling cases and timing. Implementation commit `ca90d0b0`
  and UDT comparison commit `a6c5db59` identify the two local candidates.
