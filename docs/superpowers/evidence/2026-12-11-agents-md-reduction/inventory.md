# AGENTS.md reduction inventory

One row per distinct fact in the current `AGENTS.md` paragraphs that the rewrite removes or keeps.
`Found in` is the first authoritative hit (SupportedOperations, then ARCHITECTURE, then ADR), outside `docs/superpowers/`.
Rows with generic search terms were rechecked in their domain file by hand.

## Contradictions found

- Library write contract: `AGENTS.md` and `docs/ARCHITECTURE.md` (Library writes) said `2.0`; code (`TiaMcpServer/Library/LibraryWriteContractVersion.cs`) and LIBRARY_OPERATIONS_SUMMARY say `2.1`. ARCHITECTURE fixed in this task; AGENTS.md drops versions in Task 2.
- HMI write contract: `README.md` says `2.0`; code (`TiaMcpServer/Hmi/HmiWriteModels.cs`) and HMI_OPERATIONS_SUMMARY say `3.0`. Fixed in Task 3.

| # | AGENTS.md paragraph | Fact | Search term | Found in | Action |
|---|---|---|---|---|---|
| 1 | Overview | 9/21/21 tool counts | `9 tools in` | docs/SupportedOperations/LIBRARY_OPERATIONS_SUMMARY.md, docs/SupportedOperations/NETWORK_PHASE4_SUBNET_LIFECYCLE.md | already-documented |
| 2 | Overview | full adds no tools; PLC run/stop removed | `no PLC run/stop` | README.md | already-documented |
| 3 | Overview | installer defaults to read-only | `installer` | docs/guides/installation.md (access mode default) | already-documented |
| 4 | Overview | content tools act only through verified binding; library_read on Portal-scope | `Portal-scope` | docs/SupportedOperations/PROJECT_OPERATIONS_SUMMARY.md, docs/SupportedOperations/PLC_OPERATIONS_SUMMARY.md | kept-in-AGENTS |
| 5 | Overview | get_project_status takes no arguments | `get_project_status` takes no` | docs/SupportedOperations/PROJECT_OPERATIONS_SUMMARY.md, docs/development/packaging.md | already-documented |
| 6 | Two-process | worker timeout 5-60 min, CLI>env>default, doctor reports source | `TIA_MCP_WORKER_TIMEOUT_MINUTES` | docs/ARCHITECTURE.md, docs/guides/mcp-client-configuration.md | already-documented |
| 7 | Two-process | ref/ stubs Base/Step7/WinCCUnified | `Siemens.Engineering.WinCCUnified` | docs/ARCHITECTURE.md, docs/adr/0009-hmi-read-contract.md | kept-in-AGENTS |
| 8 | Multiuser | six bind_project inspections | `list_server_groups` | docs/SupportedOperations/PROJECT_OPERATIONS_SUMMARY.md, docs/SupportedOperations/MULTIUSER_OPERATIONS_SUMMARY.md | already-documented |
| 9 | Multiuser | root group requires {isRoot:true,name:null} | `isRoot` | docs/SupportedOperations/MULTIUSER_OPERATIONS_SUMMARY.md, docs/adr/records/2026-09-28-multiuser-engineering-design.md | already-documented |
| 10 | Multiuser | foreign-PID refusal local/NotSent preserves binding | `foreign` | docs/SupportedOperations/PROJECT_OPERATIONS_SUMMARY.md, docs/SupportedOperations/MULTIUSER_OPERATIONS_SUMMARY.md | already-documented |
| 11 | Multiuser | sessions cover currentMachineCurrentUser | `currentMachineCurrentUser` | docs/SupportedOperations/MULTIUSER_OPERATIONS_SUMMARY.md, docs/ARCHITECTURE.md | already-documented |
| 12 | Multiuser | locks are non-atomic observations | `non-atomic` | docs/SupportedOperations/HMI_OPERATIONS_SUMMARY.md, docs/SupportedOperations/IMPORT_EXPORT_OPTIONS_SUMMARY.md | already-documented |
| 13 | Multiuser | binding by observed .amc21 identity; .als21 file-only open | `.als21` | docs/SupportedOperations/PROJECT_OPERATIONS_SUMMARY.md, docs/SupportedOperations/HMI_OPERATIONS_SUMMARY.md | already-documented |
| 14 | Multiuser | cold adoption null ALS provenance | `provenance` | docs/SupportedOperations/PROJECT_OPERATIONS_SUMMARY.md, docs/SupportedOperations/NETWORK_OPERATIONS_SUMMARY.md | already-documented |
| 15 | Multiuser | worker-owned sources block different open even when clean | `worker-owned` | docs/SupportedOperations/PROJECT_OPERATIONS_SUMMARY.md, docs/ARCHITECTURE.md | already-documented |
| 16 | Multiuser | local save calls LocalSession.Save, never update/check-in | `LocalSession.Save` | docs/SupportedOperations/PROJECT_OPERATIONS_SUMMARY.md, docs/SupportedOperations/HMI_OPERATIONS_SUMMARY.md | already-documented |
| 17 | Multiuser | create/save-as/archive/close standalone-only | `standalone-only` | docs/SupportedOperations/LIBRARY_OPERATIONS_SUMMARY.md, docs/ARCHITECTURE.md | already-documented |
| 18 | Multiuser | content reads/writes work on local sessions | `local session` | docs/SupportedOperations/PROJECT_OPERATIONS_SUMMARY.md, docs/SupportedOperations/PLC_OPERATIONS_SUMMARY.md | already-documented |
| 19 | Access | SessionSelection permitted in every mode | `SessionSelection` | docs/ARCHITECTURE.md, docs/adr/records/2026-10-17-codebase-simplification-review-findings.md | already-documented |
| 20 | Access | retired projectPath is validation_error | `projectPath` | docs/SupportedOperations/PROJECT_OPERATIONS_SUMMARY.md, docs/SupportedOperations/PLC_OPERATIONS_SUMMARY.md | kept-in-AGENTS |
| 21 | Access | worker ownership does not survive detach | `survive detach` | docs/SupportedOperations/PROJECT_OPERATIONS_SUMMARY.md, docs/ARCHITECTURE.md | already-documented |
| 22 | Access | plc/network/hmi/vci writes no elicitation; ConfirmsEveryCall=false | `ConfirmsEveryCall` | docs/ARCHITECTURE.md, docs/adr/records/2026-10-17-codebase-simplification-review.md | already-documented |
| 23 | Access | generic batch tools and legacy write audit removed | `apply_write_batch` | docs/SupportedOperations/README.md, docs/SupportedOperations/NETWORK_PHASE4_SUBNET_LIFECYCLE.md | kept-in-AGENTS |
| 24 | PLC | 15 operations, dryRun preview, write contract | `15 operations` | docs/SupportedOperations/PLC_OPERATIONS_SUMMARY.md, docs/ARCHITECTURE.md | already-documented |
| 25 | PLC | 50-item limit, first-failure stop, no rollback/replay | `first failure` | docs/SupportedOperations/NETWORK_OPERATIONS_SUMMARY.md, docs/SupportedOperations/README.md | kept-in-AGENTS |
| 26 | PLC | apply invokes no PlcWritePlanner, effects:[] | `PlcWritePlanner` | docs/ARCHITECTURE.md, docs/IMPROVEMENT_LOG.md | already-documented |
| 27 | PLC | preparation refusals become failed applied items | `preparation` | docs/SupportedOperations/PROJECT_OPERATIONS_SUMMARY.md, docs/SupportedOperations/NETWORK_OPERATIONS_SUMMARY.md | already-documented |
| 28 | PLC | expectedContentHash required, fresh whole export | `expectedContentHash` | docs/SupportedOperations/README.md, docs/SupportedOperations/PLC_OPERATIONS_SUMMARY.md | already-documented |
| 29 | PLC | budgets limit delivery not admission; truncated content never used | `truncated` | docs/SupportedOperations/NETWORK_OPERATIONS_SUMMARY.md, docs/SupportedOperations/PLC_OPERATIONS_SUMMARY.md | already-documented |
| 30 | PLC | singleton OB veto removed; info guard plc_ob_singleton_number_held | `plc_ob_singleton_number_held` | docs/SupportedOperations/PLC_OPERATIONS_SUMMARY.md, docs/ARCHITECTURE.md | already-documented |
| 31 | PLC | plc_state_unverifiable preview-only | `plc_state_unverifiable` | docs/SupportedOperations/PLC_OPERATIONS_SUMMARY.md, docs/ARCHITECTURE.md | already-documented |
| 32 | PLC | execution evidence none/possible mutation state | `possible` | docs/SupportedOperations/PROJECT_OPERATIONS_SUMMARY.md, docs/SupportedOperations/NETWORK_OPERATIONS_SUMMARY.md | already-documented |
| 33 | PLC | verification trusted/contentHash/superseded | `superseded` | docs/SupportedOperations/NETWORK_OPERATIONS_SUMMARY.md, docs/SupportedOperations/PLC_OPERATIONS_SUMMARY.md | already-documented |
| 34 | PLC | update_tag rename read-back postcondition_failed | `update_tag` | docs/SupportedOperations/README.md, docs/SupportedOperations/PLC_OPERATIONS_SUMMARY.md | already-documented |
| 35 | PLC | audit confirmation none/policy | ``policy`` | docs/SupportedOperations/PROJECT_OPERATIONS_SUMMARY.md, docs/SupportedOperations/NETWORK_OPERATIONS_SUMMARY.md | already-documented |
| 36 | PLC | sharedCompilations | `sharedCompilations` | docs/SupportedOperations/PLC_OPERATIONS_SUMMARY.md, docs/SupportedOperations/IMPORT_EXPORT_OPTIONS_SUMMARY.md | already-documented |
| 37 | PLC | compile_check direct | `compile_check` | docs/SupportedOperations/PROJECT_OPERATIONS_SUMMARY.md, docs/SupportedOperations/TESTSUITE_OPERATIONS_SUMMARY.md | already-documented |
| 38 | PLC patch | patch_block_logic validated before normalization | `patch_block_logic` | docs/SupportedOperations/PLC_OPERATIONS_SUMMARY.md, docs/SupportedOperations/IMPORT_EXPORT_OPTIONS_SUMMARY.md | already-documented |
| 39 | PLC patch | anchors match once incl overlapping | `overlapping` | docs/SupportedOperations/PLC_OPERATIONS_SUMMARY.md, docs/SupportedOperations/IMPORT_EXPORT_OPTIONS_SUMMARY.md | already-documented |
| 40 | PLC patch | CRLF/LF equivalence, lone CR preserved | `lone CR` | docs/SupportedOperations/PLC_OPERATIONS_SUMMARY.md, docs/SupportedOperations/IMPORT_EXPORT_OPTIONS_SUMMARY.md | already-documented |
| 41 | PLC patch | bundle delimiter candidates refused | `delimiter` | docs/SupportedOperations/PLC_OPERATIONS_SUMMARY.md, docs/SupportedOperations/IMPORT_EXPORT_OPTIONS_SUMMARY.md | already-documented |
| 42 | PLC patch | resolvedOperation in audit v2 | `resolvedOperation` | docs/SupportedOperations/PLC_OPERATIONS_SUMMARY.md, docs/SupportedOperations/IMPORT_EXPORT_OPTIONS_SUMMARY.md | already-documented |
| 43 | PLC patch | no patch worker method/working copy | `working copy` | docs/ARCHITECTURE.md, docs/guides/mcp-client-configuration.md | already-documented |
| 44 | PLC libinst | linked FB/FC/UDT replacement may remove linkage; modal dialog | `modal` | docs/SupportedOperations/PLC_OPERATIONS_SUMMARY.md, docs/SupportedOperations/LIBRARY_OPERATIONS_SUMMARY.md | already-documented |
| 45 | PLC libinst | import-observation fatal-classification gaps | `fatal-classification` | docs/adr/0023-direct-plc-apply-with-execution-evidence.md | already-documented |
| 46 | PLC readback | verification.operations[].readBack | `readBack` | docs/SupportedOperations/PLC_OPERATIONS_SUMMARY.md, docs/SupportedOperations/IMPORT_EXPORT_OPTIONS_SUMMARY.md | already-documented |
| 47 | PLC readback | excerpt allowance 40 lines/8,192/512/320/32,768 | `32,768` | docs/SupportedOperations/PLC_OPERATIONS_SUMMARY.md, docs/SupportedOperations/IMPORT_EXPORT_OPTIONS_SUMMARY.md | already-documented |
| 48 | PLC readback | normalized equality CRLF->LF | `normalized` | docs/SupportedOperations/NETWORK_OPERATIONS_SUMMARY.md, docs/SupportedOperations/PLC_OPERATIONS_SUMMARY.md | already-documented |
| 49 | Network | contract 3.0 network_write dryRun | `network_write` | docs/SupportedOperations/PROJECT_OPERATIONS_SUMMARY.md, docs/SupportedOperations/NETWORK_OPERATIONS_SUMMARY.md | already-documented |
| 50 | Network | incomplete consequence inventory block guard | `consequence inventory` | docs/SupportedOperations/PLC_OPERATIONS_SUMMARY.md, docs/ARCHITECTURE.md | already-documented |
| 51 | Network | configure stops at first native rejection order | `SubnetMask` | docs/SupportedOperations/NETWORK_OPERATIONS_SUMMARY.md, docs/adr/records/2026-10-17-codebase-simplification-review-findings.md | already-documented |
| 52 | Network | admission reserves recovery space | `reserve` | docs/SupportedOperations/PROJECT_OPERATIONS_SUMMARY.md, docs/SupportedOperations/NETWORK_OPERATIONS_SUMMARY.md | already-documented |
| 53 | Network | sole Network native guard: subnet rename | `subnet rename` | docs/SupportedOperations/NETWORK_OPERATIONS_SUMMARY.md, docs/adr/0012-portal-as-rejection-authority.md | already-documented |
| 54 | Network | duplicate IP belongs to hardware compilation | `Duplicate IP` | docs/SupportedOperations/NETWORK_OPERATIONS_SUMMARY.md, docs/roadmap/network-operations.md | already-documented |
| 55 | Network | legacy confirm/acknowledge rejected | `acknowledge` | docs/SupportedOperations/PROJECT_OPERATIONS_SUMMARY.md, docs/SupportedOperations/NETWORK_OPERATIONS_SUMMARY.md | already-documented |
| 56 | Network | appliedSettings keys; IoSystemSubnet/IoSystemNumber | `IoSystemSubnet` | docs/SupportedOperations/NETWORK_OPERATIONS_SUMMARY.md | already-documented |
| 57 | Network | verification {success,operations,omission} | `omission` | docs/SupportedOperations/PROJECT_OPERATIONS_SUMMARY.md, docs/SupportedOperations/NETWORK_OPERATIONS_SUMMARY.md | already-documented |
| 58 | Network | retired skippedSettings/finalChecks | `finalChecks` | docs/SupportedOperations/NETWORK_OPERATIONS_SUMMARY.md, docs/adr/records/2026-10-17-codebase-simplification-review-findings.md | already-documented |
| 59 | Network | target_not_found/target_ambiguous | `target_ambiguous` | docs/SupportedOperations/PROJECT_OPERATIONS_SUMMARY.md, docs/SupportedOperations/NETWORK_OPERATIONS_SUMMARY.md | already-documented |
| 60 | Network | envelope outcome validation; protocol_error on malformed | `ValidateEnvelopeOutcome` | docs/ARCHITECTURE.md, docs/adr/records/2026-10-17-codebase-simplification-review-findings.md | kept-in-AGENTS |
| 61 | Lifecycle | contract 2.0; elicitation accept+confirm:true | `confirm:true` | docs/SupportedOperations/PROJECT_OPERATIONS_SUMMARY.md, docs/ARCHITECTURE.md | already-documented |
| 62 | Lifecycle | full mode effects:null, policy acknowledge | `effects:null` | docs/SupportedOperations/PROJECT_OPERATIONS_SUMMARY.md, docs/adr/0027-direct-project-lifecycle-apply.md | already-documented |
| 63 | Lifecycle | source-preservation probe; dirty-state probe | `dirty` | docs/SupportedOperations/PROJECT_OPERATIONS_SUMMARY.md, docs/SupportedOperations/LIBRARY_OPERATIONS_SUMMARY.md | already-documented |
| 64 | Lifecycle | occupied create/save-as destination guards; archive within source | `occupied` | docs/SupportedOperations/PROJECT_OPERATIONS_SUMMARY.md (`target_exists` guard) | already-documented |
| 65 | Lifecycle | validate returned destination before binding | `destination` | docs/SupportedOperations/PROJECT_OPERATIONS_SUMMARY.md, docs/SupportedOperations/PLC_OPERATIONS_SUMMARY.md | already-documented |
| 66 | HMI | nine operations; reads 1.1 | `hmi_write` | docs/SupportedOperations/PROJECT_OPERATIONS_SUMMARY.md, docs/SupportedOperations/README.md | already-documented |
| 67 | HMI | 200 cross-reference query cap preview | `200` | docs/SupportedOperations/PROJECT_OPERATIONS_SUMMARY.md, docs/SupportedOperations/NETWORK_OPERATIONS_SUMMARY.md | already-documented |
| 68 | HMI | plcTag with connection; dataType | `plcTag` | docs/SupportedOperations/HMI_OPERATIONS_SUMMARY.md (preview cross-reference cap) | already-documented |
| 69 | HMI | appliedProperties | `appliedProperties` | docs/SupportedOperations/HMI_OPERATIONS_SUMMARY.md, docs/ARCHITECTURE.md | already-documented |
| 70 | HMI | table-delete supersession probes | `supersession` | docs/SupportedOperations/PLC_OPERATIONS_SUMMARY.md, docs/SupportedOperations/HMI_OPERATIONS_SUMMARY.md | already-documented |
| 71 | HMI | apply invalidates read snapshots | `invalidat` | docs/SupportedOperations/PROJECT_OPERATIONS_SUMMARY.md, docs/SupportedOperations/NETWORK_OPERATIONS_SUMMARY.md | already-documented |
| 72 | HMI | HmiPageCursorCodec, snapshot store 4/10 min | `HmiPageCursorCodec` | docs/SupportedOperations/HMI_OPERATIONS_SUMMARY.md, docs/ARCHITECTURE.md | already-documented |
| 73 | HMI | validate memberTags/loggingTags/screenItems | `memberTags` | docs/SupportedOperations/HMI_OPERATIONS_SUMMARY.md | already-documented |
| 74 | HMI | HmiReadMethods/HmiWriteMethods; WorkerRequest.HmiQuery/HmiWrite | `HmiQuery` | docs/ARCHITECTURE.md | kept-in-AGENTS |
| 75 | HMI | Classic HMI target_kind_unsupported | `target_kind_unsupported` | docs/SupportedOperations/NETWORK_OPERATIONS_SUMMARY.md, docs/SupportedOperations/PLC_OPERATIONS_SUMMARY.md | kept-in-AGENTS |
| 76 | VCI | host checks create root against project path | `pinned project path` | docs/SupportedOperations/VCI_OPERATIONS_SUMMARY.md | already-documented |
| 77 | VCI | 259-char path incl .xml/8-char reserve | `259` | docs/SupportedOperations/VCI_OPERATIONS_SUMMARY.md, docs/ARCHITECTURE.md | already-documented |
| 78 | VCI | ADS leaf checks | `ADS` | docs/SupportedOperations/VCI_OPERATIONS_SUMMARY.md, docs/ARCHITECTURE.md | already-documented |
| 79 | VCI | SimaticSD safety OB refusal | `SimaticSD` | docs/SupportedOperations/PLC_OPERATIONS_SUMMARY.md, docs/SupportedOperations/VCI_OPERATIONS_SUMMARY.md | already-documented |
| 80 | VCI | GetStatus() fresh; ExclusiveAccess import | `GetStatus` | docs/SupportedOperations/VCI_OPERATIONS_SUMMARY.md, docs/ARCHITECTURE.md | already-documented |
| 81 | VCI | 20 leaf failures, 500 chars, failuresOmitted | `failuresOmitted` | docs/SupportedOperations/VCI_OPERATIONS_SUMMARY.md, docs/ARCHITECTURE.md | already-documented |
| 82 | VCI | save persists workspaces | `persist` | docs/SupportedOperations/PROJECT_OPERATIONS_SUMMARY.md, docs/SupportedOperations/NETWORK_OPERATIONS_SUMMARY.md | already-documented |
| 83 | Shared | one pinned binding lease | `lease` | docs/SupportedOperations/NETWORK_OPERATIONS_SUMMARY.md, docs/SupportedOperations/LIBRARY_OPERATIONS_SUMMARY.md | already-documented |
| 84 | Shared | audit v2 under LOCALAPPDATA | `LOCALAPPDATA` | docs/SupportedOperations/PROJECT_OPERATIONS_SUMMARY.md, docs/SupportedOperations/NETWORK_OPERATIONS_SUMMARY.md | already-documented |
| 85 | Shared | client acceptance does not prove human saw prompt | `human saw` | docs/SupportedOperations/PROJECT_OPERATIONS_SUMMARY.md, docs/ARCHITECTURE.md | already-documented |
| 86 | Shared | --confirm-with-user rejection text | `--confirm-with-user was removed` | docs/SupportedOperations/PROJECT_OPERATIONS_SUMMARY.md, docs/ARCHITECTURE.md | already-documented |
| 87 | Shared | doctor warning unbound writable session | `Doctor reports Warning` | docs/SupportedOperations/PROJECT_OPERATIONS_SUMMARY.md | already-documented |
| 88 | Shared | cursor_binding_mismatch | `cursor_binding_mismatch` | docs/SupportedOperations/PROJECT_OPERATIONS_SUMMARY.md, docs/SupportedOperations/NETWORK_OPERATIONS_SUMMARY.md | already-documented |
| 89 | PortalLoss | NonRecoverableException -> portal_lost | `NonRecoverableException` | docs/SupportedOperations/VCI_OPERATIONS_SUMMARY.md, docs/SupportedOperations/MULTIUSER_OPERATIONS_SUMMARY.md | kept-in-AGENTS |
| 90 | PortalLoss | EngineeringException only with observed unexpected disposal | `unexpected disposal` | docs/ARCHITECTURE.md, docs/adr/0011-fail-closed-surface-and-portal-loss.md | already-documented |
| 91 | PortalLoss | OpennessExceptions.IsRecoverable | `IsRecoverable` | docs/ARCHITECTURE.md, docs/adr/records/2026-10-17-codebase-simplification-review.md | kept-in-AGENTS |
| 92 | PortalLoss | locator evicts different managed root handle | `managed root` | docs/ARCHITECTURE.md (HMI locator paragraph, §6) | already-documented |
| 93 | Preview | previewId; 11 mutation tools; claim retirement | `previewId` | docs/SupportedOperations/PROJECT_OPERATIONS_SUMMARY.md, docs/SupportedOperations/NETWORK_OPERATIONS_SUMMARY.md | already-documented |
| 94 | Preview | release failed claim only after no-send/no-change | `claim` | docs/SupportedOperations/PROJECT_OPERATIONS_SUMMARY.md, docs/SupportedOperations/PLC_OPERATIONS_SUMMARY.md | already-documented |
| 95 | Failure | engineering_rejected = EngineeringTargetInvocationException in ProjectMutation method | `EngineeringTargetInvocationException` | docs/SupportedOperations/NETWORK_OPERATIONS_SUMMARY.md, docs/SupportedOperations/PLC_OPERATIONS_SUMMARY.md | kept-in-AGENTS |
| 96 | Failure | VCI exact-root read classification exception | `exact-root` | docs/SupportedOperations/VCI_OPERATIONS_SUMMARY.md, docs/ARCHITECTURE.md | already-documented |
| 97 | Failure | engineeringError message 4,000 / chain 8 | `4,000` | docs/SupportedOperations/PROJECT_OPERATIONS_SUMMARY.md, docs/SupportedOperations/PLC_OPERATIONS_SUMMARY.md | already-documented |
| 98 | Failure | WorkerExecution.Classify/Describe | `WorkerExecution` | docs/SupportedOperations/PLC_OPERATIONS_SUMMARY.md, docs/ARCHITECTURE.md | kept-in-AGENTS |
| 99 | Failure | typed-type-import-outcome-v1 | `typed-type-import-outcome-v1` | docs/SupportedOperations/IMPORT_EXPORT_OPTIONS_SUMMARY.md, docs/ARCHITECTURE.md | already-documented |
| 100 | Failure | compileStage/compileReport owner target/other | `compileStage` | docs/SupportedOperations/PLC_OPERATIONS_SUMMARY.md, docs/SupportedOperations/IMPORT_EXPORT_OPTIONS_SUMMARY.md | already-documented |
| 101 | Identity | object.Equals not ReferenceEquals | `object.Equals` | docs/ARCHITECTURE.md | kept-in-AGENTS |
| 102 | Budget | 180,000/60,000 StructuredOperationBatchPayloadBudget | `StructuredOperationBatchPayloadBudget` | docs/ARCHITECTURE.md, docs/adr/records/2026-10-17-codebase-simplification-review-findings.md | kept-in-AGENTS |
| 103 | Budget | --max-item-chars raise-only 1,000,000 | `--max-item-chars` | docs/SupportedOperations/PLC_OPERATIONS_SUMMARY.md, docs/SupportedOperations/IMPORT_EXPORT_OPTIONS_SUMMARY.md | already-documented |
| 104 | Budget | project-tree/hardware/compile report fixed 60,000 | `fixed 60,000` | docs/ARCHITECTURE.md, docs/adr/records/2026-10-17-codebase-simplification-review-findings.md | already-documented |
| 105 | Budget | 256-char per-ID limit | `256` | docs/SupportedOperations/NETWORK_OPERATIONS_SUMMARY.md, docs/SupportedOperations/PLC_OPERATIONS_SUMMARY.md | already-documented |
| 106 | Budget | omission null when complete; delivery success false | `delivery success` | docs/SupportedOperations/LIBRARY_OPERATIONS_SUMMARY.md, docs/SupportedOperations/NETWORK_PHASE4_SUBNET_LIFECYCLE.md | already-documented |
| 107 | LibRead | library_read five operations | `list_dependencies` | docs/SupportedOperations/LIBRARY_OPERATIONS_SUMMARY.md, README.md | already-documented |
| 108 | LibRead | no Open/Retrieve/Save in read path | `Retrieve` | docs/SupportedOperations/PROJECT_OPERATIONS_SUMMARY.md, docs/SupportedOperations/LIBRARY_OPERATIONS_SUMMARY.md | kept-in-AGENTS |
| 109 | LibRead | ADR-0015 global reads use bound Portal | `0015` | docs/SupportedOperations/LIBRARY_OPERATIONS_SUMMARY.md, docs/ARCHITECTURE.md | already-documented |
| 110 | LibRead | SendBoundProjectRequestAsync | `SendBoundProjectRequestAsync` | docs/ARCHITECTURE.md, docs/adr/records/2026-10-17-codebase-simplification-review-findings.md | already-documented |
| 111 | LibRead | library_project_read standaloneOnly; notYetDelivered | `notYetDelivered` | docs/SupportedOperations/LIBRARY_OPERATIONS_SUMMARY.md, docs/ARCHITECTURE.md | already-documented |
| 112 | LibRead | GetGlobalLibraryInfos | `GetGlobalLibraryInfos` | docs/SupportedOperations/LIBRARY_OPERATIONS_SUMMARY.md, docs/ARCHITECTURE.md | already-documented |
| 113 | LibRead | PageSnapshotStore<T>/SnapshotPager | `PageSnapshotStore` | docs/ARCHITECTURE.md | already-documented |
| 114 | LibRead | unreadable flag null with diagnostic | `never false` | README.md | already-documented |
| 115 | LibRead | typeName/typeGuid; folderPath [] root | `typeGuid` | docs/SupportedOperations/LIBRARY_OPERATIONS_SUMMARY.md | already-documented |
| 116 | LibWrite | 22 operations; LibraryWriteMethods.Validate | `LibraryWriteMethods` | docs/ARCHITECTURE.md | already-documented |
| 117 | LibWrite | library_global_plan/library_project_plan | `library_global_plan` | docs/ARCHITECTURE.md (Library writes) | moved |
| 118 | LibWrite | CapabilityOperations(items) | `CapabilityOperations` | docs/ARCHITECTURE.md, docs/adr/0016-library-write-staging-and-lifecycle-prompt.md | already-documented |
| 119 | LibWrite | ConfirmsCall(items) prompts once for global lifecycle | `ConfirmsCall` | docs/ARCHITECTURE.md, docs/adr/0016-library-write-staging-and-lifecycle-prompt.md | already-documented |
| 120 | LibWrite | PlansBeforeApply opt-out | `PlansBeforeApply` | docs/ARCHITECTURE.md, docs/adr/0017-library-writes-apply-without-planning.md | already-documented |
| 121 | LibWrite | createdByItem | `createdByItem` | docs/SupportedOperations/LIBRARY_OPERATIONS_SUMMARY.md, docs/ARCHITECTURE.md | already-documented |
| 122 | LibLife | close_global closeAction; save only when modified | `closeAction` | docs/SupportedOperations/LIBRARY_OPERATIONS_SUMMARY.md, docs/adr/0016-library-write-staging-and-lifecycle-prompt.md | already-documented |
| 123 | LibLife | library_discards_changes | `library_discards_changes` | docs/SupportedOperations/LIBRARY_OPERATIONS_SUMMARY.md, docs/adr/0016-library-write-staging-and-lifecycle-prompt.md | already-documented |
| 124 | LibLife | UserGlobalLibrary; Compressed .zal21 | `.zal21` | docs/SupportedOperations/LIBRARY_OPERATIONS_SUMMARY.md, docs/adr/0016-library-write-staging-and-lifecycle-prompt.md | already-documented |
| 125 | LibLife | library_master_copy_exists; actualName; ThrowIfExists | `library_master_copy_exists` | docs/SupportedOperations/LIBRARY_OPERATIONS_SUMMARY.md | already-documented |
| 126 | LibLife | alreadyOpen plan-time evidence | `alreadyOpen` | docs/SupportedOperations/LIBRARY_OPERATIONS_SUMMARY.md | already-documented |
| 127 | LibLife | delete_folder contents 200 contentsTruncated | `contentsTruncated` | docs/SupportedOperations/LIBRARY_OPERATIONS_SUMMARY.md | already-documented |
| 128 | LibLife | library_state_unverifiable | `library_state_unverifiable` | docs/SupportedOperations/LIBRARY_OPERATIONS_SUMMARY.md, docs/IMPROVEMENT_LOG.md | already-documented |
| 129 | LibLife | folder names ordinal; PLC groups OrdinalIgnoreCase | `OrdinalIgnoreCase` | docs/SupportedOperations/LIBRARY_OPERATIONS_SUMMARY.md, docs/ARCHITECTURE.md | already-documented |
| 130 | LibLife | LibraryWritePayloadContract.ValidateEnvelopeOutcome | `LibraryWritePayloadContract` | docs/ARCHITECTURE.md (Library writes: validates raw `libraryWriteOutcome` before the permissive reader) | already-documented |
| 131 | LibLife | LibraryVerificationPolicy | `LibraryVerificationPolicy` | docs/ARCHITECTURE.md | already-documented |
| 132 | LibType | create_type ExclusiveAccess; rollback on failed linkage | `create_type` | docs/SupportedOperations/PLC_OPERATIONS_SUMMARY.md, docs/SupportedOperations/LIBRARY_OPERATIONS_SUMMARY.md | already-documented |
| 133 | LibType | CreateFromDocuments; never pass DirectoryInfo from CreateDirectory | `Directory.CreateDirectory` | docs/ARCHITECTURE.md (Library writes, `create_type_version`) | kept-in-AGENTS; moved |
| 134 | LibType | replaceInWork default false | `replaceInWork` | docs/SupportedOperations/LIBRARY_OPERATIONS_SUMMARY.md, docs/ARCHITECTURE.md | already-documented |
| 135 | LibType | library_version_not_higher | `library_version_not_higher` | docs/SupportedOperations/LIBRARY_OPERATIONS_SUMMARY.md | already-documented |
| 136 | LibType | version components 3 parts not 0.0.0 | `0.0.0` | docs/SupportedOperations/PROJECT_OPERATIONS_SUMMARY.md, docs/SupportedOperations/LIBRARY_OPERATIONS_SUMMARY.md | already-documented |
| 137 | LibType | set_default requires exact version; no inWork | `set_default_type_version` | docs/SupportedOperations/LIBRARY_OPERATIONS_SUMMARY.md, docs/adr/0017-library-writes-apply-without-planning.md | already-documented |
| 138 | LibType | instancePaths | `instancePaths` | docs/SupportedOperations/LIBRARY_OPERATIONS_SUMMARY.md | already-documented |
| 139 | LibType | type content via plc_read -> create_type_version -> release | `create_type_version` | docs/SupportedOperations/PLC_OPERATIONS_SUMMARY.md, docs/SupportedOperations/LIBRARY_OPERATIONS_SUMMARY.md | already-documented |
| 140 | LibMeta | includeMetadata only global inspect | `includeMetadata` | docs/SupportedOperations/LIBRARY_OPERATIONS_SUMMARY.md, docs/ARCHITECTURE.md | already-documented |
| 141 | LibMeta | LibraryMetadataReader | `LibraryMetadataReader` | docs/ARCHITECTURE.md | already-documented |
| 142 | LibMeta | AuthorMetadataRules 255 | `AuthorMetadataRules` | docs/ARCHITECTURE.md, docs/IMPROVEMENT_LOG.md | already-documented |
| 143 | LibMeta | set_comments/set_languages transactions; end-state | `set_languages` | docs/SupportedOperations/LIBRARY_OPERATIONS_SUMMARY.md, docs/ARCHITECTURE.md | already-documented |
| 144 | LibMeta | comments NotSupported vs languages TargetInvocation; don't unify | `EngineeringNotSupportedException` | docs/SupportedOperations/NETWORK_OPERATIONS_SUMMARY.md, docs/SupportedOperations/HMI_OPERATIONS_SUMMARY.md | already-documented (generic "do not unify" rule kept in AGENTS) |
| 145 | Conv | WindowsPath ADR-0022 | `WindowsPath` | docs/ARCHITECTURE.md, docs/adr/0022-windows-path-semantics-off-windows.md | kept-in-AGENTS |
| 146 | Conv | worker methods in Program.cs switch | `Program.cs` | docs/SupportedOperations/NETWORK_PHASE4_SUBNET_LIFECYCLE.md, docs/ARCHITECTURE.md | kept-in-AGENTS |
| 147 | Conv | Contracts no Siemens deps | `netstandard2.0` | docs/ARCHITECTURE.md, docs/adr/records/2026-10-17-codebase-simplification-review-findings.md | kept-in-AGENTS |
