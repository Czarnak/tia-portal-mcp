# PLC native library-instance write behavior

Scoped native verification and restoration are complete: 28 unique cases produced 12 applied outcomes, six applied changes that removed library linkage, and ten explicit native refusals. The complete recorded original structural baseline was restored, with no owned namespace objects remaining. Portal was left open, modified and unsaved.

## Scope and provenance

The standalone .NET Framework probe called installed TIA Portal V21 Openness directly, without the MCP host, worker or guarded planner. It used disposable, independently prepared fixtures in the approved standalone project. Candidate mutations matched the production transaction boundary; fixture preparation and cleanup were separate.

Both case runs used frozen probe commit `87d176b1a828141c71b4194fb7d6593bfa0e93ca`. Nine source/helper/API fingerprints identify the bundle. The remaining-case run has a separately recorded post-candidate hash recheck with all nine matching; its prelaunch verification is explicitly attributed to the root transcript, rather than presented as a backdated file capture. Installed Base DLL FileVersion and ProductVersion were `2100.0.121.1`; no Update number is inferred.

Reusable source is under the [native probe directory](../../../../scripts/probes/plc-native-write-behavior/README.md). The core covers FB/FC/UDT XML and source replacement, FB/FC direct deletion, and four nested-group patterns. FB/FC content fixtures use SCL.

## Native outcomes and fresh postconditions

| Fixture and operation | Cases | Native outcome | Fresh requested postcondition and linkage |
| --- | ---: | --- | --- |
| Plain FB/FC/UDT, XML/source replacement | 6 | Returned without native error | Added member observed; unlinked before and after |
| Committed FB/FC/UDT, XML/source replacement | 6 | Returned without native error | Added member observed; library link removed |
| InWork FB/FC/UDT, XML/source replacement | 6 | Native exception | Added member absent; instance still linked/InWork |
| Plain/Committed FB/FC, direct deletion | 4 | Returned without native error | Target absent |
| InWork FB/FC, direct deletion | 2 | Native exception | Target still present |
| All-plain/all-committed nested group deletion | 2 | Returned without native error | Group absent |
| Mixed nested group with InWork FB or FC | 2 | Native exception | All three recorded descendants still present |

All ten native exceptions were `Siemens.Engineering.EngineeringTargetInvocationException`. Their explicit failure signals distinguish these outcomes from silent nonperformance. The six committed replacements performed the requested content change while removing linkage. Under the approved policy, neither explicit refusal nor successful unlinking alone justifies a guard. These 28 cases produced no evidence of Portal crash or silent requested-operation nonperformance.

The per-case [matrix index](inputs/2026-11-28-plc-native-write-behavior/matrix-index.json) keeps native return/error/result state separate from requested postconditions, linkage and read-back stage. The detailed [first-run records](inputs/2026-11-28-plc-native-write-behavior/core-b-selected.json) and [remaining-case records](inputs/2026-11-28-plc-native-write-behavior/core-c-selected.json) preserve the native fields.

Immediate XML export was sometimes unavailable after an applied import. The probe retained that observation as `afterImmediate`, separately recorded exact-target diagnostic compilation and `afterDiagnostic`, and identified the complete observation through `after`/`readBackStage`. Diagnostic compilation never rewrites the original native return/error/result. Export hashes are diagnostic; added members and fresh presence checks establish the requested postconditions. A refusal is not a claim that every aspect of the project remained unchanged.

All nine source cases, including three native refusals, use `readBackStage:"sourcePostCompile"`: the selected content read-back follows the helper's exact-target source post-processing compile. This stage is distinct from the immediate native-generation outcome and from diagnostic-compile recovery. It does not rewrite `nativeReturned`, `nativeError` or `nativeResult`.

## Observed UI

Root directly observed and dismissed these dialogs:

| Case | Observed dialog codes |
| --- | --- |
| InWork FB XML replacement | `0026:000074` |
| InWork UDT XML replacement | `0026:000074` |
| InWork FB and FC direct deletion | `0026:000074` each |
| Each mixed InWork nested-group deletion | `0026:000074`, then `0080:000028` |

