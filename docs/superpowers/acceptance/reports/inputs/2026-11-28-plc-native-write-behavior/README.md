# PLC native write behavior: selected evidence

[Report](../../2026-11-28-plc-native-write-behavior.md)

Native candidate evidence and scoped restoration are complete for 28 unique cases. C-run cleanup restored its starting inventory; separate old-B recovery then restored all three recorded original structural components with no owned namespace remaining. Portal stayed open, modified and unsaved.

| Artifact | Evidence type and scope |
| --- | --- |
| [matrix-index.json](matrix-index.json) | Derived per-case index: 12 applied, six applied with linkage removal, ten explicit native refusals. Native outcome, postcondition, linkage and read-back stage remain separate. |
| [core-b-selected.json](core-b-selected.json), [core-c-selected.json](core-c-selected.json) | Selected path-redacted direct-native result fields; not verbatim stdout. All native fields are preserved apart from declared path and candidate-input locator substitutions. Full unrelated inventories are excluded. |
| [matrix-inputs.json](matrix-inputs.json), `core-b-inputs/`, `core-c-inputs/` | All 18 submitted content inputs, byte-exact without redaction or line-ending normalization. The index records byte counts, SHA-256 values and source-stage equality checks where available. Git treats acceptance inputs as non-text. |
| [core-b-source-fingerprints.json](core-b-source-fingerprints.json), [core-c-source-fingerprints.json](core-c-source-fingerprints.json) | Frozen source/helper/API bundle for commit `87d176b1a828141c71b4194fb7d6593bfa0e93ca`. C's post-candidate nine-file recheck is recorded separately from its root-transcript prelaunch verification. |
| [ui-observations-selected.json](ui-observations-selected.json) | Eight root-observed UI records, not Openness confirmation events or raw screenshots. No modal absence is inferred for unobserved cases. |
| [core-b-interruption.json](core-b-interruption.json) | Selected native preparation response/progress plus a labelled root stop observation. The completed preparation had no candidate attempt and is excluded from the 28-candidate count. |
| [core-c-cleanup-comparison.json](core-c-cleanup-comparison.json) | Derived C-start/C-final structural comparison and fingerprints. It proves restoration to C's starting inventory, which included the earlier namespace. It is not the final original-baseline restoration. |
| [recovery-selected.json](recovery-selected.json) | Selected native cleanup response, 64 action receipts and exit/close evidence. Counts are five compiles, five releases, 17 targets, 15 types, 21 groups and one folder. Explicit manifest structure and fresh handles supplied authority; historical native group IDs had not been persisted. |
| [recovery-source-fingerprints.json](recovery-source-fingerprints.json) | Separate recovery source/helper bundle at commit `a7592d949630c0f4ccb219ad3b7adf5a0f8adab1`; no installed-API fingerprint is claimed by this four-file manifest. |
| [final-restoration-selected.json](final-restoration-selected.json) | Recomputed original/final component fingerprints and empty namespace; labelled root disk, diagnostic, process and later public-status observations. Root terminal observed OS exit 0; the journal separately confirms exit response and read-only close. |

Reusable source is linked from [scripts/probes/plc-native-write-behavior](../../../../../../scripts/probes/plc-native-write-behavior/README.md), not duplicated here. Preliminary uncommitted smoke and the first interrupted XML observation check are not part of this matrix or source qualification.

Private absolute paths, process identifiers, local usernames, MCP traces and full unrelated inventories are excluded. Repository paths in native fields use role labels; candidate input locators point to the exact retained files. Each selected result identifies its source summary SHA-256. Derived inventory fingerprints record their source JSON pointers and canonicalization rule.

Export hashes are diagnostic. Failed deletion or replacement does not prove total zero change; postcondition claims are limited to the fresh recorded content/presence/linkage evidence. Restoration covers the complete recorded structural inventories and owned namespace. Root's unchanged-hash check covers the project and library files; it does not claim whole-directory byte identity or a later reviewer project-file rehash.

`readBackStage:"sourcePostCompile"` identifies the selected read-back after the helper's exact-target source post-processing compile. All nine source cases use this stage, including three native refusals. It is distinct from the immediate native-generation outcome and from diagnostic-compile recovery; `nativeReturned`, `nativeError` and `nativeResult` retain the original native outcome.
