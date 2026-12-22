# ADR-0032: Failed PLC tag updates report the properties already applied

**Status:** Accepted
**Decided:** 2026-12-22 **Recorded:** 2026-12-22
**Area:** plc
**Supersedes:** [ADR-0031](0031-plc-update-tag-property-read-back.md) for failed `update_tag` items
**Current home:** [PLC execution and verification](../SupportedOperations/PLC_OPERATIONS_SUMMARY.md#execution-verification-and-audit)

## Context

`update_tag` sets name, data type, address and external-access flags one after another. When Portal
rejects one of them, the earlier changes stay in the project. ADR-0031 gave a failed update no
verification entry, so the caller saw the rejection without the changes that preceded it.

## Decision

- After a recoverable failure the worker reads the tag again and returns the states from before the
  update and after the failure in its execution evidence. The original failure is unchanged.
- The host reports a `tagState` check for the failed item. `tagStateDifferences` also contains
  `applied` rows for requested properties that changed to the requested value.
- The check has `success:true`, as for failed content items. The failure stays on the item and
  root `success` stays `false`.
- An earlier item on the same tag is `superseded` by the failed update, which verifies the final state.
- If either state cannot be read, or Portal is lost, the item has no verification entry.
- Listing the setters that returned was rejected: Portal can ignore or adjust a value without an error.
- Rolling back was rejected: it adds more writes that can fail.

## Consequences

- Callers can see a partial update without a separate read. They still decide how to repair it.
- Other failed non-content operations have no verification entry.
- `update_user_constant` can also fail after its data type was applied and does not report it.

## Evidence

- [Live verification](../superpowers/acceptance/reports/2026-12-22-update-tag-partial-failure-live.md)
  records the native refusals and the independent reads. Implementation commit `504dc1f0`.
