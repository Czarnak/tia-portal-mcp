# Linux Test Support Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Make `dotnet build` (stubs) and `dotnet test --filter "Category!=Packaging"` pass on Linux with only explicitly Windows-only tests skipped, without changing product behaviour on Windows, and guard it with a required Linux CI job.

**Architecture:** A `WindowsPath` helper in `TiaMcpServer.Contracts` becomes the only API for engineering paths: on Windows it calls `System.IO.Path`; elsewhere it emulates Windows rules for Windows-shaped paths and passes native `/…` paths to `System.IO.Path`. Tests about Windows itself get `[WindowsFact]`/`[WindowsTheory]`. Inline PowerShell fake workers become C# scenarios in `TiaMcpServer.FakeWorker`, started with `--scripted <name> --root <dir>`.

**Tech Stack:** C# (.NET 10 host/tests, netstandard2.0 Contracts, net48 worker), xunit 2.9.3, GitHub Actions.

**Spec:** `docs/superpowers/specs/2026-11-28-linux-test-support-design.md` (read it first; this plan argues from it).

## Global Constraints

- Product behaviour on Windows must not change. Every Windows branch of `WindowsPath` is a direct `System.IO.Path` call, except `IsPathFullyQualified` (netstandard2.0 has no BCL member; see Task 3).
- Local runtime paths (temp/staging directories, audit directory, worker locator, installer, executable resolver, process runner, VCI breadcrumb default location) stay on `System.IO.Path`.
- A skip is only for behaviour that *is* Windows. Skip reasons are exactly `Windows-only: <subject>` or `Requires pwsh: <subject>`.
- No assertion may be weakened to pass on Linux; Windows must keep the same pass set plus the new tests, with 0 newly skipped tests.
- Commit messages: short one-liners (user preference), ending with the session's attribution lines.
- Build: `dotnet build TiaMcpServer.slnx -m:1 /p:UseTiaPortalReferenceStubs=true`. Test: `dotnet test TiaMcpServer.Tests --no-build --filter "Category!=Packaging"`. On this container the SDK is at `$HOME/.dotnet` (`export PATH=$HOME/.dotnet:$PATH`); reinstall with `dotnet-install.sh --channel 10.0 --install-dir $HOME/.dotnet` if missing.
- Before pushing docs: `python3 -I scripts/verify-docs.py --archive-tag docs-archive-2026-10-30` must report 0 errors.
- Windows verification happens on the PR's Windows CI job. Opening the PR needs the user's explicit go-ahead; ask when Task 10 is done.

## Review Focus

1. **Linux temp paths through engineering validators** (`/tmp/…/A.ap21`, VCI roots under `/tmp`): must keep native semantics, or lifecycle/VCI tests that do real file I/O break. Pinned in Task 3 (`NativeUnixPath_UsesHostRules`).
2. **Prefix/containment checks that append a separator** (`LifecyclePayloadContract`, `ArchiveDirectoryGuard`, `VciPathPolicy`, `BlockImportStager`): a `\` appended to a native `/tmp/x` root makes every child "outside". Pinned in Task 3 (`SeparatorFor_MatchesPathKind`) and exercised by the existing containment tests in Tasks 4–6.
3. **Relative or drive-relative Windows paths on Linux** (`Projects\A.ap21`, `C:A.ap21`): Windows resolves them against the working directory, the emulation cannot. Expected: emulated `GetFullPath` throws `ArgumentException`, which validating callers already treat as invalid. Pinned in Task 3 (`Emulated_GetFullPath_RejectsPathsNeedingWorkingDirectory`).
4. **net48 vs net10 differences** (`GetInvalidPathChars`, `GetFullPath` throwing on `"<>|`): the worker runs net48 in production. Delegation on Windows keeps each runtime's behaviour; the emulation targets the net10 result, and the parity test runs on net10. Noted in the ADR (Task 10), no extra test.
5. **Scripted worker crash/hang semantics after porting** (exit codes 2/3/7, blocking until release, killing on timeout): ported scenarios must keep exit codes and blocking exactly, or transport-lifetime tests pass for the wrong reason. Pinned by keeping each original test unchanged except for how the worker is started (Tasks 7–9).

---

### Task 1: Executable names and fixture line endings

