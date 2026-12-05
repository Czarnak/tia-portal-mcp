# ADR-0027: Full-mode project lifecycle applies directly with execution admission checks

**Status:** Accepted
**Decided:** 2026-12-05   **Recorded:** 2026-12-05
**Area:** write-safety
**Supersedes:** The plan-before-apply requirement in [ADR-0004](0004-guarded-single-call-write-pipeline.md)
for nonprompting project lifecycle calls.
**Current home:** [Project operations](../SupportedOperations/PROJECT_OPERATIONS_SUMMARY.md#lifecycle-operations)
and [Architecture](../ARCHITECTURE.md#guarded-lifecycle-contract).

## Context

Project lifecycle used descriptive planning for full-mode writes. The plan contained both
information for a confirmation prompt and facts that determine whether execution can proceed.
It also supplied destination and source information to result decoding.

## Decision

- Run direct admission under the pinned binding lease for all six lifecycle tools in full mode.
  Keep the cross-destination open probe for source ownership, dirty state and preservation.
  Keep strict dirty-state reads for archive and close without save. Apply occupied-destination guards
  for create and save-as and archive containment before dispatch. Reuse the guard decisions and
  satisfy the dirty-close acknowledgement by policy.
- Build an execution expectation from the normalized request and pinned source. Validate the worker
  result against that source or the requested destination. Open, create and save-as must pass this
  destination check before a new verified binding is published. Preserve local-session provenance,
  owner continuity, and the worker's adjacent identity checks.
- Keep descriptive effects for previews and prompting calls. Read-write issues one confirmation
  form for every eligible actual lifecycle call and compares consequences and guards again after
  acceptance. A drift refusal stops before dispatch.
- Use lifecycle contract `2.0`. Actual full-mode calls have `effects:null`. Required guards,
  typed attempts, fresh verification after successful mutation, and the audit record remain
  available. Direct preparation refusals retain root errors or block reports and skip the operation
  in audit.

## Consequences

Consumers that use descriptive effects can request a preview. Full-mode save, create, save-as,
same-path standalone open, and archive or close with save need no descriptive source status
probe. A rejected or malformed transition result can represent a possible mutation, so the caller
must inspect the current project before retrying.

Library keeps its direct content execution and its single read-write batch confirmation when
any global-library lifecycle item is present. `compile_check` keeps its own direct path.
