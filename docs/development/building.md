# Building from source

How to build the solution, run the test suite with coverage, and run the server locally
from a source checkout. See [CONTRIBUTING](../../CONTRIBUTING.md) for the contribution
workflow itself.

## Build From Source

Use a stable .NET 10 SDK. The repository requires SDK `10.0.400` or newer within the .NET 10
feature bands; `global.json` uses `latestFeature` roll-forward and excludes prerelease SDKs.

```powershell
dotnet restore TiaMcpServer.slnx
dotnet build TiaMcpServer.slnx -m:1
```

The `-m:1` option serializes solution builds. The MCP host project also builds and copies the net48 Openness worker, so serialized builds avoid duplicate parallel worker builds during local development.

The source build creates the .NET 10 host and copies the .NET Framework worker into:

```text
TiaMcpServer\bin\Debug\net10.0\openness-worker
```

Custom .NET integrations that compile directly against the C# MCP SDK must review the
ModelContextProtocol 2.2 migration notes and retest protocol negotiation, tool schemas, and
structured results. Normal `tia-mcp` users do not install that NuGet package: the framework-dependent
global tool uses the supported .NET 10 runtime, while the separate self-contained `win-x64` archive
includes the host runtime.

### Version of a build

A release gets its version from its Git tag: `publish.yml` passes `/p:Version`. Any other build is named
after the latest release tag, so there is no number to change for a release. For example,
`4.8.0-local.12.g1a2b3c4d` is commit `1a2b3c4d`, 12 commits after `v4.8.0`.
`scripts/install-local-tool.ps1` uses the same form. The target is in `Directory.Build.targets`.

The tag has to be in your clone, so run `git fetch --tags` after a release. A build without any release
tag, for example from a source archive, has the version `0.0.0-local`.

### Generated Openness references

`reference-stubs/Siemens.Engineering.Base/`, `reference-stubs/Siemens.Engineering.Step7/` and `reference-stubs/Siemens.Engineering.WinCCUnified/`
contain the minimal C# declarations used by the current worker and the locked compile-only
`reference-stubs/TiaMcpServer.OpennessReferenceProbe/`. The dedicated solution is
`reference-stubs/TiaMcpServer.ReferenceStubs.sln`. The old tracked references already contained
Multiuser types, but were opaque and much broader than necessary. The reviewed source now
owns the generated `ref/Siemens.Engineering.Base.dll`, `ref/Siemens.Engineering.Step7.dll` and `ref/Siemens.Engineering.WinCCUnified.dll` (the WinCC Unified stub backs `hmi_read`; all three share one source hash).

Restore both solutions and run the default read-only verifier:

```powershell
dotnet restore TiaMcpServer.slnx -m:1
dotnet restore reference-stubs/TiaMcpServer.ReferenceStubs.sln -m:1
pwsh -NoProfile -File scripts/verify-reference-stubs.ps1 -Configuration Release -NoRestore
```

The verifier builds in a temporary directory, compiles the probe, and checks both generated and
tracked artifact identities and canonical source-hash metadata. It does not replace tracked
artifacts by default. After an intentional source change, explicitly regenerate, inspect the
source and binary diff, then verify again without `-Update`:

```powershell
pwsh -NoProfile -File scripts/verify-reference-stubs.ps1 -Configuration Release -NoRestore -Update
pwsh -NoProfile -File scripts/verify-reference-stubs.ps1 -Configuration Release -NoRestore
```

`-Update` replaces only the three known reference DLLs after validation. Both retain their Siemens
assembly simple names, version `21.0.0.0`, and public-key token `29bfe5fdf4ba5d3b` through
`reference-stubs/Siemens.Engineering.PublicKey.snk`, a public-only key used for delay signing.
No private Siemens key or proprietary implementation is present; these compile aids must never
be loaded at runtime.

The canonical SHA256 digest includes ordered repository-relative paths, lengths, and raw bytes
of the selected C# and project inputs, both relevant build-property files, and the public key.
`.gitattributes` pins those exact text inputs to CRLF; preserve that scoped policy when editing
or regenerating. `StubSourceHash` records source provenance. Whole-PE SHA256 hashes are useful
diagnostics, but compiler patch versions can change PE bytes without changing the canonical
source hash; do not require cross-compiler binary byte equality as a provenance check.

Force stub mode for an offline Release build:

```powershell
dotnet build TiaMcpServer.slnx -m:1 --no-restore -c Release /p:UseTiaPortalReferenceStubs=true
```

For signature compatibility, build both the solution and locked probe against the installed
`PublicAPI\V21\net48` folder. On V21.1, replace `Portal V21` with `Portal V21.1`; the rest of the path
stays the same:

