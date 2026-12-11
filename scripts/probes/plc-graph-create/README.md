# PLC GRAPH create probe

Standalone V21 Openness probe for `create_block` with `language: GRAPH` (issue #260). It calls
Siemens Openness directly and does not reference the MCP host or worker. Run it only against an
explicitly authorized disposable project already open in Portal. It creates blocks named
`ZZ_P260_*`, compiles each one as a diagnostic, deletes them in a `finally`, and never saves.

## Cases

| Case | Native call | Observation |
| --- | --- | --- |
| P1 | `PlcBlockComposition.CreateFB(name, true, 1, ProgrammingLanguage.GRAPH)` | native outcome, fresh lookup |
| P2 | `Blocks.Import` of a renamed export (P1's, or the `--template` GRAPH FB exported read-only) | native outcome, fresh lookup, compile, export after compile |
| P3 | `Blocks.Import` of the FB template the generator emitted before the fix | native outcome, fresh lookup |
| P4-* | `Blocks.Import` of every `*.xml` in `--import-dir`, name overwritten | native outcome, fresh lookup, compile, export after compile |

The native outcome and the fresh postcondition are recorded separately. The compile is diagnostic
only and never replaces the native result.

```powershell
dotnet build scripts/probes/plc-graph-create/PlcGraphCreateProbe.csproj -c Release -m:1 --output $bin
& "$bin\PlcGraphCreateProbe.exe" --pid $portalPid --project $projectAp21 --plc $plcName `
  --cases P1,P2,P3 --template "$plcName/$graphFb" --import-dir $variants --output $freshDir > journal.jsonl
& "$bin\PlcGraphCreateProbe.exe" --pid $portalPid --project $projectAp21 --plc $plcName --cleanup-only true --output $freshDir2
```

`--cases none` with no `--import-dir` only lists existing GRAPH FBs.

## Refreshing the worker's GRAPH FB fixture

`TiaMcpServer.OpennessWorker/Openness/BlockFixtures/GraphFb.xml` is a real Portal export of a GRAPH
FB created in the UI (default Step1/Trans1 sequence), reduced as follows:

1. Remove `<DocumentInfo>` (creation time, installed products).
2. Replace every `<MultilingualText ID=".." CompositionName="..">…</MultilingualText>` with its
   self-closing form, and delete every `<MultiLanguageText …>` element (project languages).
3. Delete the member `<Comment Informative="true">` and `<StartValue Informative="true">` elements
   (ignored on import). The three `SetPoint` attributes marked `Informative` stay.
4. Keep the full system interface, including the `SystemDefined` attributes, and the whole
   `<Graph>` network source.
5. Replace the block name with `__BLOCK_NAME__`, drop `<Number>` and add
   `<AutoNumber>true</AutoNumber>` as the first attribute, so Portal picks a free number.

Then run P4 with the reduced file on each CPU family and require: import succeeds, the diagnostic
compile has 0 errors, and the export after compile equals the UI-created block's export apart from
`Created`, `Name` and `Number`. An empty interface imports but fails to compile; a flattened
interface compiles but loses the system parameters' access flags.
