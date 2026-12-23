# ADR-0033: One worker on the V21 Openness API serves TIA Portal V21 and V21.1

**Status:** Accepted
**Decided:** 2026-12-23 **Recorded:** 2026-12-23
**Area:** cross-cutting
**Extends:** [ADR-0006](0006-multiuser-owner-model.md), [ADR-0010](0010-vci-workspace-primitives.md) and [ADR-0016](0016-library-write-staging-and-lifecycle-prompt.md) with V21.1 file extensions
**Current home:** [TIA Portal versions and file extensions](../SupportedOperations/README.md#tia-portal-versions-and-file-extensions), [TIA Portal discovery](../guides/installation.md#tia-portal-discovery)

## Context

A V21.1 installation contains two Openness APIs: `PublicAPI\V21\net48` (`21.0.0.0`) and
`PublicAPI\V21.1\net48` (`21.1.0.0`). Siemens documents that V21 applications run unmodified on
V21.1. V21.1 also gives its files new extensions, such as `.ap21_1`.

## Decision

- The worker is compiled against API `21.0.0.0` and loads `PublicAPI\V21\net48` from the selected
  installation, whichever version that is. The build fails on another API version.
- Without an override, V21 is preferred over V21.1. `TiaPortalLocation` or `TiaPortalV21Dir`
  selects another installation.
- `TiaFileExtensions` is the only list of accepted extensions. An archive takes the version suffix
  of its source file.
- The server does not compare a file's version with the running Portal. Portal decides.
- Two workers, one per API, were rejected: they would double packaging and testing, and no
  implemented operation needs a member that exists only in `21.1.0.0`.
- Compiling against `21.1.0.0` was rejected because it would end V21 support.

## Consequences

- `ProjectSaveMode.SaveAsNewVersion` is not available, because it exists only in `21.1.0.0`. In V21.1,
  Portal refuses to save a changed `.ap21` project in place. `save_project_as` writes an `.ap21_1` copy.
- One session sees only the Portal processes of the installation it loaded from.
- A feature that needs a `21.1.0.0` member requires a new decision.

## Evidence

- [Live qualification on V21.1](../superpowers/acceptance/reports/2026-12-23-tia-portal-v21-1-live-qualification.md).