**Files:**
- Create: `TiaMcpServer.Tests/TestSupport/ExecutableName.cs`
- Modify: `TiaMcpServer.Tests/TestSupport/FakeWorkerLocator.cs`, `TiaMcpServer.Tests/Multiuser/LocalSessionStartupProcessTests.cs:122-160` (every `"TiaMcpServer.exe"` / `"TiaMcpServer.OpennessWorker.exe"` literal), `.gitattributes`
- Test: `TiaMcpServer.Tests/TestSupport/ExecutableNameTests.cs`

**Interfaces:**
- Produces: `internal static class ExecutableName { public static string For(string baseName); }` — returns `baseName + ".exe"` on Windows, `baseName` elsewhere. Used by Tasks 7–9 through `FakeWorkerLocator.Locate()`.

- [ ] **Step 1: Write the failing test**

```csharp
[Fact]
public void For_AppendsExeOnlyOnWindows()
    => Assert.Equal(OperatingSystem.IsWindows() ? "TiaMcpServer.exe" : "TiaMcpServer", ExecutableName.For("TiaMcpServer"));
```

- [ ] **Step 2: Run it** — `dotnet test TiaMcpServer.Tests --filter "FullyQualifiedName~ExecutableNameTests"` → compile error (type missing).
- [ ] **Step 3: Implement `ExecutableName.For`; use it in `FakeWorkerLocator` (exception message names the resolved file) and `LocalSessionStartupProcessTests`.** The net48 worker copied by the built-host test is not started off Windows (those tests assert exit before worker start); keep its `.exe` name for the copy but resolve the host through `ExecutableName`.
- [ ] **Step 4: Add `.gitattributes` lines** under a comment "Portal-export fixtures are byte-compared; keep their CRLF endings":

```
/TiaMcpServer.Tests/Fixtures/*.udt text eol=crlf
/TiaMcpServer.Tests/Fixtures/*.db text eol=crlf
```

Then `git rm --cached -r TiaMcpServer.Tests/Fixtures && git checkout -- TiaMcpServer.Tests/Fixtures` (re-checkout with new attributes) and confirm `file TiaMcpServer.Tests/Fixtures/AnalogInputSettings.udt` reports CRLF. Check the other fixture files' byte-identity tests (`grep -rn "byte" TiaMcpServer.Tests/Block/SourceTextEncodingTests.cs`) and pin any further fixture they read.
- [ ] **Step 5: Build the solution, run** `--filter "FullyQualifiedName~ExecutableNameTests|FullyQualifiedName~SourceTextEncodingTests|FullyQualifiedName~LocalSessionStartupProcessTests"` → ExecutableName and SourceTextEncoding pass; LocalSessionStartupProcess failures, if any, are path-only (fixed in Task 5).
- [ ] **Step 6: Run the full default suite** → failures ≈ 589 minus those fixed (no `FakeWorker.exe not found` remaining).
- [ ] **Step 7: Commit** — `test: resolve built executables and fixtures on Linux`

### Task 2: Platform skip markers

**Files:**
- Create: `TiaMcpServer.Tests/TestSupport/PlatformFacts.cs` (all four attributes), `TiaMcpServer.Tests/TestSupport/PlatformFactsTests.cs`
- Modify (attribute swaps only, no assertion changes): `Diagnostics/ApplicationInfoServiceTests.cs` (3 `OsName_*`), `Diagnostics/OpennessGroupCheckTests.cs` (2 `FirstMappedSid_*`), `Cli/NativeProcessRunnerTests.cs` (7), `Cli/ExecutableResolverTests.cs` (3), `TestSupport/TempAuditDirectoryTests.cs` (2), `Diagnostics/TemporaryDirectoryCleanupTests.cs` (1), `Diagnostics/CoverageThresholdScriptTests.cs` (4, `RequiresPwsh*`). (`RealWorkerProcessCollection` comment changes in Task 9.)
- Decide per test, then mark or fix: registry-sourced tests in `Diagnostics/OpennessAssembliesCheckTests.cs` (3) and `Diagnostics/TiaPortalInstallationCheckTests.cs` (3). If the test already injects a fake registry and fails only because product code checks `OperatingSystem.IsWindows()` before asking it, mark `[WindowsFact("registry")]`; do not change product code to bypass the guard.

**Interfaces:**
- Produces (namespace `TiaMcpServer.Tests.TestSupport`):
  - `WindowsFactAttribute(string subject) : FactAttribute` and `WindowsTheoryAttribute(string subject) : TheoryAttribute` — set `Skip = $"Windows-only: {subject}"` when `!OperatingSystem.IsWindows()`.
  - `RequiresPwshFactAttribute(string subject)` / `RequiresPwshTheoryAttribute(string subject)` — set `Skip = $"Requires pwsh: {subject}"` when no `pwsh` (or `pwsh.exe` on Windows) file exists in any `PATH` directory.
  - `internal static class PlatformFacts { public static bool PwshAvailable { get; } }` (computed once).
  - Task 3 uses `WindowsTheory` for parity tests.

