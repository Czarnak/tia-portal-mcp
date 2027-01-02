# Changelog

## Unreleased

- `tia-mcp install` supports Claude Desktop, GitHub Copilot in VS Code and Antigravity. These apps
  have no command to register a server, so `install` edits their configuration file: it changes only
  its own entry, keeps the previous file as a backup, and refuses a file that is not valid JSON (new
  exit code 9).
- Fix `install` from the release zip. It ended with "tia-mcp executable not found", or registered an
  older .NET tool; it now registers the copy that is running.
- Fix a second `install claude-code`, which failed because the name already existed. It now replaces
  the entry.
- Add `tia-mcp uninstall <client>`, which removes the registration from every supported client.
- Add a setup window for users without a terminal: `TiaMcpSetup.exe` in the release zip. It checks the
  computer, connects every supported client, sets the access mode, and copies a report for a GitHub
  issue.
- **Copy report** in the setup window copies only versions and results. In 4.9.0 the report also
  contained messages, which can name file paths and projects. These messages now stay in the window.
- Add an installer, `TiaPortalMcp-win-Setup.exe`, which needs neither administrator rights nor .NET. The
  setup window of an installed copy looks for new versions and has an **Update** button, which is
  disabled while an AI app uses the server. The uninstaller in the Windows settings also disconnects
  the AI apps. A release whose version has a suffix, such as `-beta.1`, is now a pre-release on GitHub.
- Add `tia-mcp clients`, which lists the supported clients and how the server is registered with them.
  It reads their configuration files, and also finds entries with another name.
- `install mimocode` registers the server without asking questions in the terminal, and supports
  `--json`. Exit code 8 is no longer used.
- A build from source is named after the latest release, for example `4.8.0-local.12.g1a2b3c4d`. The
  setup window, `doctor` and `--version` showed `1.0.0` there. Releases already had the right version.
- `install codex` also finds the command that the Codex desktop app brings along.
- Fix `install codex` and `install claude-code` for a Windows user name with a space, such as
  `C:\Users\Jan Kowalski`, and for a server folder with `&`. Windows cut the command there.

