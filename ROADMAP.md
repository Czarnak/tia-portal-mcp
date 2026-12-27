# Roadmap

Work proceeds in milestone order. Within each milestone, the highest priority comes first.
The [improvement log](docs/IMPROVEMENT_LOG.md) connects these priorities to open issues,
observations and remaining verification. Milestones carry no release dates.

## M1–M5 · Improve existing workflows

### M1 · Write reliability

1. Make PLC previews and duplicate checks account for earlier type-group deletions ([#300](https://github.com/Czarnak/tia-portal-mcp/issues/300), [fixed](https://github.com/Czarnak/tia-portal-mcp/pull/308)).
2. Invalidate the project binding if Portal is lost during block import or its final checks ([fixed with offline coverage](docs/IMPROVEMENT_LOG.md#completed-portal-loss-during-block-import-2026-12-16)).
3. Preserve a successful type update's read-back after a failed group creation ([#301](https://github.com/Czarnak/tia-portal-mcp/issues/301), [fixed](https://github.com/Czarnak/tia-portal-mcp/pull/310)).
4. Report when later HMI or Network writes supersede an earlier result, even if the resulting name was unreadable ([fixed with offline coverage](docs/IMPROVEMENT_LOG.md#completed-superseded-writes-with-an-unreadable-name-2026-12-22)).
5. Show which tag properties changed before an `update_tag` failure ([fixed](docs/IMPROVEMENT_LOG.md#completed-partial-update_tag-failures-2026-12-22)).
6. Make `open_project` previews account for another project already open in the same Portal.
7. Show which objects depend on the targets of PLC, Network and Library deletes in previews.

### M2 · TIA Portal V21.1

1. Discover V21.1 installations automatically in `doctor` and the server ([#290](https://github.com/Czarnak/tia-portal-mcp/issues/290), [implemented](docs/IMPROVEMENT_LOG.md#open-tia-portal-v211-follow-ups-2026-12-23)).
2. Qualify Openness compatibility and project workflows on V21.1 while retaining V21 support ([verified live except Multiuser](docs/superpowers/acceptance/reports/2026-12-23-tia-portal-v21-1-live-qualification.md)).

### M3 · PLC content accessibility

1. Read and write PLC data types with literal slashes in their names ([#291](https://github.com/Czarnak/tia-portal-mcp/issues/291), [implemented](docs/IMPROVEMENT_LOG.md#completed-slashes-in-plc-type-paths-2026-12-27)).
2. Offer smaller LAD/FBD reads using just the `.s7dcl` and `.s7res` documents ([#292](https://github.com/Czarnak/tia-portal-mcp/issues/292)).
3. Reassess the need for paged content reads using the remaining large-block cases.

### M4 · Diagnostics and operational reliability

1. Investigate the HMI validation slowdown and worker crash.
2. Establish whether unattended library-instance refusal dialogs stall writes.
3. Reduce diagnostic-address noise in hardware reads ([#293](https://github.com/Czarnak/tia-portal-mcp/issues/293), [fixed](docs/IMPROVEMENT_LOG.md#completed-diagnosis-address-messages-in-hardware-reads-2026-12-17)).
4. Isolate invalid read items across HMI, Library, Network and VCI batches.
5. Preserve native error details from PLC content exporters.
6. Improve attribution and completeness of import compile diagnostics.
7. Extend author metadata input limits to the remaining write paths.
8. Improve Network read completeness and response sizing.

### M5 · Performance

Prioritize measured costs and preserve target identity and final-state verification.

1. Avoid redundant PLC type exports after writes.
2. Reduce repeated HMI discovery and traversal.
3. Avoid recompiling the same PLC under different selector names.
4. Improve Library read and preview performance.
5. Reassess project-tree resolution costs.
6. Address remaining VCI throughput bottlenecks.

## M6–M11 · Expand engineering capabilities

| Milestone                             | Working order within the milestone                                                                                          |
| ------------------------------------- | --------------------------------------------------------------------------------------------------------------------------- |
| **M6 · Hardware and Network**         | Public IO-system editing → topology → communication connections → advanced device and module configuration                  |
| **M7 · Unified HMI**                  | Connection editing → tag binding and acknowledgment → alarm text and parameters → broader object coverage and import/export |
| **M8 · Libraries**                    | Library access and read coverage → metadata → master-copy operations → type-instance updates                                |
| **M9 · Multiuser and Project Server** | Local-session identity → session state and markings → locking and mark changes → discard and commit → server changes        |
| **M10 · VCI**                         | Export and recovery reliability → workspace connections, groups and settings → additional object scopes → local sessions    |
| **M11 · Organization blocks**         | Event parameters and triggers → numbering → remaining OB classes where the required IO configuration is available           |

## Ongoing and deferred work

CI, test infrastructure, packaging, documentation, small contract fixes and refactoring continue
alongside the milestones. Project changes retain target validation, previews, guards, auditability
and proportionate automated and live verification. See the [write-safety decision](docs/adr/0004-guarded-single-call-write-pipeline.md).

- Existing patch and preview-reuse support addresses [#224](https://github.com/Czarnak/tia-portal-mcp/issues/224).
  No further work is scheduled while awaiting reporter feedback. File-backed working copies remain deferred.
- PLCSIM and physical PLC download and RUN/STOP ([#252](https://github.com/Czarnak/tia-portal-mcp/issues/252)) are deferred.
- Longer-term topics include [graphical source editing](docs/roadmap/export-import-format.md),
  generic SimaticML, graphics, CAx and project-text exchange, extended Openness transactions and
  events, user and role management, UMAC, Safety and TestSuite automation.
