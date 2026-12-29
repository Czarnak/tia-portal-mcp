# TIA Portal PLC Operations

## Supported read operations

| Entry point             | Operation                      | Inputs                                                               | Behavior                                                                                                                                                                           |
| ----------------------- | ------------------------------ | -------------------------------------------------------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `browse_project_tree`   | `browse_project_tree`          | Optional `depth`, `startSelector`, `pageSize`; continuation `cursor` | Locates PLC software, blocks, groups, types, and other project objects; cursors reject binding changes.                                                                            |
| `plc_read`              | `get_block_content`            | Required `blockPath`; optional `format`, `withDependencies`          | Reads an existing block as XML/SimaticML (default) or an eligible external source. See [IMPORT_EXPORT_OPTIONS_SUMMARY.md](IMPORT_EXPORT_OPTIONS_SUMMARY.md).                       |
| `plc_read`              | `get_type_content`             | Required `typePath`; optional `format`, `withDependencies`           | Reads an existing PLC type as `.udt` source (default) or XML/SimaticML.                                                                                                            |
| `plc_read`              | `list_tag_tables`              | Optional `plcName`, `folderPath`, `tableName`, `includeComments`     | Lists PLC tag tables, tags and user constants with optional [multilingual comments](#tag-and-user-constant-comments). |
| `plc_read`              | `list_opcua_server_interfaces` | Required `exportDirectory`; optional `plcName`                       | Exports each PLC's OPC UA server interface(s), including the SIMATIC interface that no other read operation surfaces, as NodeSet XML under a fresh subfolder of `exportDirectory`. |
| `read_cross_references` | `read_cross_references`        | Required `target`; optional `filter`, `maxResults`                   | Reads the cross-references of one project-tree target. Filters are `AllObjects`, `ObjectsWithReferences` (default), `ObjectsWithoutReferences`, and `UnusedObjects`.               |
| `compile_check`         | `compile_check`                | Optional `plcName`, `blockPath`                                      | Compiles the PLC or selected block scope and returns compiler messages.                                                                                                            |

`plc_read` and `read_cross_references` are registered in every access mode. `execute_read_batch` was
retired; use these two tools instead. Tree browsing and compilation are standalone tools. `compile_check`
and `plc_write` are available in read-write and full modes, and behave the same in both. PLC run/stop
(`start_plc`/`stop_plc`) was removed; no mode controls a PLC.

Use `bind_project` in any mode to adopt or switch to an already-open project; a different binding
requires `forceRebind:true`. Ordinary PLC reads never bind, switch or open. Only `open_project` and
`create_project` open projects. Lifecycle runs in read-write with one confirmation form per actual
call, or in full without server elicitation; block guards stop the call in every mode. The complete
tool counts are 9/21/21. Read-only never opens, creates, saves or closes a project.

## PLC reads (`plc_read`)

`plc_read(operations)` takes at most 50 items. Each has a unique, non-blank `operationId` of at most
256 characters, an `operation`, and that operation's parameters. Items run
in caller order and independently: a failed item does not stop the others. Unknown fields are
rejected. The response is one structured document (`contractVersion` `1.0`, root `warnings` array,
explicit nulls), delivered identically as text and `structuredContent`. `isError` is true only for a
rejection before anything ran.

- `get_block_content` and `get_type_content` return `{ format, content, contentHash, warnings }`.
  `format` is `xml` or `source`; blocks default to `xml` and types to `source`. `withDependencies`
  adds the dependency closure to a `source` export; that document is context only and cannot be
  written back.
- `get_type_content` and all [type writes](#plc-data-type-creation-and-deletion) share the same
  `typePath` syntax. Use `/` between segments and `%2F` for a slash inside a name. For example,
  `PLC_1/Types/A%2FB` selects `A/B` and `PLC_1/Types/A/B` selects `B` in the folder `A`.
  The parser decodes `%2F` (either case) and `%25` once in each segment, including PLC, unit and
  folder names. Spell a literal `%2F` or `%25` as `%252F` or `%2525`. Every other `%` stays literal.
  These escapes apply only to `typePath`. See [ADR-0035](../adr/0035-escaped-plc-type-writes.md).
- `contentHash` is `xml:sha256:<hex>` or `source:sha256:<hex>` over the exact served text. It is an
  explicit `null` when `withDependencies` is true.
- `list_tag_tables` returns `{ isComplete, plcs[] }`, each PLC naming its software and device and
  carrying its `tables[]`. An omitted `plcName` reads every PLC, including PLCs in device groups.
  Tags carry `externalAccessible`, `externalVisible` and `externalWritable` (`null` when unreadable);
  user constants carry a readability marker; anything that could not be read sets `isComplete:false`
  with a message (the first 50 messages are kept, then one summary entry). `tableName` keeps one table
  and `folderPath` the tables directly in one folder (written as the inventory emits it, `/` or
  `/Line/Cell`); both are case-insensitive and combine with `plcName`. A narrowing that matches no
  table fails the item with `target_not_found`, unless part of the tree was unreadable.
  Set `includeComments:true` to include each tag's and user constant's `comment` array. The default
  skips the extra Openness reads and omits the field. Narrow large inventories with the table
  and folder selectors before requesting translations.
- `list_opcua_server_interfaces` returns `{ isComplete, messages, exportDirectory, plcs[] }`, each PLC
  naming its software and device, `hasOpcUaProvider` (false, not an error, when no OPC UA server is
  configured for that PLC), `referenceNamespaces[]` (each namespace's `Name`), and
  `simaticInterfaces[]`/`serverInterfaces[]` of `{ name, enabled, lastModified, filePath }`, where
  `enabled` or `lastModified` is `null` (with a message) when Portal refuses that read. The SIMATIC
  interface is not reachable through `browse_project_tree` or any other `plc_read` operation — this is the only way to inspect its
  current node set. The required `exportDirectory` field is an absolute local directory (rejected as
  `validation_error` when it is a drive root, the user profile root, contains `..`, or otherwise fails
  the same root checks as `vci_write`'s workspace root); every call creates a fresh, GUID-named
  subfolder under it (a call that fails `target_not_found` creates none) and never deletes or overwrites a file that already
  exists, so two PLCs or two interface kinds sharing a name never collide and repeated calls cannot
  destroy an earlier export. Names that only differ in characters invalid in a file name, or in case,
  can still map to the same file; the later export is then refused with a message instead of
  overwriting. The response's top-level `exportDirectory` is that fresh subfolder, and each
  interface's `filePath` is a descendant of it, or `null` when that one interface's export failed or
  was refused (see `messages`; a failed export can leave a partial file behind) — read the
  files directly rather than through this tool. An omitted `plcName` reads every PLC. This covers
  reading/exporting the current node set only: OPC UA server configuration, communication groups,
  access control and role mapping remain unsupported (see "Current limits" below).
- Content tools are gated on the verified binding and may also read Portal-scope global libraries of the bound Portal; with no verified binding (a configured `--project` is grounded by status first) they fail closed with `binding_conflict`; call `bind_project` first.
  An unbound call returns one root error, never per-item failures. Reads never bind, switch or open a project.

Budget: a value over the value budget or a document over the response budget (60,000 and 180,000
characters by default) is never cut. The affected item `result` is omitted whole with an omission
record and narrowing guidance, so it has no hash. A single block or type export over the value budget
therefore cannot be read through `plc_read`, and cannot be updated through `plc_write`, which needs
the hash, until the server is restarted with `--max-item-chars` at or above the omission's
`originalChars` and `--max-document-chars` above that with headroom; read such a block in its own
call. See [response size limits](../guides/mcp-client-configuration.md#response-size-limits). One PLC
of roughly 400 tags already exceeds the default value budget: narrow `list_tag_tables` with
`plcName`, `folderPath` or `tableName`.

## Compiler diagnostics (`compile_check`)

Compilation can change TIA Portal's in-memory project state. A returned report is not evidence of
saving, downloading, or PLC/plant acceptance. `compile_check` finds PLCs at the project root and in
device groups. Without `plcName` it compiles every PLC; it compiles nothing if a device item cannot be
read, because that item could hide a PLC. A `blockPath` without a PLC qualifier requires a single PLC
in the project and otherwise fails with `target_ambiguous`.

Each PLC result uses `plcName` for the actual PLC software name and `deviceName` for the containing
hardware device. The input `plcName` selector continues accepting either name. The same identities
are returned for PLC and selected-block compilation, including expected compiler failures.

Nested compiler messages are flattened in deterministic parent-before-child order. Each row uses
that message's own description, path, and severity. Siemens-reported `state`, `errorCount`, and
`warningCount` are preserved whenever a compiler result is available; they are not recomputed from
the displayed rows and remain available on handled root-diagnostic collection access failures.

One projection budget is shared across all selected PLCs:

- Maximum message depth: 16, counting roots as depth 1.
- Maximum projected message count: 200.
- Maximum length of each description and path: 1,024 UTF-16 code units.
- Maximum length of a PLC's `engineeringError` string: 4,000 UTF-16 code units.
- Maximum combined description, path and invocation error text: 32,000 UTF-16 code units.

Import outcomes use the same sanitizer and per-field and total text limits, with their own
48,000-character serialized bound, dropped container rows and owner attribution; see
[compile report rows](IMPORT_EXPORT_OPTIONS_SUMMARY.md#compile-report-rows).

The serialized compile report is additionally kept below 60,000 characters, including JSON
escaping. The worker removes trailing message rows or invocation errors in reverse PLC order to
meet that bound, preserving totals, identities and fixed failure notes. The fixed note alone
indicates that no invocation details are available when the entire reason is dropped. Shortened
reasons and shortened, omitted or recoverably unreadable compiler messages add one omission
note per affected PLC in `diagnosticNotes`. For nested diagnostic access,
recoverable failures are expected exact `InvalidOperationException` access failures, not derived
exceptions. Infrastructure or interruption failures—including session loss, I/O, cancellation,
format errors, derived invalid-operation exceptions, and other unexpected faults—fail the operation
rather than return typed partial success. If metadata alone exceeds the response limit, the
operation fails with bounded guidance: compilation may have run, so inspect the current in-memory
project state before deciding whether to retry.

When an expected compiler or service invocation failure leaves no compiler result, the PLC entry
keeps both identities, reports `state: "Error"` and includes the fixed unavailable-details note.
Its zero counts are fallback values. The optional `plcs[].engineeringError` string gives the
sanitized reason when available and within budget. The worker redacts drive and UNC paths,
including unquoted paths with spaces, and staging names. A failure to read messages from an
existing compiler result leaves this field absent. The structured `failure.engineeringError`
object described under [Failures from TIA Portal](#failures-from-tia-portal) is a separate field.

## Cross-reference coverage (`read_cross_references`)

`read_cross_references(target, filter?, maxResults?)` reads one target per call.
`target` is `{ path: [{ nodeType, name }, ...], member?: { kind, name } }`: copy the `path` segments
from `browse_project_tree` output (matching is case-insensitive as in the tree; siblings that differ
only in case are `target_ambiguous`). `member` addresses leaves the tree does not model, under a
`TagTable` path, with `kind` one of `Tag`, `SystemConstant` or `UserConstant` (exact case). `filter`
and `maxResults` (1 or greater) are validated before any worker call.

Provisionally, `target` may instead be `{ hmi: { hmiName, tagName } }` for one top-level WinCC
Unified HMI tag; it may be replaced by a unified HMI selector once alarms or screens need
cross-references. `hmiName` is required (software or device name, case-insensitive) and `tagName`
matches case-insensitively. A dotted UDT member name (`Motor_1.Speed`) fails `target_not_found` with
the guidance to name only the top-level tag; an ambiguous HMI is `target_ambiguous` and a Classic
HMI `target_kind_unsupported`. A target carries either a non-empty `path` (with optional `member`) or
`hmi`: both, neither (including an empty `path` without `hmi`) or a blank `hmiName`/`tagName` is
`validation_error`. Filters, `maxResults`, budgets and the result shape are unchanged, and the
target echo repeats the `hmi` selector.

- A path ending at a leaf (an OB, FB, FC, GlobalDB, InstanceDB or ArrayDB block, a system block, or a
  PLC type) or any `member` is one query on that object.
- A path ending at a container (`Device`, `PlcSoftware`, `SoftwareUnit`, a block, system-block,
  tag-table or type folder, or `TagTable`) sweeps every owner beneath it. A container with no owners
  is an empty, complete success; if owners exist and none of their queries succeeds, the call fails
  with `worker_operation_failed`.
- Zero matches is `target_not_found`; a leaf without the cross-reference service is
  `target_kind_unsupported`, which is distinct from "no references".

The result is one typed document: the target echo, `filter`, completeness fields (`isComplete`,
`ownerQueryCount`, `successfulOwnerQueryCount`), totals and the recursive
`sources[] -> references[] -> locations[]` hierarchy. `referencedAs` is `{ name, typeName }` of the
referenced object, and `access` and `referenceType` are V21 member names. Overlapping results from
different owners are not deduplicated. A complete successful sweep can have zero sources.

Unavailable owner services, traversal skips and a `maxResults` cut retain the available data and set
`isComplete:false` with messages. An incomplete `UnusedObjects` result is not an authoritative
unused-object audit and must not be used as proof that objects can safely be deleted.

Budget: sources are dropped whole from the tail until the report value fits 60,000 characters and
the document 180,000. The report then carries `isComplete:false`, `omittedSourceCount` and narrowing
guidance (`filter`, `maxResults`, a narrower `path`, or a `member`). When not even one whole source
fits, the first source is kept and trimmed inside (child sources, then references, then locations),
with one message counting what was omitted; the omitted tail cannot be paged.

### Unverified owner kinds

Only kinds whose owners were verified live (2026-10-05, V21) ship as members or endpoints. WinCC
Unified `HmiTag` ships through the provisional `hmi` selector above (live 2026-10-12, see the
[completion report](../superpowers/acceptance/reports/2026-10-12-hmi-read-completion-live-acceptance.md)).
Not shipped, and unverified for this tool: technology objects (the cross-reference service works,
but the project tree has no node type for them), `DeviceItem`,
`Subnet` and `Node` (no service observed), technology-object instance DBs and WinCC Classic HMI tags
(not present in the spike project). `Device`, `PlcSoftware`, `SoftwareUnit` and `TagTable` are not
owners themselves; they only enumerate the owners beneath them. See Appendix B of the
[design spec](https://github.com/Czarnak/tia-portal-mcp/blob/docs-archive-2026-10-30/docs/superpowers/specs/2026-10-05-plc-read-write-and-cross-references-design.md).

## PLC writes (`plc_write`)

`plc_write(operations, dryRun=false)` runs up to 50 PLC software writes in caller order against one
verified, already-open project, using write contract `3.1` (`plc_read` stays `1.0`). Its 19 operations
are listed below. Omitted `dryRun` or `dryRun:false` executes; `dryRun:true` returns
`phase:preview` with effects, `dependsOn` and guards, without mutation. Actual apply prepares each current
item directly, without descriptive planning or replanning, and returns `effects:[]`. No confirmation prompt is sent
in any mode. Each item has a unique, non-blank `operationId` of at most 256 characters; the tool acts on the
bound project only (an item `projectPath` is rejected as `validation_error`). The tool never
saves, downloads, or controls a PLC.

A qualifying dry run returns a [`previewId`](PROJECT_OPERATIONS_SUMMARY.md#apply-from-a-preview).
To apply it, pass the ID in place of `operations`. A referenced content update checks the saved
request's hash against a fresh whole export. A referenced patch also resolves its original anchors
at the item's execution turn.

| Operation                                   | Required inputs                                                           | Optional inputs                                                                                                               |
| ------------------------------------------- | ------------------------------------------------------------------------- | ----------------------------------------------------------------------------------------------------------------------------- |
| `update_block_logic`                        | `blockPath`, `content`, `expectedContentHash`                             | `format` (`xml` by default; `source` for global DBs and SCL blocks)                                                           |
| `patch_block_logic`                         | `blockPath`, `expectedContentHash`, nonempty `edits: [{oldText,newText}]` | `format` (`xml` by default; `source` for eligible blocks)                                                                     |
| `update_type_content`                       | `typePath`, `content`, `expectedContentHash`                              | `format` (`source` by default)                                                                                                |
| `create_type`                               | `typePath`, `content`                                                     | `format` (`source` by default)                                                                                                |
| `delete_type`                               | `typePath`                                                                | —                                                                                                                             |
| `create_type_group` / `delete_type_group`   | `typePath`                                                                | —                                                                                                                             |
| `create_block`                              | `blockPath`, `blockType`                                                  | `language`, `obEventClass`                                                                                                    |
| `delete_block`                              | `blockPath`                                                               | —                                                                                                                             |
| `create_block_group` / `delete_block_group` | `blockPath`                                                               | —                                                                                                                             |
| `create_tag_table` / `delete_tag_table`     | `tableName`                                                               | `plcName`, `folderPath`                                                                                                       |
| `create_tag`                                | `tableName`, `name`, `dataType`                                           | `plcName`, `folderPath`, `logicalAddress`, `comment` |
| `update_tag`                                | `tableName`, `name`                                                       | `plcName`, `folderPath`, `newName`, `dataType`, `logicalAddress`, `externalAccessible`, `externalVisible`, `externalWritable`, `comment` |
| `delete_tag`                                | `tableName`, `name`                                                       | `plcName`, `folderPath`                                                                                                       |
| `create_user_constant`                      | `tableName`, `name`, `dataType`, `value`                                  | `plcName`, `folderPath`, `comment` |
| `update_user_constant`                      | `tableName`, `name`                                                       | `plcName`, `folderPath`, `dataType`, `value`, `comment` |
| `delete_user_constant`                      | `tableName`, `name`                                                       | `plcName`, `folderPath`                                                                                                       |

`create_block` accepts `FB`, `FC`, `OB`, or `GlobalDB`. `FB`, `FC` and `OB` support `LAD`, `FBD`, `STL` and `SCL`; `GRAPH` is supported only for `FB`. `STL` FB, FC and OB creation works.
A new GRAPH FB is Portal's default sequence (initial step `Step1`, transition `Trans1`) with the
full GRAPH system interface. The worker imports it from an embedded template, a reduced V21 export
of a GRAPH FB created in the TIA UI, because Openness `CreateFB` accepts only ProDiag and Portal
does not rebuild the GRAPH interface on import. Its creation compile reports two warnings for the
empty step and transition. How the template was reduced and how to refresh it:
`scripts/probes/plc-graph-create/README.md`.
`GlobalDB` always uses `DB`; omit `language`. Request validation checks the block-type/language
pair with the same rule the worker applies, so `dryRun` and apply both refuse an unsupported pair
with a root `validation_error` before any item runs.

GlobalDB creation leaves the memory layout to Portal's destination default. The generated XML
omits the writable MemoryLayout assignment, allowing the same document in PLC-root and
software-unit block folders; software units require optimized access.
See the [scoped V21 qualification](../superpowers/acceptance/reports/2026-11-08-globaldb-software-units-live-verification.md).

OB creation takes `obEventClass`, a closed set of 15 names, omitted meaning `ProgramCycle`:
`ProgramCycle`, `Startup`, `TimeOfDay`, `TimeDelayInterrupt`, `CyclicInterrupt`,
`HardwareInterrupt`, `Status`, `Update`, `Profile`, `TimeErrorInterrupt`, `DiagnosticErrorInterrupt`,
`PullOrPlugOfModules`, `RackOrStationFailure`, `ProgrammingError` and `IOAccessError`. The server
picks the OB number: a singleton class gets its base number; a multi-instance class gets its base
number if no OB in the PLC holds it, otherwise the lowest free number from 123 to 32767 (only OB
numbers count, including OBs in software units and system groups). A singleton base number is used even
when occupied: Portal decides native acceptance. Block creation retains its block-only compile, which
does not detect the demonstrated duplicate-singleton multiplicity. `dryRun` reports the informational
guard `plc_ob_singleton_number_held` when an existing or earlier in-call OB holds that number, and
every completed singleton OB creation carries an item warning to run `compile_check` for the whole
PLC (apply reads no OB inventory, so it cannot tell whether the number was held). `dryRun` shows the planned
`number` and `obEventClass` in the effect. Each applied `create_block` result carries `number` (the
created block's number; null for other block operations) and `obEventClass` (null for non-OB), both
always written. An unknown `obEventClass` is `validation_error` listing the valid names; so is
`obEventClass` with a non-OB `blockType`. A class the CPU does not support fails the item with TIA
Portal's own message (for example "Cannot create an organization block of type
'ProgrammingError'." on an S7-1200). The 2026-10-09
[live acceptance report](../superpowers/acceptance/reports/2026-10-09-ob-creation-live-acceptance.md)
records the V21 run.

`create_block`, `create_block_group` and `delete_block_group` take a deterministic group path or the
two-segment `PLC/Name` (the PLC root group); a one-segment path is `validation_error`.
`update_block_logic`, `patch_block_logic` and `delete_block` resolve the block uniquely across the PLC, so a missing block
is `target_not_found`. The PLC itself is resolved uniquely across every device, including grouped
devices; several matches are `target_ambiguous`.

### Tag and user constant comments

`create_tag`, `update_tag`, `create_user_constant` and `update_user_constant` accept an optional
`comment` array. This `plc_write` preview sets the Polish translation and clears the English one.

```json
{
  "dryRun": true,
  "operations": [
    {
      "operationId": "start-text",
      "operation": "update_tag",
      "plcName": "PLC_1",
      "tableName": "Inputs",
      "name": "Conveyor1_Start",
      "comment": [
        { "culture": "pl-PL", "text": "Przycisk startu" },
        { "culture": "en-US", "text": "" }
      ]
    }
  ]
}
```

- Supply at least one entry with a valid, non-invariant culture name and a string `text`.
  Cultures must be unique after case-insensitive normalization. Text retains whitespace.
  An empty string clears one translation. Omit a culture to leave it untouched.
- The preview lists `current` and `requested` for each field such as `comment[pl-PL]`. A
  `null` current value means no prior text was available, including on creation. A later
  preview item sees translations proposed earlier in the batch.
- Apply resolves every requested language before changing an existing object. A create checks
  active project languages before creating the object and resolves its comment items afterwards.
  A missing language fails the item with `target_not_found`. No project language is activated.
- The worker sets the requested translations in array order after the other properties.
  Earlier changes can survive a later failure, including creation of the object.
  Read the table again with `plc_read` and `includeComments:true` before retrying.
  Each readable `comment` array uses the same entry shape, ordered by culture. An unreadable
  translation omits the whole member's `comment` field and marks the inventory incomplete.

### PLC data type creation and deletion

Use the [same escapes as for reads](#plc-reads-plc_read) in `typePath` for type and type-group
writes. Keep names in source and XML exactly as they appear in Portal. For example, to create or
update `PLC_1/Types/A%2FB`, declare `TYPE "A/B"` in source or `<Name>A/B</Name>` in XML.
Group deletion previews list the escaped paths of all affected types and groups so each entry
can be used as a selector.

`create_type` takes one complete PLC data type document and a deterministic path. Use
`PLC/Types/[folder/...]/Name` for a PLC type or `PLC/Units/Unit/Types/[folder/...]/Name` for a
software-unit type. The folder must exist. The default format is `source`, which takes one type
declaration. XML takes one SimaticML `SW.Types.PlcStruct`. In either format, the declared name must
match the path leaf exactly, including case. A bare name or a mismatched declared name returns
`validation_error`. A missing folder returns `target_not_found`. The request takes no
`expectedContentHash`.

For source creation, the worker checks the whole Types tree of the owning PLC or software unit for
the declared name, ignoring case. TIA Portal source generation can silently replace that type in
its existing folder and leave the requested destination empty. The worker refuses a name already
present with `validation_error` and rechecks after source registration. XML creation uses
`ImportOptions.None`, so Portal decides whether to accept the import. The
[live acceptance report](../superpowers/acceptance/reports/2026-12-13-plc-type-create-delete-live.md)
records the native call evidence and the public collision outcomes.

`delete_type` accepts a deterministic path or a legacy name, with an optional PLC qualifier. A
missing target returns `target_not_found`. A name with multiple matches returns `target_ambiguous`.
The `plc_deletes_type` preview guard describes the consequences. Its effect's `removal.users`
contains `total`, `complete` and up to 50 entries in `listed`. Each entry includes the user name,
type, path when available and distinct reference types. The preview reads the type's direct
cross-references once, counting all reported reference types. Incomplete evidence blocks the
preview with `plc_state_unverifiable`. Apply calls Portal directly. The live tests observed that
deleting a used type can leave its users inconsistent. Portal deleted a Committed-linked instance
and refused an InWork-linked instance with `engineering_rejected`.

When a delete follows a create of the same type in one preview, `dependsOn` lists the create and
the effect reports zero users without a cross-reference read. A create preview describes the
requested path and format without checking the destination. Refresh content with `plc_read`
before updating a created type in a later call.

### PLC data type groups

`create_type_group` and `delete_type_group` create and delete user folders under PLC data types.
Their `typePath` is a deterministic group path, `PLC/Types/[folder/...]/Name` or
`PLC/Units/Unit/Types/[folder/...]/Name`, or the two-segment `PLC/Name` for a group directly under
the PLC type root. A one-segment path is `validation_error`. The parent folder must exist; a missing
parent or, for delete, a missing group is `target_not_found`. TIA Portal decides name collisions on
create.

`delete_type_group` deletes the group with everything inside it, like `delete_block_group`. The
preview lists the contained types in `removes.types` and the nested groups in `removes.groups` and
fires the informational `plc_deletes_group_contents` guard when the group is not empty. Later items
in the same call can use a group created earlier, and deleting a group supersedes earlier items for
types under it.

### Content writes

`update_block_logic` and `update_type_content` take the whole document as `content`, together with
`expectedContentHash`: the `contentHash` from a `plc_read` of the same object in the same format.
`patch_block_logic` instead takes small text replacements in `edits`, using the same hash precondition.
The worker checks that hash against a fresh whole export immediately before import. A stale hash
fails that ordered item with `state_changed`; earlier items remain applied and later items are skipped.
An empty fresh export is unavailable concurrency evidence and fails `worker_operation_failed`
before import, even when the supplied hash matches empty text.
Patch preparation also checks its fresh whole-export hash before resolving anchors. The public read
value budget (60,000 characters by default) can omit content and its hash, but is a delivery limit,
not an editing limit: a valid fresh hash obtained from a complete same-format export, for example
using a larger read budget, remains usable. Execution never uses a truncated export. A source
declaring more than one object (a `withDependencies` read) is refused.
Block updates import into the existing block and verify the result by re-export (the verification
`contentHash`, below). Compilation normally runs per operation and is reported separately in
`result.importOutcome.compileStage` and `compileReport`, whose rows carry Portal's compiler text
with `owner` and `object` and whose PLC entries carry `targetErrorCount`/`otherErrorCount`
([compile report rows](IMPORT_EXPORT_OPTIONS_SUMMARY.md#compile-report-rows)); eligible source
batches defer only that compile step to shared finalization below. Compiler errors or unavailable compile evidence alone
do not fail a completed, verified import or skip later batch items. Import success
does not certify that the PLC compiles. Import, final verification, and Portal-loss failures still
fail the item. Type updates require a declaration whose name matches the target. Import/update never
creates, renames, deletes, or upserts the addressed object. A preview can carry a bounded
`contentDiff` of current versus requested text (see the
[import/export options](IMPORT_EXPORT_OPTIONS_SUMMARY.md)). A failed `update_block_logic` import
or `patch_block_logic` import reports `blockImportOutcome` on the item's failure; that member is conditional on every structured tool's
failure schema.

For an XML-only full `update_block_logic` submission, the preview compares the authoritative
`.xml` document with the submitted XML, including a one-document XML bundle. The hash precondition
still covers the whole served export and its companions. Other formats, multi-document submissions
and bundle-selection failures retain whole-text diffs.

### Shared source compilation

A validated call containing at least two source-format `update_block_logic` or `patch_block_logic`
items uses `compilationMode:"shared-per-plc"`. A patch counts after its source format is normalized;
XML imports, type writes, tags and structural operations do not count and retain their existing
behavior in a mixed call. Fewer than two eligible imports use `compilationMode:"per-operation"`.
Generic argument or item-count rejection can occur before this mode is selected.

Only the whole-PLC compile moves. Each source import still checks its hash, generates the block,
cleans up its temporary source and performs its independent fresh final read. Completed deferred
imports report `importOutcome.compileStage:"deferred"` with `compileReport:null`. After the mutation
loop, one `compile_check` runs per committed compile selector, before the unchanged content-hash
verification. A selector is exactly `BlockAddress.Parse(blockPath).PlcName`, passed with
`blockPath:null`, preserving the former per-operation compile scope. An explicit selector matches
PLC software or device names; an unqualified path produces a null selector and compiles every PLC
in the bound project. Groups compare selectors case-insensitively and run in first-commit order.
Different software/device aliases for the same PLC remain separate groups and can compile it twice.

`sharedCompilations` is null in per-operation mode, previews and pre-apply rejections. After shared
apply it is a list, possibly empty when no import committed. Each entry contains `plcName`,
`operationIds`, `stage`, `report`, `failure` and `omission`. Its stage is `succeeded` for a passing
report, including warnings; `failed` for compiler errors; or `unavailable` when no passing report
or compiler-error result can be established. These compiler outcomes are informational: they do
not change item status, verification or execution success.

After an early stop, selectors with a committed import are still compiled, including an import
that committed before a later failure. Imports without established commitment are excluded. If the
first failed item reports `portal_lost`, `worker_timeout`, `worker_crashed`, `protocol_error` or `binding_conflict`,
every shared compile is instead `skipped`. Cancellation before finalization leaves deferred imports
uncompiled; run `compile_check` explicitly. No rollback or replay is added.

### Patching block logic

`patch_block_logic` updates an existing block only. It requires `operationId`, `operation`,
`blockPath`, `expectedContentHash` and one or more `edits`; `format` is optional and defaults to
`xml`. Each edit has required string `oldText` and `newText`. `oldText` must be nonblank;
`newText:""` deletes the matched text. `content`, `typePath` and unknown fields are rejected.
Types continue to use full-document `update_type_content`.

The host checks the hash of the fresh whole served export before locating anchors. For XML, that
hash includes companions and separator bytes, while edits search only the authoritative `.xml`
document and produce XML-only import content. An anchor in a companion does not match. A bundle
without a Simatic ML document is refused with guidance to compile the block and read it again.
Source patches search the whole eligible external source. Neither route translates block languages
or changes the existing Openness importer.

Every `oldText` must match exactly once, counting overlapping occurrences: `aaa` occurs twice in
`aaaa`. Diagnostics use zero-based indices such as `edits[0]` and distinguish zero matches,
several matches and overlapping edits. All anchors refer to the unchanged original export; edits
do not cascade. Original matched spans must not overlap, but adjacent spans are allowed and edit
order does not affect the result.

CRLF and LF match each other; lone CR remains ordinary text. Unmatched characters are preserved.
Replacement CRLF/LF terminators follow a uniformly CRLF or LF matched span. For a mixed span or a
span without a terminator, they follow the original line containing the match start, falling back
to CRLF when that line is unterminated. Empty replacements, including deletion of the whole scope,
reach the existing importer, which may refuse the resulting document. Replacements cannot contain
bundle delimiter lines, including malformed `--- FILE:` candidates, or introduce one by joining
text across an edit boundary. A delimiter prefix already present at an original source line start
may remain, including when its suffix changes.

A normal workflow is:

1. Read the block with `plc_read` using `get_block_content`, the exact `blockPath` and chosen format,
   without `withDependencies`. Inspect the returned content and retain its non-null `contentHash`.
2. Preview with `plc_write` and `dryRun:true`. For example, for an eligible SCL block, substitute the
   hash from that source read in this request:

   ```json
   {
     "operations": [
       {
         "operationId": "raise-limit",
         "operation": "patch_block_logic",
         "blockPath": "PLC/Control",
         "format": "source",
         "expectedContentHash": "<contentHash from the source read>",
         "edits": [{ "oldText": "LIMIT := 10;", "newText": "LIMIT := 20;" }]
       }
     ],
     "dryRun": true
   }
   ```

3. Inspect the guards and `effects[].contentDiff`. Apply by resending the same small edit request
   with `dryRun:false`. A preview supplies no reusable token; each call exports and resolves afresh,
   and a changed base requires a new read and review.
4. Inspect the item outcome, separate compile result and verification. Use the returned
   verification `contentHash` or a fresh `plc_read` hash for a later write; never hash the patched
   candidate yourself.

For actual apply, a hash, anchor or overlap preparation refusal is a failed item in an
`applied` batch (`success:false`, root `error:null`, MCP `isError:false`), including when it is the
first item. It sends no mutation, stops the call and leaves any earlier items applied. Preview
resolution failures still reject the descriptive plan. The existing pure request check refuses
creating a block then replacing or patching its content in the same call; an alias-equivalent
earlier creation found during execution is refused at that item. A `withDependencies` source
read supplies no writable hash. A valid hash obtained with a larger response budget is not
invalidated merely because the current response budget would omit that export.

### Guards

Descriptive guards are evaluated for preview. Actual apply does not collect old values, content
diffs, deletion counts/references or overlap inventories merely to describe consequences. It retains
request/access/binding checks, fresh selected-target/owner resolution, supported representation and
whole-export hashes, plus the demonstrated tag-rename postcondition. Unreadability that prevents
selected-target uniqueness still fails; an unrelated descriptive getter does not veto apply.

| Preview guard                  | Severity | Fires when                                                                                                                                                                                            |
| ------------------------------ | -------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `plc_state_unverifiable`       | block    | The preview cannot establish its inventory, target, old-value, deletion or export evidence. Unreadable evidence is never treated as empty.                                                            |
| `plc_deletes_block`            | info     | `delete_block` removes the block and its content.                                                                                                                                                     |
| `plc_deletes_type`             | info     | `delete_type` removes the type. The preview effect lists direct users and their reported reference types.                                                                                             |
| `plc_deletes_group_contents`   | info     | `delete_block_group` or `delete_type_group` removes every block or type and group inside it; the preview effect lists them.                                                                           |
| `plc_deletes_table_contents`   | info     | `delete_tag_table` removes its tags and user constants.                                                                                                                                               |
| `plc_address_overlap`          | info     | The requested logical address is already used by another tag; TIA Portal allows the overlap.                                                                                                          |
| `plc_ob_singleton_number_held` | info     | `create_block` targets a singleton OB event class whose number an existing or earlier in-call OB holds. Portal accepts the creation; only a whole-PLC `compile_check` reports the multiplicity error. |

These descriptive guards do not appear on actual apply. The shared partial-write warning remains
when an ordered call stops after possible mutation. The worker no longer requires a readable old
constant value or a readable descendant-consequence inventory before setting/deleting the selected
object. See [ADR-0023](../adr/0023-direct-plc-apply-with-execution-evidence.md).

Linked FB/FC/PLC UDT content replacement, including resolved patches, and InWork block or nested-group
deletion reach native import, generation or deletion after the ordinary target, owner and hash checks.
Portal can explicitly refuse the operation, including through a modal dialog (`0026:000074`) that
raises no Openness `Confirmation` event. Whether the native call waits for that dialog to be
acknowledged is unverified: an unattended call may hold until the worker request timeout, which
restarts the worker and invalidates the binding (see [IMPROVEMENT_LOG](../IMPROVEMENT_LOG.md)). A successful
committed-instance replacement can remove library linkage. Use the
[Library type-version workflow](LIBRARY_OPERATIONS_SUMMARY.md) with `create_type_version` when the
intent is a managed version change. Optional descriptive preview remains available; actual apply
retains update-only targeting, patch admission, cleanup and existing fatal-error classification.

The host and worker singleton-OB vetoes are removed. The
[October 8 native spike](../superpowers/acceptance/reports/2026-10-08-ob-creation-spike.md) T4b used
`ImportOptions.None`, explicit number 82 and no `AutoNumber`: duplicate `DiagnosticErrorInterrupt`
creation succeeded, then full PLC compile explicitly rejected multiplicity. That is neither a crash
nor silent failure to perform creation and does not justify a veto under
[ADR-0021](../adr/0021-native-evidence-before-write-guards.md). October 9 L4 and October 26 L6
were host refusals; they did not qualify native duplicate creation. Other event classes remain
outside that exact native evidence. A preview number is not a reservation, and Portal's returned
number is authoritative.

The guards `plc_name_collision`, `plc_block_exists`, `plc_default_tag_table` and
`plc_attribute_unreadable` were removed with write contract `2.0`. Deleting the default tag table
is now Portal's rejection: `engineering_rejected` with "The operation is not valid because of the
current status of object" (the message does not say "default"). An unreadable external-access flag
on `update_tag` is no longer a guard; the request reaches Portal.

### Failures from TIA Portal

When a Siemens exception reaches the shared `WorkerExecution` classifier, the item carries its
typed category and native evidence. Classification uses the exception type, never parsed message text:

- `engineering_rejected`: an `EngineeringTargetInvocationException` reaches the shared classifier
  from a mutation worker method (for example, a duplicate tag/table/group or a deletion Portal refuses).
  Classification covers the whole method, including connection, identity and target checks before a
  native write; it does not prove a setter or create was reached. The failure carries `engineeringError`.
- `worker_operation_failed`: any other Siemens `EngineeringException` reaching that classifier,
  with `engineeringError`.
- Block-content imports (`update_block_logic`, also used by patches) and type-content imports
  (`update_type_content`) classify a recoverable native
  `Import`/`GenerateBlocksFromSource` exception the same way and carry its verbatim `engineeringError`
  alongside the typed `failure.blockImportOutcome`. `error.message` stays the fixed summary ("Block
  import did not complete." or "Block source generation did not complete.") and warnings stay
  sanitized. Fixed request-shape `validation_error` refusals (bundle format, no Simatic ML document,
  changed companion document) keep their own text. Refusals before the import call and failures of the post-import verification read stay
  `worker_operation_failed` without `engineeringError`. Portal's generation message can name the
  temporary external source node (`<block>_tiamcp_<8 hex>`, no file path); it is delivered verbatim
  ([ADR-0029](../adr/0029-content-import-native-rejections-expose-engineering-error.md)).
- Reads never produce `engineering_rejected`. Preview planning failures retain their read category
  at the call level; an expected actual preparation refusal is projected as that ordered item's failure.
- `portal_lost` wins over both: if the Portal attachment was disposed during the item, the category
  is `portal_lost` with no `engineeringError`, and the binding and cursors are invalidated.

A type update succeeds when the import completed and the final read found the type and exported it.
The whole-PLC compile that follows is informational, as for block imports: compile errors anywhere in
the PLC, including unrelated blocks, show in `result.importOutcome.compileStage` and `compileReport`
(the type's own rows are `owner:"target"`), do not fail the item, and do not stop later items. A refused final read fails the item with
`postcondition_failed` and carries the outcome. Preflight refusals (target, declared name, expected
hash) carry a `not_started` outcome. The fixed summaries still read "Block import did not complete."
or "Block source generation did not complete." for types.

`engineeringError` is `{ "type", "message", "inner": [ { "type", "message" } ] }`: the exception type
name, its message verbatim, and the inner-exception chain outermost first (`inner` is always an
array, empty when there is no inner exception). The contract bounds a message at 4,000 characters
and the chain at 8 entries; longer text is cut without a marker. The member is conditional: absent
on failures that did not come from Siemens and on host-side rejections. Messages are in the Portal
UI language, so callers must not parse them; the live run used an English UI. Captured example,
`create_tag` with a name the table already holds (item 1 of 1; the call is `phase:"applied"`,
`success:false`, `error:null`, `isError:false`):

```json
{
  "operationId": "l1-01",
  "operation": "create_tag",
  "status": "failed",
  "failure": {
    "category": "engineering_rejected",
    "message": "TIA Portal rejected the operation: Error when calling method 'Create' of type 'Siemens.Engineering.SW.Tags.PlcTagComposition'.\r\n\r\nAn attempt was made to create an object that already exists.",
    "engineeringError": {
      "inner": [],
      "message": "Error when calling method 'Create' of type 'Siemens.Engineering.SW.Tags.PlcTagComposition'.\r\n\r\nAn attempt was made to create an object that already exists.",
      "type": "EngineeringTargetInvocationException"
    }
  }
}
```

Other live captures have the same shape and `inner:[]`: a duplicate tag table
(`PlcTagTableComposition`), a duplicate block group (`PlcBlockUserGroupComposition`), a duplicate
block (`create_block` is an XML import, so the message mentions `Import` of
`PlcBlockComposition`, a line and a position) and deleting the default tag table. When item N of M
is rejected, items before N are `applied`, item N is `engineering_rejected`, later items are
`skipped` with `earlierOperationFailed`, and nothing is rolled back. See the
[live cases](https://github.com/Czarnak/tia-portal-mcp/blob/docs-archive-2026-10-30/docs/superpowers/acceptance/reports/inputs/2026-10-26-plc-write-native-rejections-live-cases.md).

[Additional probes](../superpowers/acceptance/reports/inputs/2026-10-26-plc-write-collision-namespace-probes.md) demonstrated four more native rejection directions on one disposable project: creating a tag in a second table against an existing tag name, creating a user constant against that tag name, creating a tag against an existing FC name, and creating a table in an existing child folder against an existing root-table name. The reverse cross-kind directions, cross-group block duplicates and arbitrary folder layouts remain unverified. The source tag and empty tables were checked after the probes; the FC remained readable, without a before/after hash comparison. Cleanup restored the observed inventories and typed tree; unsaved edit history remained.

Portal can silently ignore an `update_tag` rename to a name another tag in the same table holds.
The worker checks `Name` immediately after the rename setter. If Portal kept the old name,
the item fails with `postcondition_failed` before any other setter runs.

`update_tag` sets name, data type, address, external-access flags and comment translations in that order. If Portal
rejects one, the earlier changes stay in the project and there is no rollback. The failed item's
`tagState` check lists them as `applied`.

### Execution, verification and audit

Binding-gate failures preserve their original category, including `worker_timeout`, `worker_crashed`,
`portal_lost` and `protocol_error`, in the top-level error and audit. A gate denial stops before planning
or mutation; a missing, mismatched or changed binding is `binding_conflict`.

Items prepare and run sequentially against current state. Later items can use earlier creations
without simulated state or dependency replanning. Missing or ambiguous targets and stale content
fail the current item; a missing create parent fails when that item resolves or invokes Portal.
The first failure stops the call and later items are `skipped`. Raw request-shape, access and
initial binding denials still reject before ordered execution. Actual current-state preparation
refusals return `phase:applied`, `success:false`, root `error:null` and MCP `isError:false`, even
when no native mutation began. There is no rollback or automatic replay.

Verification and supersession use internal typed execution identity, not preview effects. Existing
targets use current resolved owners/paths; creates use the native returned object/name and rename
uses its actual Name read-back, retaining before/after aliases. Mutation evidence starts at `none`
and becomes `possible` before the first mutating native boundary, including temporary-source
registration; cleanup does not reset it. A successful no-op can remain `none`. Sent/unknown
transport results without usable evidence remain possible changes. A confirmed no-mutation
refusal cannot supersede earlier success; possible partial mutation can, regardless of its error
category. This internal evidence adds no public result member or inspection RPC. The host
requires worker capabilities `plc-write-execution-evidence-v1` and `plc-tag-comments-v1`
before sending engineering requests. This prevents an older worker from silently dropping comments.

Read affected objects before retrying. Phases remain `preview`, `applied`, `blocked` and `error`;
`isError` is true for canonical `error`/`blocked` rejections. Effective default delivery budgets are
60,000 characters per value and 180,000 per document; whole values are omitted, never cut for
execution. Every entered call appends one audit v2 record with actual item statuses and confirmation
`none` in read-write or `policy` in full.

The response includes the required `compilationMode` and `sharedCompilations` members described
above, with explicit nulls where no shared results apply. Each shared compile report is a separate
omittable value: it is dropped whole after content diffs and before verification checks. Its
omission points to `compile_check` for fresh evidence. As with other delivery omissions, this can
make root `success:false` while item status, verification and returned content hashes stay intact.

Verification in write contract `3.1` reports the following checks.

- `trusted` covers a completed non-content item with no read-back check. For `update_tag`, a
  recoverable failure of either snapshot keeps the item successful and adds the error to the
  `trusted` message. Portal loss and non-recoverable failures still propagate.
- `tagState` covers a completed, non-superseded `update_tag`, and a failed one, with both property
  snapshots from the original worker call. After a failure the second snapshot is read once Portal
  has rejected the change. The check reports `tagStateDifferences`, an empty list when there are no
  differences, with `expected` and `actual` set to null. The public item result keeps its existing
  fields.
- `contentHash`: a completed `update_block_logic`, `patch_block_logic`, `create_type` or
  `update_type_content` item is re-exported and its hash reported (`contentHash` and `actual`).
  A failed content item whose execution evidence shows a
  possible mutation also reports the current hash, since a failed import may have committed. A refusal
  confirmed before any native mutation receives no content read-back: a host preparation refusal, and
  also a worker refusal such as a stale `expectedContentHash` (`state_changed`) or a declared-name
  mismatch. Take a fresh hash from `plc_read` before retrying such an item.
- `superseded`: an item whose object a later item changed or may have changed; only a later completed item, content check or failed `update_tag` with a `tagState` check provides final
  state. Valid canonical execution targets match their actual owner/path. If identity is unavailable
  after uncertain dispatch, short-path (`PLC/Name`) targets retain conservative same-name/subtree
  matching within eligible owners. Superseded content gets no content check. If the later item failed
  without verification, final state is uncertain; inspect it with `plc_read`.
- Any other failed non-content item has no verification entry. Neither does a failed `update_tag`
  refused before the first change, or whose state could not be read before the update or after the
  failure. Inspect the object with `plc_read` before retrying.

`tagStateDifferences` reports `newName`, `dataType`, `logicalAddress`, `externalAccessible`,
`externalVisible` and `externalWritable` in that order. When `comment` is supplied, the comparison
also covers translations as `comment[culture]`, including unrequested changes. Creates and
user-constant writes retain `trusted` verification. Each difference includes the property,
`kind`, `requested`, `before` and `observed`. A `mismatch` means the observed value differs
from the requested value. An `unrequestedChange` records a difference from the starting value
for an omitted property and has `requested:null`. A failed update also lists `applied` rows for
requested properties that changed to the requested value before the failure. Boolean values appear as `"true"` or
`"false"`. An unreadable flag is skipped and counted in the verification message; after a failed
update the message names it.

Names compare ordinally. Data types compare case-insensitively, with one enclosing quote pair
treated as equivalent for a matching standalone UDT name. For built-in types, array expressions
and qualified type references, comparison preserves spelling apart from case. Addresses compare
after whitespace removal and uppercasing. Differences are observational and leave item status,
verification success and root success intact. The V21 tests confirmed the access-flag side effect, spelling cases and
collision behavior. [Issue #269 live verification](../superpowers/acceptance/reports/2026-12-11-issue-269-update-tag-readback-live-verification.md)
A later run confirmed the [read-back after a failed update](../superpowers/acceptance/reports/2026-12-22-update-tag-partial-failure-live.md).

The verification `contentHash` equals the next complete same-format `plc_read` hash and can be
used as the next `expectedContentHash`. It cannot be computed from the submitted content: the export
carries a generated id, and four identical `update_block_logic` writes gave four different hashes.
Take it from the verification or a fresh read.

When a content item has a nonempty fresh export, its verification entry can also carry optional
`readBack` evidence comparing submitted execution content with observed content. For a patch this
is the full resolved candidate, with its resolved format. Failed content attempts can carry the
same observation while retaining their original failed status. Successful superseded items,
non-content items, previews, skipped or denied items, and empty or failed exports omit `readBack`.
The comparison uses the existing verification export after any shared compilation; it adds no
export or compile call. A mismatch alone changes neither item success nor verification success,
`expected`, `actual`, or `contentHash`. Differences can include compilation effects and do not
establish their cause, semantic equivalence, or import success.

The `readBack` object has these required members when present:

| Member                                                          | Meaning                                                                                                                                                                                                                                     |
| --------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `comparisonScope`                                               | `xmlDocument` for selected XML documents; `wholeText` for source, multiple-document submissions and selection fallbacks. Raw XML and single-XML-document bundles compare with the observed XML member, excluding companions and separators. |
| `rawTextEqual`                                                  | Exact ordinal equality of the selected texts.                                                                                                                                                                                               |
| `normalizedLinesEqual`                                          | Equality after converting CRLF and lone CR to LF only; whitespace and XML remain otherwise unchanged. Both equality flags describe the selected scope.                                                                                      |
| `lineEndingOnly`                                                | Raw unequal and newline-normalized equal.                                                                                                                                                                                                   |
| `submitted`, `observed`                                         | Each side has diagnostic `sha256`, raw `characterCount`, raw `lineCount`, and a bounded `excerpt`. These side hashes cover selected text and cannot be used as concurrency hashes.                                                          |
| `submittedChangedSpanLineCount`, `observedChangedSpanLineCount` | Counts from first to last changed line after removing a common prefix and suffix, including unchanged intervening lines; these are not counts of unequal lines or an edit script.                                                           |
| `budgetExhausted`                                               | The common excerpt allowance was exhausted when the evidence was built. Inspect excerpt omission counts; equal text can report true after earlier exhaustion with zero omitted lines and characters.                                        |
| `omission`                                                      | Explicit null normally; delivery omission metadata when retained comparison excerpts were removed to fit encoded response limits.                                                                                                           |

One call-owned generation allowance bounds preview diffs or actual read-back: 40 excerpt lines
and 8,192 raw excerpt characters per side, 512 characters per displayed line, and 320 excerpt
lines and 32,768 raw excerpt characters across the call. Actual apply spends none on descriptive
planning or replanning. Spent allowance is not refunded when evidence is
replaced or omitted. Generation truncation retains flags, side hashes and counts, recording
excerpt omission counts and `budgetExhausted`; it does not itself fail execution or verification.

Encoded delivery limits are separate and use the effective item/document budgets. Diagnostics
yield in this order: preview content diffs, shared compile reports, failed import outcomes,
read-back excerpts, whole read-back comparisons, aggregate verification checks, effects, then the
existing batch fallback. Removal of excerpts records `readBack.omission`; removal of a whole
comparison records `verification.omission`, retaining operations, `actual` and `contentHash` while
the compact checks fit. Aggregate verification omission removes whole checks, including any
`tagStateDifferences`, and sets root `success:false`. These delivery omissions preserve
batch item statuses and `verification.success`. The canonical delivered response and audit carry
the same omissions; inspect affected objects before deciding on another write.

A [scoped V21 qualification](../superpowers/acceptance/reports/2026-11-27-issue-223-readback-diff-live-verification.md)
observed the `LReal` to `Real` round-trip, resolved XML/source patches and an equal-source control,
with independent exports confirming comparison fields and reusable whole-export hashes.

Audit `requestedOperations` retains the public patch and its edits. An attempted patch additionally
records the exact full normalized `update_block_logic` input in `items[].resolvedOperation`, including
`content`, explicit format, selector and original hash. This is the input selected for that mutation
attempt, even if the worker rejects it, transport fails or dispatch is reported `NotSent`; it does
not prove dispatch or application. The conditional field is absent for previews, host
preparation refusals before invocation and skipped items. Audit v2 retains the full candidate independently
of public-response budgets; inspect dispatch and outcome evidence separately.

### Known limits

- Interface changes can require explicit updates to dependent callers; shared compilation does not
  repair callers, and Portal may rewrite their content. Re-read callers when repairing compiler errors.
- Compile groups use parsed selectors rather than resolved PLC identity: software/device aliases can
  compile one PLC twice, and the null selector retains the existing all-PLC scope.
- Preview address-overlap evidence uses exact string matching (`%MW0` and `%M0.0` are not
  detected as overlapping). Preview simulation retains its existing limitations for repeated
  content writes and flags assumed for earlier-created tags. Apply does not use that simulation.
- An incomplete descriptive inventory can prevent preview; it does not prevent actual apply
  unless current selected-target or owner uniqueness itself cannot be established.
- Duplicate tag-table names were tested within one folder and, in an additional probe, child-folder creation against an existing root name. `plc_write` cannot create
  tag-table folders; arbitrary pairs of child folders were not exercised.
- Partial `update_tag` failures were tested live with refused addresses, data types and names. A flag that the
  tag does not support was not: the S7-1500 used for the test accepted all three flags.
- `update_user_constant` can fail after its data-type change has applied. Its failure does not report this.
- Duplicate singleton behavior is scoped to the October 8 OB82 native probe and guarded-tool refusals;
  it is not an exhaustive guarantee for every event class (see the native-evidence note above).
- The [independent native library-instance matrix](../superpowers/acceptance/reports/2026-11-28-plc-native-write-behavior.md)
  records scoped standalone XML/source replacements and deletions: requested changes, including
  successful committed unlinking, or explicit native refusal. It found no crash or silent requested-operation
  nonperformance. The earlier [guard report](../superpowers/acceptance/reports/2026-11-28-plc-library-instance-guards-verification.md)
  remains historical evidence of preemptive planner refusals, not native execution. The
  [PR1 candidate report](../superpowers/acceptance/reports/2026-11-28-plc-native-authority-candidate-verification.md)
  qualifies its recorded source and scope; it does not qualify the later direct-apply execution path.
  Graphical languages, SimaticSD, edited InWork variants, local sessions,
  races and fatal paths remain outside that native matrix; being unqualified does not itself justify a guard.
- Block-content imports (`update_block_logic`, also used by patches) report a recoverable native
  import/generation rejection with shared classification, `engineeringError` and the typed partial
  outcome, as described [above](#failures-from-tia-portal). Type-content imports (`create_type` and `update_type_content`)
  report the same way; their whole-PLC compile is informational, and only a refused final read reports
  `postcondition_failed`. Offline regressions cover `portal_lost` during block import and final
  checks, including invalidation of the project binding. Live interruption during a block update
  remains unverified. See the [improvement log](../IMPROVEMENT_LOG.md#completed-portal-loss-during-block-import-2026-12-16).
- Created OBs use TIA Portal defaults: no event parameters (cyclic time, phase offset, priority,
  time-of-day schedule, hardware-interrupt triggers) and no renumbering of existing blocks. See the
  [improvement log](../IMPROVEMENT_LOG.md).
- `SynchronousCycle` is not offered: it does not compile until an isochronous IO system is assigned,
  which no tool here configures. Motion Control, redundancy and ProDiag OBs are created by TIA Portal.
- A multi-instance OB number can differ from the plan if another OB takes it in between; the result
  `number` is authoritative. An occupied singleton base number is passed to native creation;
  block-only compilation is not a duplicate-multiplicity check. Preview informs with
  `plc_ob_singleton_number_held`; apply adds a static `compile_check` warning to each completed
  singleton OB creation.

## Tag safety acceptance boundary

`plc_write` replaced the token-bound tag safety snapshots. Tag, table and constant apply resolves
only current execution targets and does not require old constant values or descriptive table
inventories. Preview still describes deletion consequences and address overlaps. Name collisions
and the default tag table are not guarded;
The recorded duplicate/default-delete cases failed as `engineering_rejected`; this is scoped evidence, not a guarantee for every namespace collision. The 2026-10-07
[validation report](../superpowers/acceptance/reports/2026-10-07-plc-write-validation.md)
records the original offline and live acceptance of this path, and the 2026-10-26
[native rejections report](../superpowers/acceptance/reports/2026-10-26-plc-write-native-rejections-live-verification.md)
records the contract `2.0` change.

Historical: PR 5 bound typed tag snapshots to preview/apply tokens. Its
[live acceptance report](../superpowers/acceptance/reports/2026-09-01-pr5-tag-operation-safety-scopes-live.md)
covers that token flow only and does not qualify `plc_write`. The
[V21.1 comment checks](../superpowers/acceptance/reports/2026-12-27-issue-307-plc-comments-live.md)
cover multilingual tag and user-constant reads, previews, writes and clearing.

## Project-tree safety acceptance boundary

`plc_write` replaced the token-bound project-tree safety snapshots. Block and group writes plan
against a project-tree snapshot only where a guard needs it (deletes and OB creates): deletes are
info, the recorded same-target duplicate block create failed as `engineering_rejected`, and an unreadable node makes
the snapshot incomplete, which blocks as `plc_state_unverifiable` instead of hiding what a delete
removes. The
[validation report](../superpowers/acceptance/reports/2026-10-07-plc-write-validation.md) records
the offline and live acceptance of this path.

Historical: PR 6 bound typed project-tree snapshots to preview/apply tokens. Its
[live acceptance report](../superpowers/acceptance/reports/2026-09-01-pr6-project-tree-safety-scopes-live.md)
covers that token flow only and makes no save, persistence, plant, or hardware claim.

## Current limits

The current surface does not provide:

- Generic online/offline status or connection configuration.
- Compare-to-online, program upload/download, or `UpdateProgram` workflows.
- Software Unit lifecycle or administration operations; block operations within existing Software Units are supported. Safety units, safety administration, safety signatures, and safety validation are not provided.
- PLC alarms, alarm classes, alarm text lists, ProDiag supervision, or supervision import/export.
- Technology objects, motion-control objects, watch tables, or force tables.
- OPC UA server configuration, communication groups, access control, or role mapping. Reading/exporting the current node set is supported (`list_opcua_server_interfaces` above); configuring it is not.
- System blocks, know-how protection workflows, webserver pages, block fingerprints, or loadable files.