- Read and write multilingual PLC tag and user-constant comments (#307). Set `includeComments:true`
  on `list_tag_tables` or pass `comment` entries on create and update. Preview shows each language's
  old and proposed text. Empty text clears one translation and omitted languages stay unchanged.

- Support TIA Portal V21.1 (#290). `doctor` and the worker find a V21.1 installation without
  configuration, and a leftover `Portal V21` folder no longer hides it. V21 is used when both are
  installed; `TiaPortalLocation` selects the other. V21.1 project, local-session, library and
  archive files are accepted, and a compressed archive gets the suffix of its source file's version.
- Read and write PLC data types and address type groups with `/` in their names (#291). Use
  `PLC_1/Types/A%2FB` for the type `A/B`. Keep the actual name in source and XML. Spell a literal
  `%2F` or `%25` in a `typePath` segment as `%252F` or `%2525`.
- Fix `plc_write` reporting a successful XML import as `postcondition_failed`, and stopping the call,
  for blocks whose document package Portal refuses to export, such as GRAPH blocks. The read-back
  after the import now also accepts the SimaticML export.
- Fix SCL and UDT source checks missing a declaration that follows an apostrophe or comment marker
  in a quoted name, or an apostrophe in a `(/* */)` multilingual comment. `plc_write` could accept
  a source that declares more objects than the one addressed.
- Add opt-in change state to `browse_project_tree` (#305). With `includeChangeState: true`, PLC
  block nodes carry `ModifiedDate`, `IsConsistent` and `IsKnowHowProtected` in `details`; PLC data
  type nodes, which had no details, carry the same fields plus `InterfaceModifiedDate`. Dates are
  ISO 8601, in UTC when Openness declares the kind. An unreadable value omits only its key and does
  not skip the node. `result.query` now always includes `includeChangeState`, so the project-tree
  contract rises to `3.1`. The option defaults to off, and `plc_write` previews never read these
  fields.
- Stop `read_hardware_config` with `includeIoDetails` from adding one or two messages per
  interface and port (#293). A negative start address or length of a `Diagnosis` address is
  reported as null without a message, and so is a dynamic `Context` attribute that Portal reports
  as not supported for the address. Negative values on other I/O types are still reported.
- Add `create_type_group` and `delete_type_group` to `plc_write` for user folders under PLC data
  types. They take `typePath` and mirror `create_block_group` / `delete_block_group`, including the
  preview's `removes.types`/`removes.groups` and the `plc_deletes_group_contents` guard.
- Report the server's own fixed refusals of a block or type import document instead of "Block
  import did not complete.": bundle-format errors (for example text before the first `--- FILE:`
  line), a bundle without a Simatic ML document, and a changed companion `.s7dcl`/`.s7res`
  document. The companion refusal no longer names the document and tells the caller to submit
  the `.xml` document alone, which is how a block exported from another project is imported.
- Fix write and lifecycle tools missing from Claude Code in `read-write` and `full` mode since
  4.6.0 (#288). Their input schemas no longer use a top-level `oneOf`, which the Anthropic API
  rejects; the server still refuses `previewId` combined with direct arguments.
- Raise the PLC write contract to `3.1`. A successful `update_tag` can report `tagState`
  differences for values Portal changed, including unrequested changes to external-access flags.
- Report which properties had already changed when an `update_tag` fails partway. The failed item
  now has a `tagState` check whose `applied` rows list them; nothing is rolled back.
- Add `list_opcua_server_interfaces` to `plc_read`: exports each PLC's SIMATIC and user-configured
  OPC UA server interface(s) as NodeSet XML under a fresh, GUID-named subfolder it creates under a
  required, validated `exportDirectory`; it never deletes or overwrites a file that already exists.
  This is the only way to inspect the SIMATIC interface's current node set through this server — it
  has no project-tree node and is not surfaced by `browse_project_tree` or any other `plc_read`
  operation. Read/export-only; PLC reads remain contract `1.0`.
- All mutation tools can apply an exact preview through a short-lived `previewId` while repeating
  current execution checks. Library writes use contract `2.1`.
- All mutation tools now separate descriptive preview from nonprompting apply while retaining lifecycle confirmation and required execution checks. Project lifecycle writes use contract `2.0`.
- VCI apply now resolves each item's current workspace and leaves without collecting descriptive
  preview inventories. VCI write uses contract `3.0` and refuses the affected `SimaticSD` export
  when the owning CPU's Safety runtime-group OB identity matches.
- HMI apply now resolves and verifies current targets without collecting descriptive preview
  inventories. HMI write uses contract `3.0`.
- Network apply now executes from current targets without collecting descriptive configuration and
  deletion plans. Network write uses contract `3.0` and retains the single-snapshot preview.
- Network write admission, like HMI, reserves only the actual-apply response shape before binding.
  An apply is no longer refused because its preview would not fit; an oversized `dryRun` is refused
  after binding, before the hardware snapshot read.
- Reduce escaping in canonical tool-result JSON for XML/SCL punctuation and ordinary BMP text.
  Decoded values and public contract versions are unchanged; more values can fit the existing
  character budgets. Audit response hashes change with the exact delivered JSON spelling;
  PLC export content hashes are unchanged. SDK/client transport may escape structured data again.
- Add `patch_block_logic` to `plc_write` for unique text replacements in existing block XML or
  eligible external source. Patches retain the whole-export hash precondition, guarded import,
  content diff, verification and full attempted-input audit. Types remain full-document writes.
- Share compilation for calls containing two or more source-format block updates or patches:
  compile committed imports once per PLC selector after the mutation loop, with informational
  `compilationMode` and `sharedCompilations` results. Thanks to doerk77 for the contribution in #238.
- Raise the PLC write contract from `2.0` to `2.1`, including patches and shared compilation
  response members; PLC reads remain `1.0`.
