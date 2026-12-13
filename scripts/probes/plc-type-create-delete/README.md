# PLC data type create/delete probe

Standalone V21 Openness probe for `plc_write` `create_type` / `delete_type` (issue #271). It calls
Siemens Openness directly and does not reference the MCP host or worker. Run it only against an
explicitly authorized disposable project already open in Portal. It creates objects named
`ZZ_P271_*` (types, one type folder, blocks, temporary external sources, one project-library
folder), refuses every confirmation, deletes everything it owns in a `finally`, and never saves.

## Cases

| Case | Native call                                                                                                                                                                                        | Observation                                                     |
| ---- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | --------------------------------------------------------------- |
| P1   | `GenerateBlocksFromSource` (root: parameterless, folder: `PlcTypeUserGroup`) and `Types.Import(file, ImportOptions.None)` into the PLC Types root, a user folder and, with `--unit`, the unit root | native outcome, every type of that name with folder and members |
| P2   | source generation over an existing name at the same path                                                                                                                                           | as P1                                                           |
| P3   | source and XML create while the name exists in another folder, and (with `--unit`) in the other software scope                                                                                     | as P1                                                           |
| P4   | XML `ImportOptions.None` over an existing name at the same path                                                                                                                                    | as P1                                                           |
| P5   | `PlcType.Delete()` on an unused, unlinked type                                                                                                                                                     | native outcome, absence                                         |
| P6   | `PlcType.Delete()` on a type used by a UDT member, a global DB member and an FB input                                                                                                              | users' consistency, diagnostic compile of each user             |
| P7   | `PlcType.Delete()` on a Committed and an InWork library-linked instance, no transaction                                                                                                            | library versions and instance counts before and after           |
| P8   | `CrossReferenceService.GetCrossReferences(AllObjects)` on the P6 type, before and after compiling                                                                                                  | full source/reference/location tree                             |

Source generation mirrors the worker's `ExternalSourceScope`: the file is UTF-8 with BOM, registered
under the owning scope's external source group, generated, and the node removed on every path. An
inconsistent type cannot be exported, so member reads compile first (`compile-for-export` events),
except during the uncompiled P8 phase.

```powershell
dotnet build scripts/probes/plc-type-create-delete/PlcTypeCreateDeleteProbe.csproj -c Release -m:1 --output $bin
& "$bin\PlcTypeCreateDeleteProbe.exe" --pid $portalPid --project $projectAp21 --cases none --output $fresh0   # read-only inventory
& "$bin\PlcTypeCreateDeleteProbe.exe" --pid $portalPid --project $projectAp21 --plc $plcName --unit $unitName --output $fresh1 > journal.jsonl
& "$bin\PlcTypeCreateDeleteProbe.exe" --pid $portalPid --project $projectAp21 --plc $plcName --unit $unitName --cleanup-only true --output $fresh2
```

`--cases` takes a comma list of `P1`…`P7` (P8 runs inside P6). The final event reports whether the
inventory (types, blocks, sources, type folders, library folders) matches the start exactly.
