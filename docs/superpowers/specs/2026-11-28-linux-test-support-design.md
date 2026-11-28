# Linux test support — design

Status: draft for approval · Branch: `feat/linux-test-support` · Baseline: `main` at `48c4f80`

## 1. Intent

The server is Windows-only and stays Windows-only. The development workflow should not be:
cloud agent sessions and contributors on Linux or macOS should be able to build the solution
and run the default test suite (`Category!=Packaging`) green, without TIA Portal and without
Windows. A required Linux CI job keeps it that way.

Success means: a developer on Linux runs the same two commands as CI and gets zero failures;
every test that cannot be meaningful off Windows is **visibly skipped with a reason**, not
silently missing; Windows behaviour of the shipped product does not change.

## 2. Current state (measured on Linux, .NET SDK 10.0.404, `main` at `48c4f80`)

- `dotnet build TiaMcpServer.slnx -m:1 /p:UseTiaPortalReferenceStubs=true` **succeeds**,
  including the net48 worker (the SDK supplies .NET Framework reference assemblies; `ref/`
  supplies Siemens stubs).
- `dotnet test TiaMcpServer.Tests --filter "Category!=Packaging"`: 9,088 tests, **7,406 passed, 1,841 failed**.
- With the two hard-coded `.exe` names worked around (a local symlink, not a code change):
  **pending re-measurement on `48c4f80`** (on the previous `main`, 049100a: 8,466 passed, 622 failed of 9,088).

Root causes of the remaining failures:

