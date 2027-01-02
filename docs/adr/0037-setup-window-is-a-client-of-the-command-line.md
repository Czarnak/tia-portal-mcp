# ADR-0037: The setup window is a client of the command line

**Status:** Accepted
**Decided:** 2027-01-02 **Recorded:** 2027-01-02
**Area:** process
**Current home:** [Setup window](../ARCHITECTURE.md#setup-window), [installation guide](../guides/installation.md#the-setup-window)

## Context

Many users have never opened a terminal, and `doctor` and `install` are commands. They need a window
that checks the computer and connects an AI app. The knowledge behind both commands changes with
every AI app, and the host that owns it runs on .NET 10.

## Decision

- `TiaMcpSetup.exe` is a separate program that starts `TiaMcpServer.exe` from its own folder and reads
  its `--json` answers. It knows no configuration file, no client command and no TIA Portal path.
- A missing answer is added to the host as a command first. `clients` exists for this reason.
- The window targets .NET Framework 4.8 with Windows Forms and no packages. The Openness worker needs
  that framework anyway, so the window is one small file.
- It never asks for administrator rights itself. Adding the account to the Openness group starts a
  command of Windows with those rights, because the program's folder can be changed without them.
- A window inside the host was rejected: the host's stdout belongs to MCP, and a Windows-only target
  would end its build and tests on Linux.
- Sharing the host's classes was rejected, because the window would then carry the .NET 10 runtime a
  second time.
- WPF was rejected. Standard controls are enough for one window, and Mono can show a Windows Forms
  window on Linux during development, but not a WPF window.

## Consequences

- The window and the command line cannot behave differently, and each new AI app is added once.
- The JSON members that the window reads are a contract. `TiaMcpServer.Tests/Setup` feeds it the
  answers of the real commands.
- The NuGet tool package does not contain the window.

## Evidence

- `scripts/verify-setup-window.ps1`, run by the `setup-window.yml` workflow.
