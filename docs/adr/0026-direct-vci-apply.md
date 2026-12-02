# ADR-0026: VCI resolves current targets on apply and guards the confirmed SIMATIC SD hazard

**Status:** Accepted
**Decided:** 2026-12-02   **Recorded:** 2026-12-02
**Area:** vci
**Supersedes:** [ADR-0004](0004-guarded-single-call-write-pipeline.md)'s VCI plan-before-apply requirement. The shared binding, write and audit pipeline still applies.
**Current home:** [Architecture](../ARCHITECTURE.md#vci-reads-and-writes) and the [VCI reference](../SupportedOperations/VCI_OPERATIONS_SUMMARY.md).

## Context

VCI used the preview inventory to admit writes even when it could resolve the current workspace and
leaves for each ordered item. That made execution depend on evidence written for a descriptive preview.
Separately, direct native probes reproduced a fatal exporter failure for `SimaticSD` on an SCL safety
cyclic-interrupt OB. Read-only inspection verified an association with its owning CPU's Safety runtime group.

## Decision

- Resolve each item's current targets in the worker. Reserve preview inventories and their budget
  for dry runs. Validate every create root against the pinned project before either path.
- Share the exact workspace-root lookup between preview and the adjacent create check. Preserve
  leaf-only VCI dispatch, path confinement, fresh mapping ownership and sync status, and the import
  transaction. Their evidence belongs to execution.
- Guard effective `SimaticSD` export only when native identity proves the selected SCL safety
  cyclic-interrupt OB is uniquely associated with a runtime group on its owning CPU. Require both
  native FOB name and number and check before directory creation. Use an informational advisory in
  preview and a local leaf failure in apply.
- Preserve the [native rejection and overwrite policy](0014-vci-write-native-rejection-contract.md)
  and workspace-wide trusted and superseded verification. A descriptive inventory adds no
  native verification.

## Consequences

Later items can use workspace and mapping state created earlier in a call. Consumers must read
ordered apply outcomes and keep descriptive effects in their preview flow.

A format-wide block would reject observed working exports. A fixture name, group label or OB number
alone cannot distinguish the native owner and would make the protection depend on project naming.
The [native evidence](../superpowers/acceptance/reports/2026-12-02-vci-direct-apply-native-evidence.md)
records the exact failure scope and identity controls.
