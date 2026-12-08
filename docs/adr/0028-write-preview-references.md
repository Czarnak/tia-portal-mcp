# ADR-0028: Preview references restore exact write requests through normal apply

**Status:** Accepted
**Decided:** 2026-12-05   **Recorded:** 2026-12-05
**Area:** write-safety
**Current home:** [Apply from a preview](../SupportedOperations/PROJECT_OPERATIONS_SUMMARY.md#apply-from-a-preview).

## Context

Descriptive previews and actual execution share request validation and a pinned binding, while
nonprompting execution resolves current state at the point of use. Clients need a way to apply the
exact request they previewed without reconstructing the arguments from display fields. A preview's
effects cannot establish that the same targets, content or consequences still hold at apply time.

## Decision

- Store the immutable canonical request in the host session. Scope each opaque `previewId` to one
  tool, the original project binding snapshot, and the worker runtime epoch. Issue it only when the
  delivered preview preserves required evidence and has no block guard. Shortened diagnostics may
  qualify. Include the encoded ID in the response budget before publishing it.
- Restore the request through the original tool with apply intent and acquire the pinned lease on
  the original binding. Check context and expiry during preparation and at the first mutation send
  boundary. Use normal access, target and content checks, lifecycle and Library confirmation, and
  the existing ordered execution and verification paths. Resolve a PLC patch's hash and anchors
  on its execution turn.
- An unbound open or create can retain an existing Portal-only attachment. The worker checks that
  attachment's identity before selecting an owner and across the selection. When this server has
  yet to observe a Portal, the original context is unbound and the first attachment uses the normal
  lifecycle selection rules.
- Bound the session store to 16 entries and 16,777,216 combined canonical UTF-8 request bytes,
  including reservations and in-flight claims. Entries expire 10 minutes after publication using
  monotonic time. The store uses random IDs with `wp1_` followed by 43 unpadded base64url characters
  from 32 random bytes. It acquires each claim exclusively and keeps entries in memory only.
- Retire the claim after success or possible mutation. Whole-attempt proof that no mutation request
  was sent and no operation-owned change occurred permits one retry after a failed apply. A
  pre-dispatch decline or cancellation with no change preserves that failure count. Finalize every
  claim after execution, including a failure to compose or deliver the response.
- Record the reference and invocation arguments in the existing write audit. A reference apply that
  restores a request records the restored arguments as well. If a validly formed reference is
  unavailable, audit the invocation arguments and leave the restored arguments absent. Store the
  exact canonical response and its hash. Decide retirement from the execution outcome before
  composing the response.
- Report an unavailable reference as `validation_error`, not `binding_conflict`, so callers do not
  mistake an expired, consumed, mismatched or otherwise unclaimable ID for an unbound project.

## Consequences

All 63 operations across 11 tools use one reference mechanism. Applying by reference preserves
direct apply semantics, including ordered stops and partial results, and retains confirmation for
the existing prompting operations. The reference does not carry a native handle or a saved
executable plan. Switching away and back invalidates a reference. A worker or Portal restart or
recovery invalidates the old context. A new server session starts with an empty store.

Library uses write contract `2.1`. The other write contracts retain their unreleased versions.
Read and compilation contracts are outside this change.

## Evidence

The [PR6 milestone matrix](../superpowers/acceptance/reports/2026-12-05-pr6-write-milestone-acceptance.md)
records the direct, preview and confirmation behavior on which this design builds. The
[PR7 live qualification report](../superpowers/acceptance/reports/2026-12-06-pr7-preview-references-live-qualification.md)
records installed V21 reference evidence, the dispatch fix, and unverified cases.