| Approx. tests | Cause |
|---|---|
| ~410 | **Windows path semantics.** Product code canonicalises and validates engineering paths with the *host OS* rules of `System.IO.Path`. On Linux `C:\Projects\A.ap21` is relative, so `GetFullPath` prefixes the working directory; `\` is not a separator, so `GetFileName`/`GetDirectoryName`/`Combine` misbehave; `GetInvalidFileNameChars` only contains `/` and NUL. This breaks binding, lifecycle, cursors (which carry the path), VCI path policy, block bundle names, library paths and hashes that include a canonical path. |
| ~111 | **Scripted PowerShell workers.** About 10 test files start `%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe` with inline scripts as a fake worker process. |
| 38 | **Named `EventWaitHandle`** (`NetworkObjectPaginationCoordinatorTests`), Windows-only in .NET. |
| ~30 | **Genuinely Windows behaviour:** registry, `WindowsPrincipal`/SIDs, Windows product name, `cmd.exe`/`where.exe`/`%ComSpec%`, mandatory file locking. |
| ~10 | **Hard-coded `TiaMcpServer.exe` / `TiaMcpServer.FakeWorker.exe`** in test locators (the FakeWorker one alone causes ~1,400 failures in the raw run). |
| 6 | **`pwsh` not installed** (`CoverageThresholdScriptTests`, tests of the repository's own `.ps1`). |
| 2 | **Line endings:** `Fixtures/AnalogInputSettings.udt` is a CRLF Portal export but is checked out LF on Linux. |

The bucket sizes come from a heuristic classification of failure messages; some tests in the
path bucket may have a second cause that only shows once paths are fixed. The builder
re-triages the remaining failures after steps 1 and 2 (§6) and records anything new in the PR.

The suite takes ~7 minutes on Linux, mostly because ~1,400 tests each start a FakeWorker
process inside the serial `RealWorkerProcessCollection`. That is expected and out of scope.

## 3. Goals, non-goals, anti-goals

**Goals**
- Linux: build + default test run green; only intentionally Windows-only tests skipped.
- Windows: identical pass set to today — no test newly skipped, no test removed.
- A required `ubuntu-latest` CI job (build with stubs + default tests).
- Docs say how to build and test on Linux.

**Non-goals**
- Running the server or worker on Linux, or supporting Linux users.
- Packaging tests (`Category=Packaging`) on Linux; they stay Windows-only in their workflow.
- Speeding up the suite.
- Moving code coverage collection off the Windows job.
- A cloud-environment setup script (environment configuration, not repository content; may be
  done separately after this lands).

**Anti-goals** (failure even if Linux turns green)
- Any change in how the shipped product handles a path on Windows.
- Making a test pass on Linux by weakening what it asserts on Windows.
- Blanket-skipping tests on Linux to get green; a skip is only for behaviour that *is* Windows.
- Linux tests passing against path behaviour that real Windows would not produce, without a
  check that catches the divergence.

## 4. Approaches considered

### 4.1 Windows paths (chosen: option 3, hybrid)

1. **Windows-path helper only.** Route engineering paths through a helper with Windows rules on
   every OS. Recovers the ~410 tests, but leaves registry/identity/cmd tests failing.
2. **Skip path-dependent tests on Linux.** Cheap, but drops the most valuable tests (binding,
   lifecycle, write pipeline) from every Linux run — defeats the purpose.
3. **Hybrid (chosen).** Option 1 for path logic, *plus* an explicit Windows-only marker for the
   ~30 tests whose subject is Windows itself. It fixes the path problem at its cause and makes
   the remaining Windows dependency explicit and reviewable.

### 4.2 Scripted PowerShell workers (chosen: port to C#)

- **Port to C# FakeWorker scenarios (chosen).** No extra dependency, same process-level
  behaviour (spawn, crash, hang, kill), faster start-up than PowerShell.
- Keep the scripts and run them with cross-platform `pwsh`. Rejected: adds a runtime dependency
  to the default suite, keeps logic in strings, and the named-handle scripts would still fail.

### 4.3 CI (chosen: required Linux job)

The Linux job runs alongside the existing Windows job; both are required.

## 5. Design

### 5.1 `WindowsPath` helper (Contracts)

A static class in `TiaMcpServer.Contracts` (netstandard2.0, so host, worker and tests share
it), e.g. `TiaMcpServer.Contracts.Paths.WindowsPath`. It is the only way product code
manipulates **engineering paths**: paths that come from the MCP caller, startup options or TIA
Portal and always denote Windows locations (`.ap21`/`.amc21`/`.als21` projects, `.al21`
libraries, archives, VCI workspaces and mirrored paths, export/import targets, TIA install
roots, bundle member names).

**Behaviour by OS**

- **On Windows: delegate to `System.IO.Path`** for every member, unchanged. This is what makes
  the anti-goal “no Windows behaviour change” hold by construction: production only ever runs
  on Windows (the worker is net48), so production keeps executing exactly the BCL calls it
  executes today.
- **Elsewhere: dual handling.**
  - A path whose first character is `/` is a *native* path (for example a test's
    `Path.GetTempPath()` directory) and goes to `System.IO.Path`. Lifecycle, VCI and block tests
    already pass real Linux temp directories through these validators and do real file I/O;
    they must keep working.
  - Every other path is handled with an **emulation of Windows rules**: drive-absolute
    (`C:\x`), UNC (`\\server\share\x`), drive-relative (`C:x`) and rooted-without-drive (`\x`)
    forms; `\` and `/` both separators; `.`/`..` collapsing and separator normalisation to `\`
    in `GetFullPath`; Windows invalid file-name and path characters; `Combine`, `GetFileName`,
    `GetFileNameWithoutExtension`, `GetDirectoryName`, `GetExtension`, `ChangeExtension`,
    `GetPathRoot`, `IsPathRooted`, `IsPathFullyQualified` with Windows results.
  - Platform detection uses `RuntimeInformation.IsOSPlatform(OSPlatform.Windows)` (available in
    netstandard2.0 and net48).

**Equality.** Paths compare with `StringComparison.OrdinalIgnoreCase` after canonicalisation, as
today; the helper may expose `Equals(a, b)` so call sites stop repeating the comparison.

**What “the risk” is, and how it is contained.** The emulation is new code that imitates
`System.IO.Path`. If it got a case wrong (trailing dots or spaces, `\\?\` device paths,
`..` above the root, mixed separators), a Linux run could pass where Windows would fail, or
fail where Windows would pass. Because Windows delegates to the BCL, a wrong emulation can never
change product behaviour; it can only make a *Linux test result* differ from the Windows one.
Two guards contain that:
1. **Parity tests**, run in the Windows CI job: a table of representative paths (all forms
   above plus edge cases) is evaluated through both the emulation (callable directly in tests
   regardless of OS, e.g. an internal `WindowsPath.Emulated` entry point) and the real
   `System.IO.Path`, asserting identical results. Any divergence turns Windows CI red.
2. **The full suite still runs on Windows**, so a test's Windows verdict remains authoritative.

Parity tests are themselves `WindowsTheory` (they need the real Windows BCL). So the emulation is
not untested on Linux, the same input table also carries **literal expected values** (captured
from Windows), asserted against the emulation on every OS; the Windows parity run keeps those
literals honest.

Emulation edge cases that real call sites never reach (for example `\\?\` device paths) may be
declared unsupported: the emulation returns the input unchanged, and a parity test documents the
limitation.

**Migration scope.** Engineering-path call sites only — about 25 of the 49 product files that
touch `System.IO.Path` today (for example `ProjectPathNormalization`, `ConfiguredProjectPath`,
`ProjectSessionBinding`, `LifecycleWriteDomain`/`LifecyclePayloadContract`,
`ProjectContextPayloadContract`, `ProjectBindingInspection*`, `VciPathPolicy`,
`VciMirroredPath`, `VciBreadcrumb`, `ArchiveDirectoryGuard`, `BlockBundleText`,
`BlockImportStager` name checks, `LibraryReader`/`LibraryWriter`, `LibraryVerificationPolicy`,
`ProjectLifecycleService*`, `TiaPortalSession`, `TiaPortalTargetSelector`,
`LocalSessionContextResolver`, `MultiuserInventoryService`, `AssemblyResolver`/
`TiaPortalInstallationLocator` root composition, `ProjectBindingCheck`).
**Local runtime paths stay on `System.IO.Path`:** temp/staging directories, audit directory,
worker locator, installer, executable resolver, process runner. A file that mixes both (for
example `BlockImportStager`: native staging root, Windows-rule member names) uses each where it
belongs.

**Keeping it that way.** The required Linux job is the guard: a new engineering-path call
through `System.IO.Path` fails Linux tests that use Windows-shaped inputs. No analyzer is added
now (builder may propose one if it falls out naturally).

### 5.2 Windows-only test marker

Test-only attributes `WindowsFactAttribute : FactAttribute` and
`WindowsTheoryAttribute : TheoryAttribute` (xunit 2.9) that set `Skip` with a fixed reason
(`"Windows-only: <subject>"`) when `!OperatingSystem.IsWindows()`. Skipped tests show up in
results as skipped, so they stay visible.

Rule for using it: **only when the behaviour under test is Windows itself** — registry,
`WindowsPrincipal`/SID mapping, Windows product-name derivation, `cmd.exe`/`where.exe`/`%ComSpec%`
resolution and execution, mandatory file-lock semantics. Expected users (~30 tests):
`OpennessGroupCheckTests` (SID parts), `ApplicationInfoServiceTests` (OS name),
`OpennessAssembliesCheckTests`/`TiaPortalInstallationCheckTests` (registry sources),
`NativeProcessRunnerTests`, `ExecutableResolverTests`, `InstallCommandTests`/`InstallCliParserTests`
(where they depend on Windows resolution), `TempAuditDirectoryTests`/`TemporaryDirectoryCleanupTests`
(locked files). Where an existing abstraction (`IRegistryService`, `IWindowsIdentityService`)
lets the test inject a fake instead, prefer making it platform-neutral over skipping; the
builder decides per test and lists every skip in the PR.

### 5.3 Tests of repository PowerShell scripts

`CoverageThresholdScriptTests` exercise `scripts/verify-coverage-threshold.ps1` and already call
`pwsh`. They stay as they are, with a `RequiresPwsh` variant of the marker that skips when `pwsh`
is not on `PATH` (*my call*: GitHub's `ubuntu-latest` image ships `pwsh`, so they run in Linux
CI; a bare cloud container skips them visibly). Packaging-category script tests are untouched.

### 5.4 Scripted workers → C# FakeWorker scenarios

Every test that writes an inline PowerShell worker (`ScriptedStatusTransport`,
`WorkerProtocolHandshakeTests`, `LifecycleIdentityContinuityTests`,
`PersistentWorkerTransportLifetimeTests`, `WriteSafetyLeaseConcurrencyTests`,
`NetworkObjectPaginationCoordinatorTests`, `HmiWritePlannerTests`, `VciWritePlannerTests`,
`VciGuardedWriteDomainTests`, `LibraryWritePlannerTests`, `LibraryGuardedWriteDomainTests`)
moves to a **named scripted scenario in `TiaMcpServer.FakeWorker`**, selected by command-line
argument (for example `--scripted <name> --root <dir>`), keeping the test's data files and its
directory-based contract (request log, response files, hello file). Logic that was PowerShell
becomes C#; shared bits (line loop, request log, file-backed responses, exit codes) go in one
small support class.

- The tests still start a real process through `PersistentWorkerTransport`, so crash, hang,
  timeout and kill behaviour remains covered exactly as now.
- **Named `EventWaitHandle` → file signals:** the worker creates `<root>/entered` and waits
  (short polling) for `<root>/release`; the test waits for `entered` and creates `release`.
- FakeWorker must not read these scenarios' settings from environment variables, so the classes
  need not join new serial collections; existing `RealWorkerProcessCollection` membership stays.
- `RealWorkerProcessCollection`'s comment about scripted `powershell.exe` workers is updated.

### 5.5 Executable names

`FakeWorkerLocator`, the built-host tests (`LocalSessionStartupProcessTests`) and any other test
that names a built apphost resolve `<name>.exe` on Windows and `<name>` elsewhere, through one
test helper.

### 5.6 Line endings

`.gitattributes` pins Portal-export fixtures to CRLF (`TiaMcpServer.Tests/Fixtures/*.udt`, and any
other fixture whose test asserts byte identity — the builder checks the fixture directory).

### 5.7 CI

New job in `.github/workflows/ci.yml` on `ubuntu-latest`: setup .NET 10, restore, build
`TiaMcpServer.slnx -m:1 /p:UseTiaPortalReferenceStubs=true`, test
`--filter "Category!=Packaging"`. No coverage upload. The reference-stub verification step stays
Windows-only. Mark it required in branch protection (owner action, outside the repo).

### 5.8 Documentation

- `CONTRIBUTING.md`: “the product is Windows-only; development and the default test suite also
  run on Linux/macOS” plus the two commands.
- `docs/development/building.md`: a Linux section (SDK install, stub build, test command, what is
  skipped and why).
- `AGENTS.md` “Build and test”: Linux runs the same commands; engineering paths go through
  `WindowsPath`; use `WindowsFact`/`WindowsTheory` only for Windows-subject tests.
- `docs/ARCHITECTURE.md`: one paragraph on the `WindowsPath` seam (production delegates to the
  BCL; emulation exists for off-Windows tests; parity tests guard it).
- `docs/IMPROVEMENT_LOG.md`: any test left skipped that could later be made platform-neutral.

## 6. Order of work

1. Executable names, `.gitattributes`, `WindowsFact`/`WindowsTheory`/`RequiresPwsh` and their
   application → Linux green except path and scripted-worker failures.
2. `WindowsPath` with parity tests; migrate engineering-path call sites.
3. Port scripted workers and the named-handle test to FakeWorker scenarios.
4. Linux CI job and documentation.

All on `feat/linux-test-support` as one PR, one commit per logical step (builder may split
into two PRs at step 2/3 if review size demands).

## 7. Acceptance

- Linux (`ubuntu-latest` and a bare container): build succeeds; default suite has **0 failures**;
  every skip carries a `Windows-only:` or `Requires pwsh:` reason; the PR lists them.
- Windows CI: same pass count as `main` plus the new parity tests; **0 newly skipped**.
- Parity tests cover every `WindowsPath` member over drive, UNC, drive-relative, rooted, relative,
  mixed-separator, `..`-above-root, trailing-dot/space and invalid-character inputs.
- No production file outside the migrated engineering-path call sites changes behaviour; a
  reviewer can confirm by checking that every Windows branch of `WindowsPath` is a direct BCL call.

## 8. Left to the builder

- Exact namespace/member list of `WindowsPath` and whether call sites use it via a thin
  extension or directly.
- How far the emulation goes on exotic forms, provided parity tests document every limitation.
- Per-test choice between faking an existing abstraction and `WindowsFact`.
- FakeWorker scripted-scenario argument shape and file names.
- Whether `TiaMcpServer.Tests` needs new `<Compile Include>` links for moved test support.
