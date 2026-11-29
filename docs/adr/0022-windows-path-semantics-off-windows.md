# ADR-0022: Engineering paths keep Windows semantics on every OS

**Status:** Accepted
**Decided:** 2026-11-29   **Recorded:** 2026-11-29
**Area:** process
**Current home:** [Engineering paths](../ARCHITECTURE.md#engineering-paths-windowspath) and [Build and test on Linux or macOS](../development/building.md#build-and-test-on-linux-or-macos)

## Context

The product runs only on Windows, but cloud agent sessions and contributors work on Linux. There
the default suite failed widely: product code handled engineering paths (`C:\Projects\A.ap21`,
UNC shares, Openness `FileInfo` values) with the host's `System.IO.Path`, so on Linux they were
relative, `\` was not a separator, and Windows-invalid file-name characters were allowed. Other
failures came from scripted `powershell.exe` workers, named wait handles and genuinely
Windows-only subjects (registry, SIDs, `cmd.exe`, mandatory file locks).

## Decision

Engineering paths go through `TiaMcpServer.Contracts.Paths.WindowsPath`; local runtime paths
(temp/staging, audit, worker locator, installer) keep `System.IO.Path`.

- On Windows every member calls `System.IO.Path`, so production behaviour is the BCL's. One
  exception: `IsPathFullyQualified` has no netstandard2.0 BCL member, so it uses the BCL rule as
  ported in `WindowsPathEmulation`.
- Off Windows a path starting with a single `/` is native and uses `System.IO.Path` (tests do
  real I/O under the temp directory), a relative engineering part joined to a native root has
  its `\` turned into `/`, and a plain relative path resolves against the native working
  directory (a `/x` path is native, not rooted-without-drive). Every other path uses
  `WindowsPathEmulation` (drive, UNC, drive-relative and rooted forms, `..` clamped at the root,
  trailing dots/spaces trimmed, the net10 Windows invalid-character sets). Drive-relative and rooted-without-drive paths throw off Windows.
- Openness `FileInfo`/`DirectoryInfo` locations are read with `WindowsPath.FullNameOf` (or
  `RequiredFullNameOf` where the location must exist, keeping the `NullReferenceException`), which
  is `FullName` on Windows.
- `WindowsPathParityTests` compare every emulated member with the real BCL on the Windows CI job;
  the same table carries literal expectations that run on every OS.
- Tests about Windows itself use `[WindowsFact]`/`[WindowsTheory]` (`Windows-only: <subject>`);
  scripted fake workers are C# FakeWorker scenarios (`--scripted <name> --root <dir>`) using file
  signals; the `build-and-test-linux` job (`.github/workflows/linux.yml`) keeps Linux green.

Rejected alternatives:
- Skipping path-dependent tests off Windows: drops binding, lifecycle and write-pipeline coverage
  from every Linux run.
- Emulation on Windows too: would change production behaviour for no benefit.
- Keeping PowerShell scripts under cross-platform `pwsh`: an extra runtime dependency, and named
  wait handles still fail.

## Consequences

- The default suite runs green on Linux; only Windows-subject tests and pwsh-dependent script
  tests skip, each with a reason.
- Code that adds an engineering-path call through `System.IO.Path` fails Linux tests that use
  Windows-shaped inputs; the Linux job is the guard (no analyzer).
- The emulation follows the net10 BCL. The worker runs net48 on Windows and keeps net48's own
  results (for example its larger invalid-path character set), because Windows calls the BCL.
- `\\?\` and `\\.\` device paths are outside the emulation and pass through unchanged.

## Evidence

- Spec, plan and Linux run records were working files of the pull request that introduced this
  decision on branch `feat/linux-test-support`; they are removed before merge.
