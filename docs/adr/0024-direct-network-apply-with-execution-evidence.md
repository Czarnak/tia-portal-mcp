# ADR-0024: Network apply resolves current targets without descriptive planning

**Status:** Accepted
**Superseded in part by:** [ADR-0025](0025-direct-hmi-apply-with-execution-evidence.md) for reserving preview guard space at admission; the other decisions remain in force.
**Decided:** 2026-11-30   **Recorded:** 2026-11-30
**Area:** network
**Supersedes:** [ADR-0004](0004-guarded-single-call-write-pipeline.md)'s Network plan-before-apply requirement; its shared pipeline, binding and audit decisions, and [ADR-0003](0003-network-domain-identity-and-subnet-lifecycle.md)'s exact fail-closed identity, remain in force.
**Current home:** [ARCHITECTURE: Canonical safety flow (network writes)](../ARCHITECTURE.md#canonical-safety-flow-network-writes); [Network operations summary](../SupportedOperations/NETWORK_OPERATIONS_SUMMARY.md)

## Context

Network apply read one whole hardware snapshot, built descriptive effects and bound each item to the
prepared target before dispatch. The snapshot dominated apply time, made unrelated unreadable
evidence an execution dependency, and identified results from the preview model rather than from
what the worker touched. [ADR-0023](0023-direct-plc-apply-with-execution-evidence.md) had already
replaced the same pattern for PLC with execution evidence.

## Decision

- Actual Network writes forward the original validated selectors. The worker resolves current targets and dependencies immediately before each item and rechecks them next to the native call. Preview keeps the one-snapshot planner and its guards.
- Verification and supersession use typed worker execution evidence: the observed device, node or subnet identity and a monotonic `none`/`possible` mutation state stamped before the first native mutation. The host validates it before decoding and treats rejected or missing evidence as possibly mutated.
- Supersession keys follow observed ownership: node keys nest under their device key, and a successful connection also keys the subnet it joined.
- Delivery space for a configure item's possible carried failure result, and for preview guards, is reserved at admission so a predictable budget refusal never stops a call after earlier items ran.
- The subnet-rename check remains the only Network native-behavior guard; semantic refusals stay with Portal.

Rejected alternatives:

- Keep planning before apply: the snapshot cost and descriptive dependency would remain.
- Infer identity from request spelling or success alone: bare selectors, aliases and partial configure failures make that unreliable.
- Refuse an unfit recovery reserve per item at dispatch: it is predictable from the request and would leave a partial write.

## Consequences

- Later items can use objects created earlier in the call. The first failure keeps the applied prefix, skips the rest and never rolls back or replays; effects belong to previews.
- Initial selector misses report `target_not_found`/`target_ambiguous`; drift between preparation and the native call reports `postcondition_failed`.
- Workers must advertise Network execution evidence in the handshake, and new Network mutation methods must stamp evidence before their first native mutation.
- Live scope and remaining limits are in the verification report and the [improvement log](../IMPROVEMENT_LOG.md).

## Evidence

- Rollout: PR #248, branch `feat/network-direct-apply`, commit `def5ec1` (contract 3.0).
- [PLC direct apply](0023-direct-plc-apply-with-execution-evidence.md) and [Library apply separation](0017-library-writes-apply-without-planning.md).
- [Network direct apply live verification](../superpowers/acceptance/reports/2026-11-30-network-direct-apply-live-verification.md): all five operations through direct Openness and MCP replay, ordered failures, supersession and restoration.