- [ ] **Step 1: Write failing tests**

```csharp
[Fact] public void WindowsFact_SkipsOnlyOffWindows()
    => Assert.Equal(OperatingSystem.IsWindows() ? null : "Windows-only: registry", new WindowsFactAttribute("registry").Skip);
[Fact] public void RequiresPwsh_SkipsOnlyWithoutPwsh()
    => Assert.Equal(PlatformFacts.PwshAvailable ? null : "Requires pwsh: coverage script", new RequiresPwshFactAttribute("coverage script").Skip);
```

- [ ] **Step 2: Run** `--filter "FullyQualifiedName~PlatformFactsTests"` → compile error.
- [ ] **Step 3: Implement `PlatformFacts.cs`.**
- [ ] **Step 4: Run** → PASS.
- [ ] **Step 5: Swap attributes in the listed tests** with subjects: `"Windows product name"`, `"SID translation"`, `"cmd.exe and %ComSpec%"`, `"where.exe resolution"`, `"mandatory file locks"`, `"registry"`, and `RequiresPwsh…("coverage threshold script")`. Theories become `WindowsTheory`. Leave `AssemblyResolverTests`, `InstallCliParserTests`, `InstallCommandTests` alone (path problems; Tasks 5–6).
- [ ] **Step 6: Run those classes** → each listed test is Skipped on Linux with its reason; nothing else in those classes newly skipped.
- [ ] **Step 7: Commit** — `test: add Windows-only and pwsh skip markers`

### Task 3: `WindowsPath` helper with emulation and parity tests

**Files:**
- Create: `TiaMcpServer.Contracts/Paths/WindowsPath.cs`, `TiaMcpServer.Contracts/Paths/WindowsPathEmulation.cs`
- Create tests: `TiaMcpServer.Tests/Contracts/WindowsPathCases.cs` (shared table), `TiaMcpServer.Tests/Contracts/WindowsPathEmulationTests.cs`, `TiaMcpServer.Tests/Contracts/WindowsPathParityTests.cs`

**Interfaces:**
- Produces `public static class WindowsPath` (namespace `TiaMcpServer.Contracts.Paths`), mirroring `System.IO.Path` names and nullability:
  - `bool IsPathFullyQualified(string path)`, `bool IsPathRooted(string? path)`, `string GetFullPath(string path)`, `string? GetPathRoot(string? path)`, `string? GetDirectoryName(string? path)`, `string? GetFileName(string? path)`, `string? GetFileNameWithoutExtension(string? path)`, `string? GetExtension(string? path)`, `string Combine(string path1, string path2)`, `char[] GetInvalidFileNameChars()`, `char[] GetInvalidPathChars()`
  - `char SeparatorFor(string path)` — `'\\'` on Windows and for emulated paths, `'/'` for native Unix paths.
  - `string TrimEndingSeparators(string path)` — trims trailing `\` and `/`.
  - `bool PathsEqual(string left, string right)` — `GetFullPath` both, `TrimEndingSeparators`, `OrdinalIgnoreCase`.
  - `public static bool IsNativeUnixPath(string? path)` — `!IsWindows && path starts with '/' && !path.StartsWith("//")`.
- Produces `public static class WindowsPathEmulation` with the same member names (pure string logic, OS-independent), used by `WindowsPath` off Windows for non-native paths and called directly by tests. It is public because Contracts has no `InternalsVisibleTo` and adding one would touch a product `.csproj` (packaging tests); its XML summary says "Windows path rules for off-Windows tests; product code uses `WindowsPath`".
- Dispatch for every member: Windows → `System.IO.Path`; native Unix path → `System.IO.Path`; otherwise → `WindowsPathEmulation`. Exception: on Windows `IsPathFullyQualified` uses `WindowsPathEmulation.IsPathFullyQualified` (netstandard2.0 lacks the BCL member); port its logic from the BCL rule "two leading separators, or drive letter + colon + separator". `Combine(a, b)` dispatches on `a` (and `b` if it is rooted).
- `GetInvalid*Chars` emulation returns the net10 Windows sets: file name = `"`, `<`, `>`, `|`, `\0`, chars 1–31, `:`, `*`, `?`, `\`, `/`; path = `|`, `\0`, chars 1–31.

