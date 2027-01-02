# Installation

How to install the TIA Portal MCP server, verify it, and register it with an MCP client.
For a condensed quick start, see the [README](../../README.md).

## Requirements

- Windows
- Siemens TIA Portal V21 or V21.1 installed; [verified live on V21.1](../superpowers/acceptance/reports/2026-12-23-tia-portal-v21-1-live-qualification.md) except Multiuser
- TIA Portal Openness installed and enabled
- Current Windows user is a member of the `Siemens TIA Openness` user group
- Only for `dotnet tool install`: stable .NET 10 SDK (`10.0.400` or newer in the .NET 10 feature bands).
  The installer and the release zip already contain .NET 10
- .NET Framework 4.8 Runtime for the Openness worker

Source builds additionally need:

- Stable .NET SDK 10.0.400 or newer in the .NET 10 feature bands. The repo's `global.json`
  requires 10.0.400, rolls forward through stable .NET 10 feature bands, and excludes prerelease SDKs.
- .NET Framework 4.8 Developer Pack or targeting pack

By default, source builds use the first of these folders that contains `Siemens.Engineering.Base.dll`:

```text
C:\Program Files\Siemens\Automation\Portal V21\PublicAPI\V21\net48
C:\Program Files\Siemens\Automation\Portal V21.1\PublicAPI\V21\net48
```

Local developer builds prefer real assemblies from `TiaPortalV21Dir`. You can override that path with the `TiaPortalV21Dir` MSBuild property or environment variable. It must point to the `PublicAPI\V21\net48` folder of a V21 or V21.1 installation, with `Siemens.Engineering.Base.dll`, `Siemens.Engineering.Step7.dll` and `Siemens.Engineering.WinCCUnified.dll`. The build fails when the assembly version is not `21.0.0.0`, for example with `PublicAPI\V21.1\net48`. `TiaPortalLocation` has no effect on builds.