The [eight selected UI records](inputs/2026-11-28-plc-native-write-behavior/ui-observations-selected.json) are labelled UI observations, separately from Openness confirmation events. No UI observation is claimed for FC XML replacement or source replacement; an empty event list does not prove modal absence.

## Interruption, recovery and restoration

Recovery used the separately pinned [recovery utility and runbook](../../../../scripts/probes/plc-native-write-behavior/recovery/README.md), commit `a7592d949630c0f4ccb219ad3b7adf5a0f8adab1`. Its [source/helper fingerprints](inputs/2026-11-28-plc-native-write-behavior/recovery-source-fingerprints.json) are separate from the candidate probe bundle.

The first corrected run completed 22 candidates. Physical Escape stopped Computer Use, after which root stopped the Python controller to prevent further dispatch. An in-flight UDT preparation completed successfully at `2026-11-28T15:38:19.8744174+00:00`; its native journal records `candidateAttempted:false`, `nativeAttempted:false` and zero candidate-boundary events. That preparation is not a 23rd candidate attempt. The helper subsequently reached EOF; Portal was not terminated.

After user resumption, six remaining cases ran against fresh fixtures. The combined set contains exactly 28 unique candidate IDs, with no completed candidate replay. [Interruption evidence](inputs/2026-11-28-plc-native-write-behavior/core-b-interruption.json) lists the 22 completed and six remaining IDs separately.

The remaining-case run completed cleanup and exited with code 0. Its three complete structural inventory components matched its starting inventory, its owned-fixture list was empty, and the project remained dirty before and after. It did not save the project or change the supplied global library. This [C-run comparison](inputs/2026-11-28-plc-native-write-behavior/core-c-cleanup-comparison.json) remains scoped to that run: the earlier namespace was already present in its starting state.

Separate earlier-namespace recovery then completed five exact InWork compiles and five releases, and removed 17 surviving PLC targets, 15 library types, 21 groups and one library folder. These [64 native cleanup receipts](inputs/2026-11-28-plc-native-write-behavior/recovery-selected.json) are cleanup actions, separate from the 28 candidate outcomes. Original native group IDs had not been persisted. Recovery re-resolved fresh handles against explicit manifests of names, kinds, paths, type GUIDs and complete recorded structure; it does not assert historical native group identity.

The [final restoration record](inputs/2026-11-28-plc-native-write-behavior/final-restoration-selected.json) independently recomputes equality for all three original/final structural components: PLCs, project library and supplied global library. Final recorded namespace arrays were empty, its library folder was absent, and neither run prefix occurred in the final baseline. The project stayed dirty, no project save occurred, and the supplied global library stayed read-only and unmodified.

Root verified unchanged on-disk project and library file hashes and 40 diagnostic `.dr` files before and after, with none new. These disk checks cover those two files, not every project-directory byte. Root directly observed helper process exit 0; the native journal separately confirms a successful exit response and before/after closure of the helper-owned read-only library. A subsequent fresh public status succeeded with the project open and modified; Portal remained alive. The selected record preserves that ordering and source attribution. No production guard rework was part of this probe.

## Evidence and limits

[Exact input index](inputs/2026-11-28-plc-native-write-behavior/matrix-inputs.json) identifies all 18 submitted content inputs, retained byte-for-byte. Selected native JSON is explicitly labelled as a path-redacted excerpt, not verbatim stdout. Full unrelated inventories, private absolute paths, PIDs, MCP traces and duplicate probe source are excluded.

This matrix does not qualify graphical-language fixtures, SimaticSD, edited InWork variants, local sessions, races, fatal paths or public-tool admission. Preliminary smoke and the earlier interrupted XML observation-sequence check are excluded from the 28-case count and source qualification. Historical November reports informed case selection; their guarded refusals or other native scopes are not substituted for these results.
