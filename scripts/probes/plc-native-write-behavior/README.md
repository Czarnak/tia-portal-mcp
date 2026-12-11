# PLC native write behavior probe

This standalone V21 Openness probe investigates the native calls behind PLC content replacement
and block/group deletion. It does not reference the MCP host, worker, or proposed library-instance
guards. Run it only against an explicitly authorized disposable project and library.

The question is whether TIA performs the requested operation, refuses it explicitly, silently
ignores it, or crashes. A successful replacement that changes library linkage is a separate
observation. A modal refusal or an untested combination does not itself justify a product guard.
The repository-wide guard policy is [ADR-0021](../../../docs/adr/0021-native-evidence-before-write-guards.md), summarized in [AGENTS.md](../../../AGENTS.md).

## Evidence rules

- Each case has independent, uniquely named fixtures; no candidate operation is replayed.
- Record the exact native API, submitted documents, fixture preparation, language and version state.
- Record native returns, transfer states, exceptions and confirmation events independently from
  fresh postconditions. An exception does not establish that nothing changed.
- Verify real changed content with an added interface member, and deletions through fresh target
  and descendant lookup. Export hashes alone cannot establish these postconditions.
- Preserve immediate readback separately. If an XML/document import leaves an exact owned target
  unexportable, a separate diagnostic compile of that target can enable fresh readback. Retain both
  observations and the compile receipt; never replace the native import result with the diagnostic
  outcome, compile the whole PLC as a fallback, or repeat the candidate operation.
- Record library linkage and version identity/state separately from the requested content change.
- Distinguish initial InWork versions from versions reached through release and Edit.
- A timeout means unresolved. A modal requires observed UI evidence; a crash requires independent
  Portal process/diagnostic evidence. A helper exit alone proves neither.
- An unchanged SimaticSD package is a roundtrip control, not a changed-content success or silent
  refusal test. Preserve returned transfer state and messages, including failure without exception.
- Match the production candidate call's transaction boundary. Fixture preparation and cleanup are
  separate from the candidate operation, so rollback cannot conceal its actual effects.
- Cleanup removes only owned fixtures and compares the remaining inventory with the initial one.
  Never save the disposable project or library automatically.

## Matrix

The core matrix contains 28 independent cases:

| Operation | Variants | Cases |
| --- | --- | ---: |
| Content replacement | FB, FC, UDT; plain, InWork, Committed; XML and source | 18 |
| Direct block deletion | FB, FC; plain, InWork, Committed | 6 |
| Nested block-group deletion | all plain, all committed, mixed with InWork FB, mixed with InWork FC | 4 |

Additional rows distinguish edited InWork versions, graphical block XML and native SimaticSD
roundtrips where valid native exports are available. Unsupported or unexecuted rows stay explicitly
unqualified. Public PLC formats are `xml` and `source`; SimaticSD is an internal block-import route,
not another public format. UDT deletion and type-group deletion are outside this public PLC surface.
Resolved patches use the existing replacement routes.

## Starting evidence

The [November 7 native probes](../../../docs/superpowers/acceptance/reports/2026-11-07-library-types-native-probes.md)
record InWork FB/UDT XML modal refusals, an unchanged-package SimaticSD refusal and a committed UDT
replacement that succeeded while removing its linkage. They do not qualify FCs or graphical bodies.
The [November 8 library verification](../../../docs/superpowers/acceptance/reports/2026-11-08-library-types-live-verification.md)
qualifies the library version workflow on its stated fixtures. The
[November 28 guard verification](../../../docs/superpowers/acceptance/reports/2026-11-28-plc-library-instance-guards-verification.md)
proves public planning refusals and its listed positive controls; guarded calls never reached native
replacement. Use these reports to select missing cases, not to infer outcomes for the whole matrix.

## Build and run

The helper targets .NET Framework 4.8 and loads installed V21 Base/Step7 assemblies. Siemens DLLs
are not copied or committed. Build separately from the product solution, into fresh output and
intermediate directories. Preserve every executable and source snapshot pinned by earlier evidence;
do not overwrite an old `bin/Debug` executable when building a later source revision.

```powershell
$probeBuildRoot = Join-Path (Get-Location).Path 'TestResults\native-plc-probe-build-unique'
if (Test-Path -LiteralPath $probeBuildRoot) { throw 'Choose a fresh build directory.' }
$probeBinaryOutput = Join-Path $probeBuildRoot 'bin'
$probeIntermediateOutput = (Join-Path $probeBuildRoot 'obj') + '/'
dotnet build scripts/probes/plc-native-write-behavior/PlcNativeWriteProbe.csproj -m:1 `
  --output $probeBinaryOutput `
  -p:BaseIntermediateOutputPath=$probeIntermediateOutput `
  -p:MSBuildProjectExtensionsPath=$probeIntermediateOutput
python -m unittest discover -s scripts/probes/plc-native-write-behavior -p "test_*.py"
```

The runner requires an exact Portal PID, already-open disposable project, disposable global
library, fresh output directory and unique run ID. Use the approved paths for the current run;
the example below intentionally uses placeholders:

Run this example in the same PowerShell session as the build above, reusing `$probeBinaryOutput`.

```powershell
$probeOutput = Join-Path (Get-Location).Path 'TestResults\native-plc-probe-unique'
python scripts/probes/plc-native-write-behavior/run_probe.py `
  --executable (Join-Path $probeBinaryOutput 'PlcNativeWriteProbe.exe') `
  --pid 12345 --project C:\Disposable\Test\Test.ap21 `
  --library C:\Disposable\Library\Library.al21 `
  --output $probeOutput --run-id UniqueRun
```

Add `--case R-FB-Plain-Source` to run one case, or `--inventory-only` to collect the baseline
without fixture preparation or candidate mutations. The default run selects the 28 core cases;
optional edited InWork, LAD and SimaticSD cases require explicit `--case` selection. The supervisor
prints pending notices every 15 seconds and defaults to a 300-second request deadline.

Run commands serialized with other TIA work. Inspect pending native calls through the Portal UI before
classifying them. Do not automatically dismiss unrelated dialogs, terminate Portal, retry a
candidate, or continue after an unresolved mutation outcome.

The helper subscribes to Openness `Confirmation` only during its own synchronous startup,
inventory, command execution (including failed-command readback), and helper-owned read-only
library close. It releases the handler before ready/response output and idle stdin waits;
`Disposed` stays subscribed for attachment-loss evidence. There is no `Notification` handler.
Other clients' access prompts therefore remain native UI while the helper is idle. Keep their
native calls separate from helper commands; callback scoping does not permit concurrent native
operations. Existing confirmation choices and unexpected-confirmation refusals remain unchanged.
Terminal cleanup finishes before an exit or other terminal response. Failed handler release is
fatal and produces no normal response or idle continuation.

This callback-lifetime correction is separate from the historical native matrix's pinned source
and binary. Retain those fingerprints unchanged and record the actual source/build hashes for
each later run; current reusable source is not the executable used by an earlier report.

The helper also accepts newline-delimited JSON on stdin for individually supervised commands:
`inventory`, `prepare`, `run`, `inspect`, `cleanup`, `exit`. Stdout and the flushed journal contain
JSON progress/response events. Keep raw native evidence local until reviewed for unrelated project
data and machine-specific paths; retain selected native inputs/results with a scoped report under
[acceptance reports](../../../docs/superpowers/acceptance/reports/).
