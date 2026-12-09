# Probe report: compile message trees and type exportability (#261, #268)

Run: 2026-12-09, TIA Portal V21, standalone disposable project (authorized by the owner), one
F-capable S7-1500 PLC (52 blocks, 16 types, 2 F-blocks). Spec:
`docs/superpowers/specs/2026-12-09-plc-compile-evidence-design.md`.

## Method and safety

- A transient net48 probe called Openness directly (no MCP server, no worker). It opened the
  project in its **own** headless Portal (`TiaPortalMode.WithoutUserInterface`) after checking that
  no running Portal had the project open, and it read `TiaPortalProcess.ProjectPath` only (it never
  disposed a `TiaPortalProcess`).
- All fixtures lived in new groups (`ZZ_Probe/Nested`, `ZZ_ProbeTypes/Nested`) and a new tag table.
  The project was closed **without saving**. Afterwards the project data files (`.ap21`,
  `System/PEData.plf`) had unchanged timestamps; only Portal caches, the search index and logs were
  written.
- Fixtures: three UDTs generated from source (`ZZ_ProbeUdt`, `ZZ_ProbeUdt2`, and `ZZ_ProbeUdt3`,
  which uses Udt2); an FB that uses `ZZ_ProbeUdt` plus its instance DB; an FC that writes a new tag.
  The probe then broke two objects: it deleted the tag (unrelated FC error) and deleted Udt2 (type
  error in Udt3).
- Each compile result is a full recursive dump of every `CompilerResultMessage` (`Path`,
  `Description`, `State`, counts, `DateTime`, depth). Raw responses and the probe source are kept
  outside the repository for review. They are not committed because they contain project names.

## Results

### P1: message tree labels (decides PR B owner matching)

Every scope returns the **same rooted shape**. Object-, group- and whole-PLC compiles all start at
the PLC node:

```text
<PLC name>                                   path=PLC, description ""
  Program blocks | PLC data types            category node, description ""
    <user group> → <nested user group>        one node per group, description ""
      <Name> (FC1) | (FB2) | (DB3) | (UDT)    object node; may carry its own description
        2 | Interface                        message node: network number or section
<null path>                                  root summary "Compiling finished (errors: n; warnings: m)"
```

Observed facts:

- The object label is `Name (<kind><number>)` for blocks and `Name (UDT)` for types.
- The object node itself can carry the target's own message (`The data type was successfully
updated.`, `Block was successfully compiled.`). Ownership must therefore include the object node,
  not only its subtree.
- `Path` can be `null`: the root summary node and `No block was compiled. All blocks are
up-to-date.`. It can also be empty: under the safety `Consistency check` node.
- An object node can appear twice under the same parent (a library-protected FB repeated).
- A whole-PLC compile adds depth-1 nodes `Safety` and `Consistency check`. The F-PLC compiled
  without a safety logon (no safety password set).
- Category texts (`Program blocks`, `PLC data types`) and descriptions are UI-language text. Group
  and object names are project data.
- No temporary external-source names appeared in any path. The probe deleted each source before
  compiling.

### P2: type update with an unrelated broken block (decides PR A success path)

| Route                              | After import: `IsConsistent` / XML export / source export | Whole-PLC compile             | After compile: `IsConsistent` / XML export / source export |
| ---------------------------------- | --------------------------------------------------------- | ----------------------------- | ---------------------------------------------------------- |
| XML re-import (Override)           | false / **refused** / ok                                  | `Error`, 2 errors (unrelated) | true / ok / ok                                             |
| Source generation (comment change) | false / **refused** / ok (new content)                    | `Error`, 2 errors (unrelated) | true / ok / ok                                             |

The whole-PLC compile reports `Error`, yet it compiles the type (`ZZ_ProbeUdt (UDT)`:
`The data type was successfully updated.`, state `Success`) and makes it exportable. The type's own
success is visible in the same tree as the unrelated errors. **This confirms the PR A design:**
compile result ≠ type-update success.

### P3: export without any compile

- A UDT generated from source, a UDT re-imported from XML and a UDT updated by source are each
  inconsistent immediately after the native call.
- `PlcType.Export` (XML) refuses all three: `EngineeringTargetInvocationException`, "Inconsistent
  blocks and PLC data types (UDT) cannot be exported."
- `GenerateSource` (source format) **succeeds** while the type is inconsistent and already returns
  the new content.

So a compile is required before an XML-format verification export. A source-format export needs
none. D1 keeps the compile anyway.

### P4: size and timing

| Compile                                     | Rows (all nodes) | Errors | Raw dump   | Time        |
| ------------------------------------------- | ---------------- | ------ | ---------- | ----------- |
| Whole PLC, first compile after open (clean) | 22               | 0      | 4.3 KB     | 16.1 s      |
| Whole PLC, broken (incremental)             | 17               | 2      | 3.1 KB     | 0.87 s      |
| Whole PLC after a type update (incremental) | 20               | 2      | 3.7 KB     | 0.59–0.70 s |
| Block scope (broken FC / valid FB)          | 7 / 6            | 1 / 0  | 1.2 KB     | 0.18–0.19 s |
| Type scope (broken / valid UDT)             | 7 / 6            | 1 / 0  | 1.2–1.3 KB | 0.12–0.16 s |
| Block-group scope                           | 7                | 1      | 1.3 KB     | 0.37 s      |

- One error costs about 6–7 rows: the ancestors plus the message node.
- The whole-PLC broken report needed 481 characters of description and path text.
- The longest description observed was 139 characters.
- The current import-outcome caps are 20 rows and 1,024 diagnostic characters in total. They would
  hold this small fixture but not a realistic whole-PLC report with informational rows.

## Implications for the approved spec

1. **PR A: unchanged, confirmed.** Keep the whole-PLC compile (D1), never gate on its state, always
   attempt the final read. One addition: the final read must use the import format. An XML read is
   meaningful only after the compile; a source read succeeds even without one, so a source-format
   read alone does not prove the type compiled.
2. **PR B: owner rule.** Match the target structurally:
   - root PLC node, then any category node, then the target's exact user-group chain, then an
     object node whose label is the target name followed by ` (`;
   - include that node and its subtree;
   - never match category text, which is UI-language dependent.

   Blocks and types are split by their label suffix (`(FCn)`/`(FBn)`/`(DBn)`… vs `(UDT)`).

3. **PR B: rows.** Container nodes with empty descriptions carry no information once each row has
   an owner and the object label. Drop them from the outcome rows; that is the cheapest bound. Rank
   rows: target errors and warnings, then other errors and warnings, then target information, then
   everything else. Cap by the effective item budget instead of the fixed 20/1,024. Treat a null
   `Path` as valid.
4. **PR B: redaction.** No temporary-source names appeared in compile paths. The sanitizer remains
   as defence-in-depth for local or UNC paths and `tia-mcp-` names.

## Not covered

- A non-English Portal UI: are the label suffixes `(UDT)`/`(FC1)` localized?
- A password-protected safety program.
- An unqualified selector compiling several PLCs.
- Generation that fails with `KeepOnError`.
- A type change that breaks a dependent block's interface.
- Whether the worker deletes its temporary external source before compiling. This needs checking in
  `BlockImporter`/`PlcTypeImporter` code, not by a probe.