```powershell
dotnet build TiaMcpServer.slnx -m:1 --no-restore -c Release /p:UseTiaPortalReferenceStubs=false /p:TiaPortalV21Dir="C:\Program Files\Siemens\Automation\Portal V21\PublicAPI\V21\net48"
dotnet build reference-stubs/TiaMcpServer.OpennessReferenceProbe/TiaMcpServer.OpennessReferenceProbe.csproj -m:1 --no-restore -c Release /p:UseTiaPortalReferenceStubs=false /p:TiaPortalV21Dir="C:\Program Files\Siemens\Automation\Portal V21\PublicAPI\V21\net48"
```

The worker build fails when `Siemens.Engineering.Base.dll` in that folder is not version `21.0.0.0`. The
`PublicAPI\V21.1\net48` folder of a V21.1 installation holds `21.1.0.0` and cannot be used. Without
`TiaPortalV21Dir`, the build uses the V21 folder, then the V21.1 one (see `Directory.Build.props`).

The worker and probe log the selected reference directory and mode. Stub success proves the
reviewed declarations compile; installed-reference success proves signature compatibility.
Neither executes TIA, Project Server, or PLC operations or proves live behavior. Operation-specific
live acceptance is a separate gate for later runtime work.

Generated stubs are excluded from runtime output. All `Siemens.Engineering*.dll` files, including
installed real references, are excluded from the NuGet package and staged worker payload.
The net48 worker still loads real assemblies from the local TIA installation at runtime.

The Multiuser foundation contracts are passive, Siemens-free DTOs with explicit JSON nulls;
capability descriptions do not grant authorization, and `sessionBind` differs from `sessionOpen`.
They add no MCP tool, dispatch operation, `.als21` lifecycle support, or binding change. PR 2
owns internal context integration and must be planned from merged `main` after PR 1 evidence
and review are accepted. Public selection/open and later save, close, discard, and commit remain
deferred. Existing `bind_project`, lifecycle confirmation, access modes, and audit v2 remain
as documented in the [installation guide](../guides/installation.md).

### Setup window

`TiaMcpServer.Setup` builds the window of the release zip. It starts the `TiaMcpServer.exe` of its own
folder, so put both programs into one folder to try it:

```powershell
dotnet publish TiaMcpServer/TiaMcpServer.csproj -m:1 -c Release -r win-x64 --self-contained true /p:PublishSingleFile=true /p:PackAsTool=false -o out/tia-mcp
dotnet publish TiaMcpServer.Setup/TiaMcpServer.Setup.csproj -c Release -o out/tia-mcp
.\out\tia-mcp\TiaMcpSetup.exe
```

The `setup-window.yml` workflow does the same and then runs `scripts/verify-setup-window.ps1`, which
operates the window and checks the files of the AI apps. The script changes the AI apps of the
current user, so it only runs in CI. The workflow run keeps the screenshots.

### Installer

`scripts/build-installer.ps1` packs that folder. It downloads Velopack's tool `vpk` in the version of the
`Velopack` package of the setup window, and also works on Linux:

```powershell
./scripts/build-installer.ps1 -AppFolder out/tia-mcp -Version 1.2.3 -OutputFolder out/installer
```

To try an update without a release, build two versions whose window looks for updates on this computer.
The second run also creates the small file with the changes:

```powershell
foreach ($version in '90.0.0', '90.1.0') {
  dotnet publish TiaMcpServer/TiaMcpServer.csproj -m:1 -c Release -r win-x64 --self-contained true /p:PublishSingleFile=true /p:PackAsTool=false /p:Version=$version -o out/$version
  dotnet publish TiaMcpServer.Setup/TiaMcpServer.Setup.csproj -c Release /p:Version=$version /p:UpdateSource=http://localhost/owner/repo -o out/$version
  ./scripts/build-installer.ps1 -AppFolder out/$version -Version $version -OutputFolder out/installer
  Copy-Item out/installer/TiaPortalMcp-win-Setup.exe out/setup-$version.exe
}
./out/setup-90.0.0.exe
./scripts/serve-update.ps1 -UpdateFolder out/installer -UpdateVersion 90.1.0
```

Open the window from the Start menu again, and it offers version 90.1.0. Uninstall the program afterwards.
The `setup-window.yml` workflow does the same with `scripts/verify-installer.ps1`, which only runs in CI.

To publish a beta, use a version with a suffix, for example `v1.2.3-beta.1`. It becomes a pre-release on
GitHub, and the setup window offers it only to users of a beta.

### Startup subprocess tests

`RemovedOptionTests` launches the host with `dotnet run --no-build --no-restore` in the
test assembly's configuration. Build the solution from the current checkout before running
these tests, including filtered runs. Building only `TiaMcpServer.Tests` links host source
into the test assembly but does not build the host executable; an isolated test run can
otherwise launch a stale binary or fail because it is missing.

