# Writing PLC types and groups with slashes in their names (#291)

## Setup

The Debug build of `e92e9606` ran through the public MCP stdio tools in read-write mode on TIA
Portal V21.1, build `2101.0.147.1`, with the installed V21 API assemblies. The server bound by
project path and process ID to an already open UI project. The project name is withheld.

The test used the S7-1500 named `PLC/SlashTest`. Before creating anything, it checked that the
fixture prefix was unused, browsed the PLC subtree and read the four existing types as source.
The [earlier read report](2026-12-25-issue-291-type-path-slash-live.md) covers the original read fix.

## Observations

The following paths are relative to `PLC%2FSlashTest/Types/`. Each new type had a distinct Bool
member. The declarations used the actual names in the second column.

| Path | Type name | Initial member |
| --- | --- | --- |
| `ZZ291_K73A%2FZZ291_K73B` | `ZZ291_K73A/ZZ291_K73B` | `SlashInitial` |
| `ZZ291_K73A/ZZ291_K73B` | `ZZ291_K73B` in folder `ZZ291_K73A` | `InFolder` |
| `ZZ291_K73A%252FZZ291_K73B` | `ZZ291_K73A%2FZZ291_K73B` | `LiteralInitial` |
| `ZZ291_K73G%2FX/ZZ291_K73Xml%2FX` | `ZZ291_K73Xml/X` in folder `ZZ291_K73G/X` | `XmlInitial` |

- `create_type_group` previewed and created `ZZ291_K73G/X`. Its target had a raw name and
  an escaped path. A second preview and apply created the ordinary folder and the first two
  source types in caller order. A separate source create added the literal `%2F` type.
  Fresh source reads found the three expected members.
- `update_type_content` previewed and applied a source edit using lowercase `%2f` in the leaf.
  A fresh read found `SlashChanged` and matched the verification hash. Reusing the earlier hash
  failed with `state_changed`, `importStage: not_started` and `targetMutationCommitted: false`.
  The updated source hash stayed unchanged.
- `create_type` imported the fourth type from an edited SimaticML export of the first.
  The result carried the name `ZZ291_K73Xml/X` and the escaped path shown above.
  An XML update changed the member to `XmlChanged`. The verification hash matched a fresh
  XML read, and a source read also showed the new member.
- All four creates and both updates reported successful compile and final read stages.
- The `delete_type_group` preview listed just
  `PLC%2FSlashTest/Types/ZZ291_K73G%2FX/ZZ291_K73Xml%2FX` in `removes.types`.
  After apply, a fresh read of that path returned `target_not_found`.
- The `delete_type` preview for the first type reported complete usage evidence with zero users.
  After deletion, its path returned `target_not_found`. The nested type and the literal `%2F`
  type still had their original source hashes. Deleting the literal type and the ordinary folder
  removed the remaining fixtures. Both paths then returned `target_not_found`.

## Final build check

After the host change to preserve spaces in resolved names, build `2811ff9d` created
`ZZ291_K74Set/1` using the short group path and lowercase `%2f`. The same call created
`ZZ291_K74T/%25` inside it. A fresh source read matched the verification hash and found the
expected member. The group deletion preview returned
`PLC%2FSlashTest/Types/ZZ291_K74Set%2F1/ZZ291_K74T%2F%2525`. The group was then deleted.
The surrounding-space cases themselves were exercised in offline tests only.

## Cleanup and limits

The final PLC subtree matched all 20 original nodes. The four pre-existing types had the same
source hashes as before the run. Portal's modified flag changed from false to true. The session
was left open and unsaved. No download or PLC control was performed.

The run covered standalone test types on V21.1. It did not qualify V21, software units,
library-linked instances, block paths or VCI filenames.
