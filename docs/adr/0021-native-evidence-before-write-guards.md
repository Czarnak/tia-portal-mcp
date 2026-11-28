# ADR-0021: Native evidence is required before behavior guards

**Status:** Accepted
**Decided:** 2026-11-28   **Recorded:** 2026-11-28
**Area:** write-safety
**Supersedes:** [ADR-0020](0020-plc-library-instance-write-protection.md)
**Current home:** [Write safety](../ARCHITECTURE.md#8-write-safety)

## Context

[ADR-0012](0012-portal-as-rejection-authority.md) leaves semantic rejection to TIA Portal.
ADR-0020 nevertheless added blanket library-instance guards after limited probes found modal
refusals and successful edits that removed linkage. Independent native qualification later found
explicit refusals or completed operations, sometimes with linkage consequences, without evidence
of a Portal crash or silent requested-operation nonperformance. An undesirable or untested
consequence is insufficient grounds for a server-side semantic veto.

## Decision

Across every write domain, a native-behavior guard requires independent direct-native evidence of
a Portal crash or silent failure to perform the requested operation. Reuse matching live evidence;
probe the exact missing operation independently before adding or broadening a guard. Record the
native return or exception separately from fresh postconditions, partial changes and relevant linkage.

Modal refusal, explicit native rejection, successful unlinking and an untested combination alone
do not justify a behavior guard. Leave native acceptance to Portal and keep untested scopes unqualified.
This supersedes ADR-0020's blanket protection. Request-shape, access, binding, stale-content,
target-identity and lifecycle-confirmation requirements remain separate shared-contract protections.

Rejected alternatives:

- Guard every undesirable consequence: server policy would forbid deliberate native workflows.
- Block every untested combination: uncertainty alone is not evidence of crash or silent failure.
- Qualify only through a guarded public tool: a preemptive block makes native evidence circular.

## Consequences

- New or broadened behavior guards stay scoped to their demonstrated native failure.
- Existing guards are classified against their actual evidence when a write domain is standardized.
- Native qualification supports guard policy; public-candidate acceptance remains a separate gate.
- Explicit refusals and successful mutations with observable consequences can reach callers.
- Untested paths gain neither a behavior guard nor an exemption from the shared write contract.

## Evidence

- [Independent PLC native library-instance behavior](../superpowers/acceptance/reports/2026-11-28-plc-native-write-behavior.md)
- [Historical preemptive guard verification](../superpowers/acceptance/reports/2026-11-28-plc-library-instance-guards-verification.md)
