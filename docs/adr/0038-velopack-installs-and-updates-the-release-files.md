# ADR-0038: Velopack installs and updates the release files

**Status:** Accepted
**Decided:** 2026-12-31 to 2027-01-02 **Recorded:** 2027-01-02
**Area:** process
**Current home:** [Installer](../ARCHITECTURE.md#installer), [installation guide](../guides/installation.md#with-the-installer)

## Context

Releases are frequent, and users without a terminal would have to extract a zip for each one. An
updater replaces program files, but the server in them may be in the middle of a change in TIA Portal.
The AI apps hold the path of the server, so that path has to survive an update.

## Decision

- Velopack installs the files of the release zip for one user, without administrator rights. It puts
  the current version into a folder with a fixed name, so the connections stay valid.
- `TiaMcpSetup.exe` is Velopack's main program. The server never calls Velopack: its stdout belongs to
  MCP, and no update starts from it.
- An update starts only when the user selects **Update**. Velopack would otherwise install a downloaded
  update at the next start. It also ends every program in the folder, so the window first locks the
  files of the server (`ServerLock`) and refuses while the server runs.
- The package is named `TiaPortalMcp`, never `TiaMcpServer`. Velopack deletes the folder of that name
  below `%LOCALAPPDATA%`, and `TiaMcpServer` there holds the audit log.
- The uninstaller disconnects the AI apps that start this copy, and no others.
- The release zip stays. A copy from it has no updates, and its window does not load Velopack.
- Inno Setup was rejected, because users would run the installer again for each update.
- A Claude Desktop bundle (`.mcpb`) was rejected, because it serves only that app.

## Consequences

- This narrows [ADR-0037](0037-setup-window-is-a-client-of-the-command-line.md): the window has one
  package, used by one class (`InstalledProgram`). Starting it without its other files still has to work.
- The package name cannot change after the first release, because Velopack finds the installed program
  by it.
- The files have no signature. An update is trusted because it comes from the releases of this
  repository, so whoever can publish a release there can change the program of every user.
- A version with a suffix has to be published as a pre-release. The window offers every other release
  to everybody.

## Evidence

- `scripts/verify-installer.ps1`, run by the `setup-window.yml` workflow.