The repo contains source-owned, generated compile-time reference stubs in `ref/`, declared under `reference-stubs/`, so CI can build and package the MCP server without installing TIA Portal. They preserve the `21.0.0.0` assembly identity using a public-only key and are never runtime substitutes. See [building from source](../development/building.md#generated-openness-references) for default verification and explicit artifact regeneration. Stub and installed-reference builds are compile evidence; live TIA behavior requires separate acceptance. Those stubs are fallback-only when a local TIA install is not found. To force stub references for CI/package builds:

```powershell
dotnet build TiaMcpServer.slnx -m:1 /p:UseTiaPortalReferenceStubs=true
```

To force local TIA references (on V21.1, use the `Portal V21.1` folder shown above):

```powershell
dotnet build TiaMcpServer.slnx -m:1 /p:UseTiaPortalReferenceStubs=false /p:TiaPortalV21Dir="C:\Program Files\Siemens\Automation\Portal V21\PublicAPI\V21\net48"
```

During build, the worker prints the selected reference directory:

```text
TIA Openness compile references: C:\Program Files\Siemens\Automation\Portal V21\PublicAPI\V21\net48 (UseTiaPortalReferenceStubs=false)
```

Local sessions support exact observed `.amc21` or `.amc21_1` adoption, already-open startup
assertions and basic status; writable `open_project` accepts an exact existing `.als21` or
`.als21_1` file. Local content, compile, save, close/discard/commit and server mutation remain
deferred. The [Multiuser reference](../SupportedOperations/MULTIUSER_OPERATIONS_SUMMARY.md) records
scoped live acceptance: offline read-write actual opening required Siemens dialog dismissal in both
tested fixtures; noninteractive/full-offline support is not established by that run.
Local sessions have not been tested on V21.1, and the `.amc21_1` extension is inferred.

## TIA Portal discovery

The server uses Openness API version `21.0.0.0`. TIA Portal V21 and V21.1 both contain it in
`PublicAPI\V21\net48`. The `PublicAPI\V21.1` folder of a V21.1 installation holds version `21.1.0.0`,
which the server does not use.

The server checks these locations in order:

1. The `TiaPortalV21Dir` environment variable. Its value is the `PublicAPI\V21\net48` folder itself.
2. The `TiaPortalLocation` environment variable. Its value is the installation root of either version,
   for example `C:\Program Files\Siemens\Automation\Portal V21.1`.
3. TIA Portal V21: its registry entries, then `C:\Program Files\Siemens\Automation\Portal V21`.
4. TIA Portal V21.1: its registry entry, then `C:\Program Files\Siemens\Automation\Portal V21.1`.

The first folder that contains both `Siemens.Engineering.Base.dll` and `Siemens.Engineering.Step7.dll`
is used. A location without them is skipped, also when a variable names it. If both versions are
installed and no variable is set, the server uses V21.

The server sees only the TIA Portal processes of the installation it uses. To work with the other
installation, set `TiaPortalLocation` to its root, for example in the MCP client configuration:

```json
{
  "mcpServers": {
    "tia-portal": {
      "command": "tia-mcp",
      "env": {
        "TiaPortalLocation": "C:\\Program Files\\Siemens\\Automation\\Portal V21.1"
      }
    }
  }
}
```

`TiaPortalV21Dir` has priority, so clear it when you use `TiaPortalLocation`. Restart the MCP server
after a change. `tia-mcp doctor` reports the selected installation and names a second complete one. Its
`Openness assemblies` check names the folder that the worker uses. Doctor reads the variables of its
own terminal, not the `env` block of an MCP client.

The accepted project, session, library and archive files of both versions are listed in
[TIA Portal versions and file extensions](../SupportedOperations/README.md#tia-portal-versions-and-file-extensions).

## Install

There are three ways to get the program. All contain the same server.

### With the installer

This way needs no .NET SDK, no terminal and no administrator rights. It is the only one with an
**Update** button.

1. Download [`TiaPortalMcp-win-Setup.exe`](https://github.com/Czarnak/tia-portal-mcp/releases/latest/download/TiaPortalMcp-win-Setup.exe)
   of the [latest release](https://github.com/Czarnak/tia-portal-mcp/releases/latest).
2. Open the file. The program is not signed yet, so Windows may show **Windows protected your PC**.
   Select **More info** and then **Run anyway**. If Windows does not offer that, a rule of your company
   or Smart App Control blocks programs without a signature.
3. After a few seconds the [setup window](#the-setup-window) opens.

The program is installed for your Windows account only. You find the setup window again in the Start
menu as **TIA Portal MCP**.

#### Update

The setup window looks for a new version when it opens. Close your AI apps, and then select **Update**.
The button is disabled while an AI app uses the server, because an update ends the server. The
connections to your AI apps stay. TIA Portal may ask again whether to allow the access.

On a computer without internet access, close the AI apps and open the installer of the new version
there.

#### Uninstall

Close your AI apps. In Windows, open **Settings > Apps > Installed apps** and uninstall **TIA Portal
MCP**. This also disconnects the AI apps that use this copy. The log of the changes in your projects
stays in `%LOCALAPPDATA%\TiaMcpServer\audit`.

### From the release zip

This way needs no .NET SDK either, and it changes nothing in Windows.

1. Download `tia-mcp-windows-x64.zip` from the
   [latest release](https://github.com/Czarnak/tia-portal-mcp/releases/latest).
2. Right-click the downloaded file, choose **Properties**, select **Unblock** if it is shown, and
   choose **OK**. The program is not signed yet, so Windows marks the download as unknown.
3. Right-click the file again and choose **Extract All**. Extract it to a folder that can stay
   there, for example `C:\Tools\tia-mcp`. Keep all files together.
4. Open that folder and double-click `TiaMcpSetup`. The [setup window](#the-setup-window) opens.

The AI app starts the program from this folder. If you move the folder, open the setup window there
and select **Connect** again. To update, close the AI apps and replace the content of the folder with
the new release.

### As a .NET tool

```powershell
dotnet tool install -g TiaMcpServer
```

### The setup window

The installer and the release zip contain this window. It does in three steps what the rest of this
guide does with commands:

1. **Your computer** shows whether TIA Portal with Openness was found, whether all program files are
   there, and whether your account is in the `Siemens TIA Openness` group. **Add me** adds your
   account to that group. Only this button needs administrator rights. Sign out of Windows and sign in
   again afterwards.
2. **Connect to** lists the AI apps. Tick the ones you use.
3. **What may the AI do?** sets the [access mode](#access-modes): `read-only`, `read-write` or `full`.

Select **Connect**, and then restart the AI app as the window tells you. The first time the AI app
uses TIA Portal, TIA Portal asks whether to allow the access; choose **Yes to all**.

Open the window again to change the access mode, to connect another app or to disconnect one.
**Connect** gives the chosen access mode to every ticked app.

**Copy report** copies a report for a GitHub issue. It contains only versions, the result of each check,
the status of each AI app and how the last action ended, for example with an [exit code](#exit-codes).
Messages stay in the window, because they can contain file paths and the names of projects.

The window also finds connections that were made without it, for example with the .NET tool or by
hand. The list then says `connected through the .NET tool` or `connected to another copy`. **Connect**
changes the ticked ones to this copy of the program.

### With commands

Everything that the window does also works in a terminal. Open the folder of the program in File
Explorer, type `powershell` in the address bar and press Enter. The installer puts the program into
`%LOCALAPPDATA%\TiaPortalMcp\current`.

```powershell
.\TiaMcpServer.exe doctor
.\TiaMcpServer.exe install claude-desktop
```

The rest of this guide writes `tia-mcp`. Without the .NET tool, type `.\TiaMcpServer.exe` in that
folder instead.

### Start the server yourself

AI apps start the server on their own, so this is only needed for tests:

```powershell
tia-mcp
```

To bind an MCP server process to a specific project, pass `--project` or set `TIA_MCP_PROJECT_PATH`:

```powershell
tia-mcp --project C:\Projects\Line.ap21
$env:TIA_MCP_PROJECT_PATH = 'C:\Projects\Line.ap21'
tia-mcp
# Synthetic example: assert the engineering path of an already-open local session
tia-mcp --project 'C:\Disposable\A\Engineering\A.amc21'
```

The server refuses to start (exit code 1) when the `--project` or `TIA_MCP_PROJECT_PATH` value is not
an absolute `.ap21`, `.ap21_1`, `.amc21` or `.amc21_1` path.

`--project` starts as a configured-but-unverified assertion. Before any guarded write preview, the
host performs a read-only status check and accepts the binding only when the worker reports a complete,
matching identity: worker process, TIA Portal PID, project generation, and canonical project path.
`bind_project` explicitly adopts an already-open project; `open_project` opens one, and
`create_project` creates one. Only open/create can open a project. Ordinary unbound reads do
not silently bind the session, and no request implicitly opens a project.

The worker never chooses the first running Portal or first open project. It selects an exact project
path when one was supplied, or a sole candidate when there is genuinely only one. Multiple possible
Portals/projects fail with `target_ambiguous` before Attach or mutation. A later path, PID, worker, or
project-generation mismatch fails with `binding_conflict` and invalidates the binding; call
`bind_project` with `forceRebind=true` for an already-open project, or start a new MCP session. `get_project_status`
is read-only, takes no arguments and is non-binding: do not use it to switch projects. Content tools are gated on the verified binding and may also read Portal-scope global libraries of the bound Portal; with no verified binding (a configured `--project` is grounded by status first) they fail closed with `binding_conflict`; call `bind_project` first. Use `bind_project` for adopting or
switching to an already-open project; use `open_project` only for opening one.

Call `bind_project` without a path to adopt the sole open project or receive the candidate list;
with multiple open projects, supply an advertised absolute `.ap21`/`.ap21_1` path or typed-owner
`.amc21`/`.amc21_1` path and optional exact `portalProcessId`. An `.als21`/`.als21_1` file is an
explicit writable opening input only;
an inventory directory is neither an opener nor a binding selector. A different configured,
verified, or last-bound path requires `forceRebind:true`. Reattachment may show TIA's Openness
access dialog, which a human must answer. Worker ownership is not carried across a detach; after
reattachment the project is treated as UI-owned. Binding itself never opens, creates, saves or closes.

### Version flag

Run `tia-mcp --version` (or `tia-mcp -v`) to print the host version and exit without starting the MCP server.

### Doctor command

Run `tia-mcp doctor` to validate the runtime environment before using the MCP server. It checks the operating system, .NET runtimes, TIA Portal installation, Openness assemblies, user group membership, worker executable, host/worker version compatibility, running TIA Portal processes, and project-binding configuration.

Doctor is non-invasive: it does not start the MCP host, attach to TIA Portal, open a project, or inspect project content. For an explicit binding it verifies that the value is an absolute path to an existing `.ap21`, `.ap21_1`, `.amc21` or `.amc21_1` file. Process detection uses the Windows process list, so with multiple TIA Portal processes Doctor cannot prove which process has that file open; it reports that uncertainty instead of passing silently.

```powershell
tia-mcp doctor
tia-mcp doctor --json
tia-mcp doctor --verbose
tia-mcp doctor --project C:\Projects\Line.ap21
```

Options:

- `--json` - emit a single JSON document to stdout.
- `--verbose` - include diagnostic evidence for each check.
- `--project` - validate the exact absolute path of an existing project or multiuser engineering file without opening or attaching to TIA Portal.

Doctor reports the resolved access mode and its source: `Access mode: READ-ONLY (default)`
in text, or adjacent `accessMode` and `accessModeSource` members in JSON. Source values are
`default`, `option`, and `environment`, with the same precedence as server startup.

Project-selection diagnostics are access-mode aware:

- no project binding is a Warning in every mode, with remediation naming `bind_project`;
- an invalid or relative path, an unsupported extension, or a missing file is a failure;
- multiple TIA Portal processes are a warning when an explicit binding is configured, because Doctor cannot verify the live match without attaching;
- multiple TIA Portal processes with no binding are a Warning in every mode; select the intended open project with `bind_project`.

Even an existing local project path remains a Doctor warning because Doctor deliberately does not
Attach and cannot prove which Portal has it open. Before using project tools, open the exact project
in the intended TIA Portal process. Runtime identity checks remain the authority for accepting or
rejecting a request.

Doctor's file-binding diagnostic accepts the same extensions as `--project`, including `.amc21` and
`.amc21_1`. It checks only that the file exists; it does not attach to prove a local owner. Inspect the runtime `bind_project`/status result for local-session identity.

Exit codes: `0` (no blocking failures), `1` (one or more checks failed), `2` (invalid arguments).

### Register with an MCP client

`tia-mcp install <client>` registers the server with one AI app (MCP client). Run it once for each
app you use:

| App                       | Command                          | What it changes                                    |
| ------------------------- | -------------------------------- | -------------------------------------------------- |
| Claude Desktop            | `tia-mcp install claude-desktop` | `claude_desktop_config.json`                       |
| GitHub Copilot in VS Code | `tia-mcp install copilot`        | `%USERPROFILE%\.copilot\mcp-config.json`           |
| Antigravity               | `tia-mcp install antigravity`    | `%USERPROFILE%\.gemini\config\mcp_config.json`     |
| Codex                     | `tia-mcp install codex`          | Runs `codex mcp add`                               |
| Claude Code               | `tia-mcp install claude-code`    | Runs `claude mcp add` for the current user         |
| OpenCode                  | `tia-mcp install opencode`       | Runs `opencode mcp add`                            |
| MiMoCode                  | `tia-mcp install mimocode`       | `%USERPROFILE%\.config\mimocode\mimocode.json`     |

Aliases: `github-copilot` (GitHub Copilot), `claude` (Claude Code), `mimo` (MiMoCode).

Restart the app afterwards, so that it reads its configuration again.

The app is told to start the copy of the program that ran `install`. Use `--server-path` to register
another copy.

Options:

- `--name <name>` - server registration name (default: `tia-portal`).
- `--access-mode <mode>` - access mode: `read-only`, `read-write`, or `full` (default: `read-only`).
- `--tia-project <path>` - bind to a specific TIA Portal project; must be an absolute `.ap21`, `.ap21_1`, `.amc21` or `.amc21_1` path.
- `--server-path <path>` - explicit path to the server program.
- `--dry-run` - show what would be done without doing it.
- `--json` - emit JSON output.

Examples:

```powershell
# Register with Codex using read-write mode
tia-mcp install codex --access-mode read-write

# Register with Claude Desktop bound to a specific project
tia-mcp install claude-desktop --tia-project C:\Projects\Line.ap21

# Preview the change without making it
tia-mcp install copilot --dry-run

# JSON output for automation
tia-mcp install codex --json
```

#### Running install again

Run `install` again to change the access mode or the project. It updates the entry with the same name:

- Claude Desktop, GitHub Copilot, Antigravity and MiMoCode: the command and its arguments are replaced. Other
  settings of the entry, such as `env`, stay.
- Codex, Claude Code and OpenCode: their own command replaces the whole entry. Add an `env` block
  that you set by hand again.

#### Apps that are registered through a file

Claude Desktop, GitHub Copilot, Antigravity and MiMoCode have no command that `install` could use, so
it edits their JSON configuration file. It changes only its own entry. The previous file stays
next to the new one, with the date, the time and `.bak` at the end of its name. It can contain the
access tokens of your other servers, like the original.

A file that is not valid JSON, for example because it contains comments, is not changed (exit code 9).

- **Claude Desktop:** the folder depends on the version and on how the app was installed.
  `install` writes to each of these that exists: `%APPDATA%\Claude`,
  `%LOCALAPPDATA%\Packages\Claude_pzs8sxrjxfjjc\LocalCache\Roaming\Claude` and
  `%LOCALAPPDATA%\Claude-Data\claude_pzs8sxrjxfjjc`. Close Claude Desktop first: it can overwrite the
  file while it runs.
- **GitHub Copilot in VS Code:** `COPILOT_HOME` replaces `%USERPROFILE%\.copilot` when it is set.
  Copilot in the terminal reads the same file.
- **Antigravity:** if the file of older versions exists,
  `%USERPROFILE%\.gemini\antigravity\mcp_config.json`, it is updated too.
- **MiMoCode:** start it once, so that its folder exists. If it has several files there, `install`
  changes the one that wins: `mimocode.jsonc`, then `mimocode.json`, then `config.json`. MiMoCode
  accepts comments in them, but `install` would delete them, so it leaves such a file unchanged (exit
  code 9). `MIMOCODE_HOME` and `XDG_CONFIG_HOME` are followed when they are set.

#### Apps that are registered through their own command

The command of the app (`codex`, `claude` or `opencode`) must work in a terminal. Otherwise
`install` ends with exit code 4. Codex is an exception: if its command is missing, `install` also looks
for the copy that the Codex desktop app keeps in `%LOCALAPPDATA%\OpenAI\Codex\bin`. The desktop app
and the command share their configuration.

#### List the registrations

`tia-mcp clients` lists the apps, and whether the server is registered with each one and in which
access mode. It reads the configuration files of the apps, and changes nothing. `--json` adds the
name of the entry and the registered program:

```powershell
tia-mcp clients
```

An entry counts when it is named `tia-portal`, or when it starts `tia-mcp` or `TiaMcpServer` under
another name. Entries that a project brings along, such as `.mcp.json` of Claude Code, and the servers
in VS Code's own `mcp.json` are not read.

#### Remove the registration

`tia-mcp uninstall <client>` removes the entry again. It takes `--name`, `--dry-run` and `--json`, and
does not delete the program itself:

```powershell
tia-mcp uninstall claude-desktop
```

OpenCode and MiMoCode have no command that removes a server, so `uninstall` removes the entry from
their configuration files. A file with comments stays unchanged (exit code 9); delete the entry by
hand there.

#### Exit codes

`install` and `uninstall` use the same exit codes: `0` (success), `1` (general failure), `2` (invalid
arguments), `3` (unsupported client), `4` (client not found), `5` (server program not found), `6`
(command of the client failed), `7` (verification failed), `9` (configuration file not changed).

### Access modes

The server supports three access modes, enforced at discovery, host dispatch, and worker dispatch:

- **read-only** (server startup default) - nine tools: eight observation tools plus `bind_project`; no compile, edits, or
  lifecycle.
- **read-write** - twenty-one tools: the read-only surface plus
  `compile_check`, `network_write`, `plc_write`, `hmi_write`, `vci_write`, `library_write`, and all six lifecycle tools. Every actual project lifecycle
  call requires one confirmation form; the four data write tools never prompt, and `library_write` prompts only for a call
  that contains a global-library lifecycle operation.
- **full** - the same twenty-one tools and operations; lifecycle runs without server elicitation.
  Unknown operations remain denied.

**Migration:** read-write clients can save, close, and use all lifecycle tools with confirmation.
Select `--access-mode full` for lifecycle without server elicitation. PLC run/stop
(`start_plc`/`stop_plc`) and the generic batch tools (`preview_write_batch`, `apply_write_batch`)
were removed; PLC writes use `plc_write`.
The install command still defaults
to read-only. To preview registration without changing client configuration:

```powershell
tia-mcp install codex --access-mode full --dry-run
```

`--project` configures an assertion; content tools take no `projectPath` and never open or switch projects in
any mode. Bind an already-open project explicitly with `bind_project` before writable operations.

Enable read-only mode:

```powershell
tia-mcp --access-mode read-only
tia-mcp --read-only
$env:TIA_MCP_ACCESS_MODE = 'read-only'
tia-mcp
```

Configuration precedence: CLI argument > environment variable > default (read-only).

**Breaking change:** manual configurations that omit the mode now expose only the read-only
tools. Add `--access-mode read-write` or `--access-mode full`, or set `TIA_MCP_ACCESS_MODE`
to the corresponding value, to enable edits, compilation and lifecycle. Installed configurations
already include an explicit mode and keep their existing permissions.

Startup stderr reports the source, for example `TIA MCP access mode: READ-ONLY (default)`.
The suffix is `(option)` for any access-mode CLI form and `(environment)` for the environment
variable. Only the default case also prints a hint explaining how to enable edits.

The mode is resolved once at startup and cannot be changed during the process lifetime. There is no MCP tool that changes the access mode at runtime.

In read-only mode, the server exposes exactly nine MCP tools:

- `bind_project` — adopt or switch to an already-open project without project mutation.
- `get_project_status` — read active project metadata without opening or switching projects.
- `browse_project_tree` — browse a canonical paged v3 snapshot using `startSelector`, `depth`, and `pageSize`; continue with `cursor`.
- `plc_read` — run PLC block, type and tag-table reads in a batch.
- `read_cross_references` — read the cross-references of one project-tree target.
- `network_read` — run dedicated network reads in a batch.
- `hmi_read` — run read-only WinCC Unified HMI reads in a batch.
- `vci_read` — inspect standalone VCI workspaces, mappings and supported formats.
- `library_read` — read global libraries of the bound Portal and the bound project's own library.

The following operations are **not available** in read-only mode:

- `compile_check` (invokes the Siemens compilation API)
- All project lifecycle operations (`open_project`, `create_project`, `save_project`, `save_project_as`, `archive_project`, `close_project`)
- All data mutations (`plc_write`, `network_write`, `hmi_write`, `vci_write` and `library_write`)

In read-only mode, the server operates only on an already-open project. It never opens, creates, saves or closes a project. Explicit `bind_project` can switch the selected session; ordinary reads cannot. Content tools are gated on the verified binding and may also read Portal-scope global libraries of the bound Portal; they fail closed with `binding_conflict` when unbound. Project-tree cursors reject binding changes with `cursor_binding_mismatch`, even after switching back to the original path.

Read-only mode is a security boundary enforced at three layers:

1. Project mutation, engineering, and lifecycle tools are not registered in MCP discovery; session selection remains available.
2. The host-side `OperationAccessPolicy` rejects prohibited operations before the worker process is started.
3. The worker-side `WorkerOperationAuthorization` independently rejects prohibited operations even if a raw worker request bypasses the host.

MCP client configuration example:

```json
{
  "mcpServers": {
    "tia-portal-read-only": {
      "command": "tia-mcp",
      "args": ["--access-mode", "read-only"]
    }
  }
}
```

The `tia-mcp doctor` command reports the active access mode.

### User confirmation by access mode

The removed startup switch fails with this exact migration message:

```text
--confirm-with-user was removed. Confirmation follows the access mode: read-write asks for every lifecycle call; use --access-mode full to run lifecycle tools without prompts.
```

Every actual lifecycle call in read-write requires one form elicitation `accept` with boolean
`confirm:true`, including calls with no guards or only info guards. Missing capability, decline,
cancel, timeout, or transport failure denies with `access_denied`. Full uses policy confirmation
without server elicitation. Block guards stop a call in every mode, and `dryRun:true` never elicits.
Lifecycle accepts `dryRun` with its operation inputs; the former agent confirmation array is removed.
After accepted elicitation the server resolves fresh state under the same binding lease before
dispatch. Audit v2 records confirmation by `client`, `policy`, or `none`; outcomes distinguish
explicit `declined` from `unconfirmed` client acceptance. Acknowledge guard satisfaction is `client`,
`policy`, or null. `client` records only the protocol response and does not prove that a person saw
the form. `plc_write` and `network_write` use guarded writes without server
elicitation: preview with `dryRun:true`; omitted `dryRun` executes. No tool uses safety tokens.

An elicitation client's accepted response does not prove that a person saw a dialog. Keep
destructive tools out of client auto-approve lists to require client permission prompts on every
call. See the [lifecycle reference](../SupportedOperations/PROJECT_OPERATIONS_SUMMARY.md#lifecycle-operations)
for dry-run examples, lifecycle/local-source guards, and the staged major-release input/output migration.

The package includes the `openness-worker` folder and required non-Siemens dependencies. It intentionally excludes `Siemens.Engineering*.dll`; those are loaded from the local TIA Portal installation at runtime.