- [ ] **Step 1: Write the shared case table and emulation tests** (run on every OS against `WindowsPathEmulation`):

```csharp
public static TheoryData<string, string> FullPaths => new()
{
    { @"C:\Projects\A.ap21", @"C:\Projects\A.ap21" },
    { @"C:/Projects/Sub/../A.ap21", @"C:\Projects\A.ap21" },
    { @"C:\Projects\.\A.ap21", @"C:\Projects\A.ap21" },
    { @"C:\Projects\\A.ap21", @"C:\Projects\A.ap21" },
    { @"C:\..\A.ap21", @"C:\A.ap21" },
    { @"\\server\share\dir\..\A.ap21", @"\\server\share\A.ap21" },
    { @"\\server\share\..\A.ap21", @"\\server\share\A.ap21" },
    { @"C:\Projects\", @"C:\Projects\" },
    { @"c:\x", @"c:\x" },
};
// FullyQualified: C:\x T, C:/x T, \\s\sh\x T, //s/sh/x T, C:x F, \x F, x\y F, "" F
// Rooted: C:\x T, C:x T, C: T, \x T, x F, null F
// PathRoot: C:\Projects\A.ap21 → C:\ ; \\server\share\dir → \\server\share ; C:x → C: ; \x → \ ; x\y → "" ; null → null
// DirectoryName: C:\Projects\A.ap21 → C:\Projects ; C:/Projects/A.ap21 → C:\Projects ; C:\A.ap21 → C:\ ; C:\ → null ; \\server\share\A.ap21 → \\server\share
// FileName: C:\Projects\A.ap21 → A.ap21 ; C:/Projects/A.ap21 → A.ap21 ; C:A.ap21 → A.ap21 ; C:\Projects\ → ""
// Extension: C:\x\A.AP21 → .AP21 ; C:\Pro.jects\A → "" ; C:\x\A. → ""
// FileNameWithoutExtension: C:\x\A.ap21 → A
// Combine: (C:\Projects, A.ap21) and (C:\Projects\, A.ap21) → C:\Projects\A.ap21 ; (C:\Projects, D:\B.ap21) → D:\B.ap21 ;
//          (C:\Program Files\Siemens\Automation\Portal V21, PublicAPI\V21\net48) → C:\Program Files\Siemens\Automation\Portal V21\PublicAPI\V21\net48
```

Write each commented row as `TheoryData` the same way. Add the following tests:
- `Emulated_GetFullPath_RejectsPathsNeedingWorkingDirectory`: `Projects\A.ap21`, `C:A.ap21` and `\A.ap21` throw `ArgumentException`.
- `Emulated_InvalidChars_MatchWindowsSets`: asserts the two sets above.
- `NativeUnixPath_UsesHostRules`, `[Fact]` with an early return on Windows: `WindowsPath.IsPathFullyQualified("/tmp/x/A.ap21")` is true, `GetFullPath("/tmp/x/../A.ap21") == "/tmp/A.ap21"`, `GetFileName("/tmp/x/A.ap21") == "A.ap21"`.
- `SeparatorFor_MatchesPathKind`: `'\\'` for `C:\x`; for `/tmp/x`, `'/'` off Windows and `'\\'` on Windows.

