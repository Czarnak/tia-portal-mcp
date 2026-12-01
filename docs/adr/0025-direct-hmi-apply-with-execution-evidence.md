# ADR-0025: HMI apply resolves current targets without descriptive planning

**Status:** Accepted
**Decided:** 2026-12-01   **Recorded:** 2026-12-01
**Area:** hmi
**Supersedes:** [ADR-0004](0004-guarded-single-call-write-pipeline.md)'s HMI plan-before-apply requirement, and [ADR-0024](0024-direct-network-apply-with-execution-evidence.md)'s reservation of preview guard space at Network admission; the shared pipeline, binding and audit decisions and ADR-0024's other decisions remain in force.
**Current home:** [ARCHITECTURE: HMI writes](../ARCHITECTURE.md#hmi-writes-hmi_write); [HMI operations summary](../SupportedOperations/HMI_OPERATIONS_SUMMARY.md#direct-apply-and-outcomes)

## Context

HMI apply collected the same public-read evidence as a preview, simulated effects and sent the
worker a host-resolved HMI name. The inventory reads dominated apply time, made unrelated
unreadable evidence an execution dependency, and identified verified objects from the preview model
rather than from what the worker touched. [ADR-0023](0023-direct-plc-apply-with-execution-evidence.md)
and [ADR-0024](0024-direct-network-apply-with-execution-evidence.md) had already replaced the same
pattern for PLC and Network with execution evidence.

## Decision

- Actual HMI writes forward the original HMI selector and item selectors. The worker resolves the unique current owner and the target or required group immediately before each item. Preview keeps the one-evidence-set planner and its guards.
- Verification and supersession use typed worker execution evidence: the observed device and software owner, the original, attempted and resulting names, and a monotonic `none`/`possible` mutation state stamped immediately before each native setter, create, delete or text write. The host validates it before decoding and treats rejected or missing evidence as possibly mutated.
- Supersession keys are flat per observed owner, kind and name. A table delete supersedes only tags that earlier items in the same call wrote and the worker observed in that table just before deletion.
- Failed-create cleanup uses the observed created name and is skipped once Portal loss is evident; a fatal loss still returns the partial outcome.
- Write admission reserves only the actual-apply response shape before binding, for HMI and Network alike. A preview's guard and effect reserve is checked after binding but before planner reads, so an apply is never refused for the size of a preview it will not produce.

Rejected alternatives:

- Keep planning before apply: the inventory cost and descriptive dependency would remain.
- Infer identity from request spelling or success alone: bare selectors, case-insensitive aliases and native renames make that unreliable.
- Keep the whole table inventory for delete supersession: only written items carry verification entries, so the extra reads buy nothing.
- Keep reserving preview space at admission: it refuses applies whose actual response fits, and the planner-read saving is kept by checking before planning.

## Consequences

- Later items can use objects created or renamed earlier in the call. The first failure keeps the applied prefix, skips the rest and never rolls back or replays; effects belong to previews.
- Workers must advertise HMI execution evidence in the handshake, and new HMI mutation methods must stamp evidence before their first native mutation.
- An oversized preview is now an audited post-binding `validation_error` rather than a pre-binding refusal.
- Live scope and remaining limits are in the verification report and the [improvement log](../IMPROVEMENT_LOG.md).

## Evidence

- Rollout: PR #249, branch `feat/hmi-direct-apply`, commit `d7b8a8c` (contract 3.0); plan in commit `dbc1423`.
- [PLC direct apply](0023-direct-plc-apply-with-execution-evidence.md) and [Network direct apply](0024-direct-network-apply-with-execution-evidence.md).
- [HMI direct apply live verification](../superpowers/acceptance/reports/2026-12-01-hmi-direct-apply-live-verification.md): all nine operations through MCP, native rejections, ordered failures, supersession and restoration.
