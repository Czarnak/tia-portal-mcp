# ADR-0036: compile_check exposes a bounded, sanitized compiler-invocation error

**Status:** Accepted
**Decided:** 2026-12-29 **Recorded:** 2026-12-29
**Area:** plc
**Current home:** [PLC failures from TIA Portal](../SupportedOperations/PLC_OPERATIONS_SUMMARY.md#failures-from-tia-portal)

## Context

When the compiler/service invocation for a `compile_check` target threw a recoverable Siemens
`EngineeringException` or `InvalidOperationException`, the target kept its identity but reported
only a fixed note. The caller learned that the PLC failed to compile, not why. Other write and
import paths already expose Portal's own reason through the bounded `engineeringError` member
(ADR-0029), and `compile_check` already returns sanitized compiler text for compiled results
(ADR-0030). The invocation-failure case was the one place the reason was dropped.

## Decision

- On a recoverable compiler-invocation failure, `compile_check` sets the PLC's `engineeringError`
  to the shared `CompileDiagnosticSanitizer` output of the exception message, bounded by the same
  message cap every `engineeringError` uses. The fixed diagnostic note stays.
- The raw exception text never crosses the worker boundary through any other channel: the
  diagnostic notes and message rows stay free of it, exactly as before.
- A message-acquisition failure that still yields a `CompilerResult` keeps its known state and
  totals and does not populate `engineeringError`; that path is unchanged.
- Rejected: forwarding the raw Siemens exception, because it leaks drive/UNC paths and staging
  names across the boundary.
- Rejected: a second sanitizer or a separate cap, because compile text already has one sanitizer
  and one message bound.

## Consequences

- A caller can tell why a compile invocation failed using Portal's own (sanitized) wording.
- Only a sanitized, bounded message is exposed; paths and staging names remain removed.
- Non-recoverable session, I/O and interruption failures still propagate unchanged.

## Evidence

- Issue [#304](https://github.com/Czarnak/tia-portal-mcp/issues/304).
- Related decisions: [ADR-0029](0029-content-import-native-rejections-expose-engineering-error.md), [ADR-0030](0030-import-compile-diagnostics-owner-and-exposure.md).
