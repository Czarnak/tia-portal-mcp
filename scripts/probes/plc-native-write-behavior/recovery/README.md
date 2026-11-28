# Interrupted native-probe cleanup

This separate V21/net48 helper cleans the recorded fixtures of an interrupted
[native probe](../README.md). It has no candidate preparation, import, generation or replay route.
It does not save or close the project. Run only with explicit authorization to remove the original
run's fixtures, and serialize it with every other native TIA operation.

Build with `dotnet build scripts/probes/plc-native-write-behavior/recovery/Recovery.csproj -m:1`.
The executable is `bin/Debug/net48/PlcNativeWriteRecovery.exe`; `--self-test` performs admission
checks without native calls. The separate build does not overwrite the pinned probe executable.

Required runtime arguments are `--pid`, `--project`, `--library`, `--output`, `--run-id` and
`--recover-from`. Use the exact approved Portal/project/library, a fresh absolute output directory,
the original run ID, and the interrupted run's `native` evidence directory. The helper checks those
assertions against its original journal and hashes the saved manifests and baseline.

Wait for `ready`, then send newline-delimited JSON commands on stdin:

```json
{"id":"inspect","command":"inventory"}
{"id":"cleanup","command":"cleanup"}
{"id":"exit","command":"exit"}
```

Inspect the inventory/preflight result before requesting cleanup. Cleanup is permitted once;
an uncertain result requires inspection rather than another cleanup request. Unknown objects,
paths, groups (including empty groups), type GUIDs or foreign instances stop the operation.
Ordinary software units are inspected; safety-unit coverage is explicitly unsupported and its
presence stops recovery. Only recorded InWork instances are compiled for release, with no PLC-wide
fallback. Global-library reads stay read-only, and borrowed objects are not closed.

Original native group handles were not persisted. Recovery therefore requires new authorization
for the exact recorded names, kinds, paths, creation type GUIDs and complete checked namespace;
it does not claim historical native group identity. Fresh handles are pinned and rechecked next
to deletion. Preserve the immutable original evidence and review the final namespace and structural
baseline comparison before declaring restoration complete.
