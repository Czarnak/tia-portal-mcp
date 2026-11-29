# ADR-0023: PLC apply prepares current operations without descriptive planning

**Status:** Accepted
**Decided:** 2026-11-29   **Recorded:** 2026-11-29
**Area:** plc
**Supersedes:** [ADR-0004](0004-guarded-single-call-write-pipeline.md)'s PLC plan-before-apply requirement; its shared pipeline, binding and audit decisions remain in force.
**Current home:** [ARCHITECTURE: PLC writes](../ARCHITECTURE.md#plc-writes-plc_write); [PLC operations summary](../SupportedOperations/PLC_OPERATIONS_SUMMARY.md#plc-writes-plc_write)

## Context

PLC apply used descriptive inventories, simulated effects and dependency replanning both to admit
execution and to identify its results. This made unrelated unreadable evidence deny a write and
made actual execution depend on a preview model. [ADR-0017](0017-library-writes-apply-without-planning.md)
established a shared opt-out for Library; PLC also needs fresh content preparation and truthful
identity and partial-mutation evidence without reconstructing a descriptive plan.

## Decision

- Every actual PLC write prepares its current item immediately before execution under the pinned binding lease. Preview retains descriptive planning; apply neither plans nor replans effects.
- Verification and supersession use internal typed evidence from resolved targets, actual returned creation identities and rename read-back. Possible mutation is monotonic from the first native mutation boundary, including temporary-source registration; cleanup does not erase it.
- Required request, access, binding, target, content-hash and representation checks remain beside the work they protect. A current-state refusal stops its ordered item after earlier items may have succeeded.
- Use the existing worker exchange and shared pipeline. No target-inspection RPC, public evidence envelope or preview execution cache is added; optional hooks preserve other domains' existing behavior.

Rejected alternatives:

- Keep planning before every apply: descriptive evidence would remain an execution dependency.
- Infer identity or zero changes from request spelling, success or an exception category: native aliases, no-ops and partial failures make those inferences unreliable.
- Recreate planning behind an execution inspector: this restores the same inventories and duplicates the pipeline.

## Consequences

- Later items can use earlier creations. A failure preserves the applied prefix, skips the remainder and never causes rollback or automatic replay; planned effects belong to previews.
- Fresh whole-export hashes, patch preparation and original/resolved audit evidence remain required. Existing compilation grouping and read-back policy remain independent of descriptive planning.
- Response budgets govern delivery, not editing admission: complete content with a valid fresh hash is not refused merely because that server would omit the content from a read response.
- [ADR-0021](0021-native-evidence-before-write-guards.md) remains the native-behavior guard authority. Descriptive old-value and descendant requirements and the unsupported singleton veto cannot survive as worker-side substitutes for planning.
- Compilation stays direct, and preview references are outside this decision. Existing import-observation fatal-classification limits remain recorded in the [improvement log](../IMPROVEMENT_LOG.md); this change preserves evidence through already-classified fatal paths.

## Evidence

- Approved rollout: PR #245, commit `4fa0eab1`; focused PLC execution plan: commit `68e08c8c`.
- [Library apply separation](0017-library-writes-apply-without-planning.md).
- [October 8 native OB spike](../superpowers/acceptance/reports/2026-10-08-ob-creation-spike.md): T4b performed the requested duplicate creation and reported multiplicity through full compilation, supporting native authority rather than a singleton veto.
- [Frozen direct-apply candidate verification](../superpowers/acceptance/reports/2026-11-29-plc-direct-apply-live-verification.md): all 15 PLC operations, ordered failure and supersession controls, native singleton creation followed by a separate full-compile error, and scoped restoration.