- [ ] **Step 2: Write parity tests** (`[WindowsTheory("BCL parity")]`): for every input in the table plus these Windows-only extras: `C:\Projects\A.ap21.`, `C:\Projects\A.ap21 `, `C:\dir.\A.ap21`, `\\?\C:\x`, `C:\x/y\z`. For each one, assert that `WindowsPathEmulation.<Member>(input)` equals `System.IO.Path.<Member>(input)`. When the BCL throws, assert that the emulation throws the same exception type. When the emulation declares an input unsupported (`\\?\` device paths: it returns the input unchanged), the test asserts that documented behaviour instead and says so in a comment.
- [ ] **Step 3: Run** `--filter "FullyQualifiedName~WindowsPath"` → compile error.
- [ ] **Step 4: Implement `WindowsPathEmulation` and `WindowsPath`.** `GetFullPath` emulation: normalise `/` to `\`; split root (drive `X:\` or UNC `\\server\share`); collapse empty and `.` segments; pop on `..` but never above root; trim trailing `.` and ` ` from the final segment; keep a trailing separator if the input had one.
- [ ] **Step 5: Run** → emulation tests pass on Linux; parity tests skipped (`Windows-only: BCL parity`).
- [ ] **Step 6: Commit** — `feat: add WindowsPath helper with Windows path emulation`

### Task 4: Migrate Contracts engineering-path call sites

**Files (Modify):** `TiaMcpServer.Contracts/Project/ProjectPathNormalization.cs:31`, `Project/ArchiveDirectoryGuard.cs:30-49`, `Project/ProjectRebindStateInfo.cs:52,70`, `Vci/VciPathPolicy.cs` (all `Path.*`), `Vci/VciMirroredPath.cs:20-21,78`, `Block/BlockBundleText.cs:170-177`. Leave `Vci/VciBreadcrumb.cs` on `System.IO.Path` (local runtime path).

**Interfaces:** Consumes `WindowsPath` (Task 3). Replacement rules, applied mechanically:
- Replace `Path.X(` with `WindowsPath.X(` when `X` is one of the Task 3 members.
- Replace `x.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)` and `TrimEnd('\\','/')` with `WindowsPath.TrimEndingSeparators(x)`.
- Replace a `+ Path.DirectorySeparatorChar` appended to a root with `+ WindowsPath.SeparatorFor(root)`.
- Replace a hand-written "full path both, trim, OrdinalIgnoreCase" comparison with `WindowsPath.PathsEqual`.
- `BlockBundleText`'s separator scan already lists `/` and `\`; keep the literal list and drop the `Path.*SeparatorChar` duplicates.

- [ ] **Step 1: Run the affected test classes to record the current Linux failures** — `--filter "FullyQualifiedName~VciPathPolicyTests|FullyQualifiedName~VciMirroredPathTests|FullyQualifiedName~ArchiveDirectoryGuardTests|FullyQualifiedName~BlockImportBundleParserTests|FullyQualifiedName~ProjectRebindStateInfoTests|FullyQualifiedName~VciPlannerTests|FullyQualifiedName~VciWriterTests"` → failures present (the "red" state).
- [ ] **Step 2: Apply the replacements.**
- [ ] **Step 3: Rerun the same filter** → all pass, or each remaining failure is traced to a host/worker call site that Task 5 or 6 owns (note it in the commit body).
- [ ] **Step 4: Run the full default suite** → no previously passing test now fails (compare against the Task 1 run).
- [ ] **Step 5: Commit** — `refactor: route Contracts engineering paths through WindowsPath`

### Task 5: Migrate host engineering-path call sites

**Files (Modify):** `TiaMcpServer/Cli/ConfiguredProjectPath.cs`, `Worker/ProjectSessionBinding.cs:466,498`, `ProjectLifecycle/LifecycleWriteDomain.cs:73-406` (including `GetInvalidFileNameChars` at 406), `ProjectLifecycle/LifecyclePayloadContract.cs:71-73`, `Worker/ProjectContextPayloadContract.cs`, `Tools/ProjectBindingInspectionCatalog.cs:39-40`, `Tools/ProjectBindingInspectionPayloadContract.cs:47`, `Library/LibraryVerificationPolicy.cs:76`, `Worker/ProjectRebindStatePayloadContract.cs:19`, `Diagnostics/Checks/ProjectBindingCheck.cs:60-85`, `Worker/OpennessWorkerClient.Lifecycle.cs:163,180`, `Worker/TiaPortalInstallationLocator.cs` and `Diagnostics/Checks/OpennessAssembliesCheck.cs` (only `Combine(root, PublicApiSuffix)`/`Combine(apiPath, assembly)` on TIA install roots). `LifecycleWriteDomain.ValidDirectory` keeps its real `Directory.Exists` check.

**Interfaces:** Consumes `WindowsPath`; replacement rules from Task 4.

- [ ] **Step 1: Run the red filter** — `--filter "FullyQualifiedName~StartupProjectPathTests|FullyQualifiedName~ProjectSessionBindingTests|FullyQualifiedName~BindProjectToolProtocolTests|FullyQualifiedName~LocalSession|FullyQualifiedName~ProjectBindingInspection|FullyQualifiedName~ProjectBindingCheckTests|FullyQualifiedName~LibraryVerificationPolicyTests|FullyQualifiedName~ProjectLifecyclePreviewSafetyTests|FullyQualifiedName~OpennessWorkerClientIntegrationTests|FullyQualifiedName~TiaPortalInstallationCheckTests|FullyQualifiedName~OpennessAssembliesCheckTests|FullyQualifiedName~InstallCliParserTests|FullyQualifiedName~InstallCommandTests|FullyQualifiedName~ProjectTreeBrowseRequestTests|FullyQualifiedName~Hardware"` → record the failures.
- [ ] **Step 2: Apply the replacements.**
- [ ] **Step 3: Rerun the filter.** Every non-skipped test passes, except failures caused by worker-linked code (Task 6) or the PowerShell workers (Tasks 7–9). For `InstallCliParserTests`/`InstallCommandTests`, if the remaining failure lies in the installer's own path validation, also apply the replacement there: an installer `--tia-project` value is an engineering path.
- [ ] **Step 4: Run the full suite** → no previously passing test now fails.
- [ ] **Step 5: Commit** — `refactor: route host engineering paths through WindowsPath`

### Task 6: Migrate worker engineering-path call sites

**Files (Modify):** `TiaMcpServer.OpennessWorker/Openness/Project/TiaPortalSession.cs:412-422`, `Project/ProjectLifecycleService.cs:206,250`, `Project/ProjectLifecycleService.Validation.cs:16,34`, `Project/TiaPortalTargetSelector.cs:48`, `Project/LocalSessionContextResolver.cs:24-25`, `Multiuser/MultiuserInventoryService.cs:71-72`, `Library/LibraryReader.cs:177,190`, `Library/LibraryWriter.cs:114`, `Vci/VciPlanner.cs:30,39`, `Block/BlockImportStager.cs:26-74` (staging root stays native: use `WindowsPath` only where a bundle *document name* is validated or combined; `SeparatorFor(canonicalRoot)` for the containment check), `Block/BlockImportRouting.cs:44`, `Block/BlockImporter.cs:37`, `Infrastructure/AssemblyResolver.cs:31` (install-root composition only). Leave the remaining temp-directory `Combine` calls on `System.IO.Path`: `BlockExporter*`, `ExternalSourceScope`, `PlcType*`, `LibraryTypeWriter`, `BlockMutationService`, `BlockImportCoordinator` staging.

**Interfaces:** Consumes `WindowsPath`; the worker already references Contracts. Replacement rules from Task 4.

- [ ] **Step 1: Run the red filter** — `--filter "FullyQualifiedName~TiaPortalTargetSelectorTests|FullyQualifiedName~BindOpenProjectIntegrationTests|FullyQualifiedName~FakeWorker|FullyQualifiedName~Library|FullyQualifiedName~BlockImportStagerTests|FullyQualifiedName~AssemblyResolverTests|FullyQualifiedName~Multiuser|FullyQualifiedName~ProjectTreeWorkerPayloadContractTests"` → record the failures.
- [ ] **Step 2: Apply the replacements.**
- [ ] **Step 3: Rebuild the solution** (FakeWorker links worker files) **and rerun the filter** → only failures owned by Tasks 7–9 remain.
- [ ] **Step 4: Run the full suite.** Expected remaining failures: the PowerShell-worker and named-handle classes, plus residuals for Task 10. Write the list to `docs/superpowers/evidence/2026-11-28-linux-test-support/after-task-6.md` (class, test, first message line).
- [ ] **Step 5: Commit** — `refactor: route worker engineering paths through WindowsPath`

### Task 7: FakeWorker scripted mode; port status-sequence workers

**Files:**
- Create: `TiaMcpServer.FakeWorker/Scripted/ScriptedWorkerHost.cs` (argument parsing, dispatch, line loop, request log, exit codes), `TiaMcpServer.FakeWorker/Scripted/StatusScenarios.cs`, `TiaMcpServer.Tests/TestSupport/ScriptedWorker.cs`
- Modify: `TiaMcpServer.FakeWorker/Program.cs` (first statement: `if (ScriptedWorkerHost.TryRun(args) is int code) return code;` — adapt to the top-level-statement style), `TiaMcpServer.Tests/TestSupport/ScriptedStatusTransport.cs`, `Worker/WorkerProtocolHandshakeTests.cs`, `Worker/LifecycleIdentityContinuityTests.cs`, `Safety/WriteSafetyLeaseConcurrencyTests.cs`

**Interfaces:**
- Produces `internal static class ScriptedWorkerHost { public static int? TryRun(string[] args); }`. It returns null unless `args` contain `--scripted <name>`; with it, `--root <dir>` is required. It reads no environment variables. An unknown name exits with code 64 and writes the name to stderr.
- Produces the test helper `internal static class ScriptedWorker { public static PersistentWorkerTransport CreateTransport(string scenario, string root, TimeSpan timeout, ILogger? logger = null); }`, which passes `FakeWorkerLocator.Locate()` and `--scripted {scenario} --root "{root}"`.
- Scenario names and root-file contracts (replacing the former base64 command-line arguments):
  - `status-sequence`: `responses.json` (a JSON array of envelopes). `hello` is answered with the current `WorkerProtocol.Version` and capabilities, as the old script did. Each request method is appended to `requests.log`.
  - `legacy-hello`: `hello-response` (raw line) and `log`.
  - `lifecycle-identity`: `response` (raw envelope line).
  - `write-safety-lease`: port its script's parameters to files of the same names.
- Port each script line for line: same reply selection, same logged content, same exit codes.

- [ ] **Step 1: Switch the four test sites** from `powershell.exe` and their script to writing root files plus `ScriptedWorker.CreateTransport`. Delete the inline script strings. Assertions stay unchanged.
- [ ] **Step 2: Run** `--filter "FullyQualifiedName~OpennessWorkerClientIntegrationTests|FullyQualifiedName~OpennessWorkerClientWarningTests|FullyQualifiedName~WorkerProtocolHandshakeTests|FullyQualifiedName~LifecycleIdentityContinuityTests|FullyQualifiedName~WriteSafetyLeaseConcurrencyTests"` → FAIL (scenario unknown, exit 64).
- [ ] **Step 3: Implement `ScriptedWorkerHost` and `StatusScenarios`.**
- [ ] **Step 4: Rebuild the solution and rerun** → PASS.
- [ ] **Step 5: Commit** — `test: port status scripted workers to FakeWorker`

### Task 8: Port file-dispatching planner workers

**Files:**
- Create: `TiaMcpServer.FakeWorker/Scripted/PlannerScenarios.cs`
- Modify: `Hmi/HmiWritePlannerTests.cs`, `Vci/VciWritePlannerTests.cs`, `Vci/VciGuardedWriteDomainTests.cs`, `Library/LibraryWritePlannerTests.cs`, `Library/LibraryGuardedWriteDomainTests.cs`, `Worker/PersistentWorkerTransportLifetimeTests.cs`

**Interfaces:** Consumes `ScriptedWorkerHost` and `ScriptedWorker.CreateTransport` (Task 7). Scenario names: `hmi-planner`, `vci-planner`, `vci-domain`, `library-planner`, `library-domain`, `transport-lifetime`. The root files keep the names the scripts already use (`hello`, `envelope`, `payloads`, `plan`, `plan-<operationId>`, `recorded-plan-<operationId>`, `status`, `response`, `type-result`, `missing-type`, `requests`). The HMI envelope edits (setting `payload`, adding `failureCategory` and `error`) use `System.Text.Json.Nodes` and keep the scripts' key order and lookup fallbacks.

- [ ] **Step 1: Switch the six test sites** to `ScriptedWorker.CreateTransport` and delete the scripts.
- [ ] **Step 2: Run** `--filter "FullyQualifiedName~HmiWritePlannerTests|FullyQualifiedName~VciWritePlannerTests|FullyQualifiedName~VciGuardedWriteDomainTests|FullyQualifiedName~LibraryWritePlannerTests|FullyQualifiedName~LibraryGuardedWriteDomainTests|FullyQualifiedName~PersistentWorkerTransportLifetimeTests"` → FAIL (exit 64).
- [ ] **Step 3: Implement `PlannerScenarios`.**
- [ ] **Step 4: Rebuild and rerun** → PASS.
- [ ] **Step 5: Commit** — `test: port planner scripted workers to FakeWorker`

### Task 9: Port the pagination worker; replace named wait handles

**Files:**
- Create: `TiaMcpServer.FakeWorker/Scripted/PaginationScenario.cs`
- Modify: `Network/NetworkObjectPaginationCoordinatorTests.cs:340-430`, `TestSupport/RealWorkerProcessCollection.cs` (summary: "scripted FakeWorker workers" instead of "scripted powershell.exe worker")

**Interfaces:** Scenario `network-pagination`, with root files `responses.json`, `requests.jsonl`, `errors.log` and the optional `block`. File signals replace the named handles: the worker creates `<root>/entered`, then polls every 10 ms until `<root>/release` exists. The test-side gate replaces `EventWaitHandle` with `WaitForEntered(TimeSpan)` (polls for `entered`) and `Release()` (creates `release`). Exit codes stay: 2 for an exhausted response list, 3 for `error: "crash"`, 7 for an unhandled exception (logged to `errors.log`). `error: "timeout"` waits for `release`.

- [ ] **Step 1: Switch the test** to the scenario and the file gate; delete the script and the `EventWaitHandle` fields.
- [ ] **Step 2: Run** `--filter "FullyQualifiedName~NetworkObjectPaginationCoordinatorTests"` → FAIL (exit 64).
- [ ] **Step 3: Implement `PaginationScenario`.**
- [ ] **Step 4: Rebuild and rerun** → PASS, with no test slower than 5 s.
- [ ] **Step 5: Confirm that no test source still starts Windows PowerShell:** `grep -rn "WindowsPowerShell\|powershell.exe" TiaMcpServer.Tests --include=*.cs` → no matches (repository `.ps1` script tests use `pwsh` and stay).
- [ ] **Step 6: Commit** — `test: port pagination scripted worker with file signals`

### Task 10: Residual triage, Linux CI job and documentation

**Files:**
- Modify: `.github/workflows/ci.yml` (new job), `CONTRIBUTING.md:9`, `docs/development/building.md` (new section "Build and test on Linux or macOS" before "Run Locally"), `AGENTS.md` ("Build and test" and "Key conventions"), `docs/ARCHITECTURE.md` (a `WindowsPath` paragraph in the section covering Contracts or the worker seam), `docs/IMPROVEMENT_LOG.md` (open follow-ups), `docs/adr/README.md`
- Create: `docs/adr/0022-windows-path-semantics-off-windows.md` (from `docs/adr/TEMPLATE.md`), `docs/superpowers/evidence/2026-11-28-linux-test-support/final-linux-run.md`

- [ ] **Step 1: Run the full default suite on Linux.** Fix each remaining failure by the spec's rule: an engineering path gets `WindowsPath` (same replacement rules); a test whose subject is Windows gets `[WindowsFact]`/`[WindowsTheory]`; anything else gets a real fix. One commit per cause (for example `fix: canonicalise library path with WindowsPath`).
- [ ] **Step 2: Rerun** → 0 failures. Record totals and every skipped test with its reason in `final-linux-run.md`.
- [ ] **Step 3: Add the CI job** `build-and-test-linux` (`runs-on: ubuntu-latest`). Steps: checkout `actions/checkout@v7`, `actions/setup-dotnet@v6` with `10.0.x`, `dotnet restore TiaMcpServer.slnx -m:1`, `dotnet build TiaMcpServer.slnx -m:1 --no-restore --configuration Release /p:UseTiaPortalReferenceStubs=true`, `dotnet test TiaMcpServer.Tests/TiaMcpServer.Tests.csproj --no-build --configuration Release --filter "Category!=Packaging"`. No coverage, no stub verification.
- [ ] **Step 4: Write the docs.**
  - `CONTRIBUTING.md`: "The product is Windows-only; building and the default test suite also run on Linux and macOS (see building guide)."
  - The building guide: SDK install, the build and test commands, and that `Windows-only:`/`Requires pwsh:` skips are expected.
  - `AGENTS.md`: engineering paths use `WindowsPath`, never `System.IO.Path`; local runtime paths keep `System.IO.Path`; `WindowsFact`/`WindowsTheory` only for Windows-subject tests; Linux runs the same build and test commands.
  - `ARCHITECTURE.md`: production delegates to the BCL, the emulation exists for off-Windows tests, and parity tests guard it.
  - ADR 0022 records: the decision, the `IsPathFullyQualified` netstandard2.0 exception, the net48/net10 difference (Review Focus 4), and the alternatives from spec §4.1.
  - `IMPROVEMENT_LOG.md`: skipped tests that could become platform-neutral.
  - Add ADR 0022 to `docs/adr/README.md`.
- [ ] **Step 5: Run** `python3 -I scripts/verify-docs.py --archive-tag docs-archive-2026-10-30` → 0 errors.
- [ ] **Step 6: Commit** — `ci: add Linux build and test job` (workflow) and `docs: document Linux development and WindowsPath` (docs), then push.
- [ ] **Step 7: Ask the user** whether to open the PR. Once the Windows job runs, confirm the Windows test count equals `main`'s plus the new tests, with 0 newly skipped. Parity failures are fixed in the emulation, never by changing the test's expected BCL value.
- [ ] **Step 8: Before merge only, when the user says it is ready:** delete `docs/superpowers/specs/…`, `plans/…` and `evidence/2026-11-28-linux-test-support/`, and commit `docs: prune working files`.