For an offline Debug run with Siemens reference stubs:

```powershell
dotnet build TiaMcpServer.slnx -m:1 /p:UseTiaPortalReferenceStubs=true
dotnet test TiaMcpServer.Tests/TiaMcpServer.Tests.csproj --no-build --no-restore --filter FullyQualifiedName~RemovedOptionTests
```

For Release tests, pass `--configuration Release` to both commands. Use the same
solution-build prerequisite before the full suite and coverage runs below.

### Coverage

CI collects coverage, then enforces an 80% scoped line-coverage threshold locally (before the Codecov upload, which stays reporting-only). Run the same scoped collection and threshold check locally:

```powershell
$results = Join-Path 'TestResults' ('local-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
dotnet test TiaMcpServer.Tests/TiaMcpServer.Tests.csproj --collect:"XPlat Code Coverage" --settings TiaMcpServer.Tests/coverage.runsettings --results-directory $results --filter "Category!=Packaging"
$report = Get-ChildItem -LiteralPath $results -Recurse -Filter coverage.cobertura.xml | Select-Object -First 1
./scripts/verify-coverage-threshold.ps1 -CoveragePath $report.FullName -MinimumLineRate 0.80
```

The packaging tests (`BuildVersionTests`, `DoctorPackageVerificationScriptTests` and `ReferenceStubVerificationScriptTests`, tagged `Category=Packaging`) are excluded from this run: they exercise MSBuild targets and the verification scripts in child processes and add no coverage. CI runs them in the separate `packaging.yml` workflow, only when a pull request or push to `main` changes a product `.csproj`, `Directory.Build.props`, `Directory.Build.targets`, `global.json`, `scripts/verify-doctor-package.ps1`, `scripts/verify-reference-stubs.ps1`, `reference-stubs/`, or the three test files. When you change those files, run them locally after the solution build:

```powershell
dotnet test TiaMcpServer.Tests/TiaMcpServer.Tests.csproj --filter "Category=Packaging"
```

`coverage.runsettings` scopes the Cobertura report to `TiaMcpServer` and `TiaMcpServer.Contracts`; test assemblies, `TiaMcpServer.FakeWorker`, and `TiaMcpServer.OpennessWorker` are excluded. `verify-coverage-threshold.ps1` exits non-zero below the threshold.

## Build and test on Linux or macOS

The server only runs on Windows, but the solution builds with reference stubs and the default
test suite runs on Linux and macOS, as it does in cloud agent sessions and in the
`build-and-test-linux` job of the Linux CI workflow (`.github/workflows/linux.yml`). Install the .NET 10 SDK (for example with
[`dotnet-install.sh`](https://learn.microsoft.com/dotnet/core/tools/dotnet-install-script)
`--channel 10.0`), then run the same commands as CI:

```bash
dotnet build TiaMcpServer.slnx -m:1 /p:UseTiaPortalReferenceStubs=true
dotnet test TiaMcpServer.Tests --no-build --filter "Category!=Packaging"
```

The SDK supplies the .NET Framework reference assemblies the net48 worker compiles against;
the worker itself never runs there. Expect skipped tests, each with its reason:

- `Windows-only: <subject>` (`[WindowsFact]`/`[WindowsTheory]`): the test is about Windows
  itself, such as the registry, SID translation, `cmd.exe`, `where.exe`, mandatory file locks,
  or the `WindowsPath` parity check against the real Windows `System.IO.Path`.
- `Requires pwsh: <subject>`: the test runs a repository PowerShell script and `pwsh` is not on
  `PATH` (GitHub's Ubuntu runners have it).

Engineering paths such as `C:\Projects\Line.ap21` keep their Windows meaning on every OS
because product code handles them through `WindowsPath` (see
[ARCHITECTURE](../ARCHITECTURE.md)). Packaging tests stay Windows-only.

## Run Locally

Start TIA Portal V21 or V21.1 first and open a project, then run:

```powershell
dotnet run --project TiaMcpServer
```

The server uses MCP over stdio, so it is normally launched by an MCP client rather than used interactively in a terminal.

You can test the Openness worker directly for internal diagnostics (the worker protocol is not the public MCP API):

```powershell
'{ "method": "browse_project_tree", "projectPath": null }' | .\TiaMcpServer.OpennessWorker\bin\Debug\net48\TiaMcpServer.OpennessWorker.exe
```

Use the dedicated `network_read` and `network_write` MCP tools for hardware discovery,
catalog lookup, device creation, and device configuration.

Expected successful response shape:

```json
{ "success": true, "payload": "[...]" }
```

Expected error response shape:

```json
{
  "success": false,
  "error": "No running TIA Portal V21 or V21.1 instance found. Please start TIA Portal before using the MCP server."
}
```
