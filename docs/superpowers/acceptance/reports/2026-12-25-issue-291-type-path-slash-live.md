# Slash in PLC type names live verification (issue #291)

`plc_read` `get_type_content` read PLC data types named `A/B` and `C/D` through `%2F` in `typePath`,
as `source` and as `xml`, in the types root and in a folder. The type `B` in the folder `A` stayed
separately addressable.

## Setup

- TIA Portal V21.1, build `2101.0.147.1`, with a user interface. A disposable project copy (name withheld), never saved.
- Debug build of commit `96281a8a` against the installed V21.1 assemblies, run from the checkout.
- The project had no type with `/` or `%` in its name. It had an S7-1500 PLC named `PLC/SlashTest`
  without types. A one-off Openness program imported three types into it with
  `Types.Import(file, ImportOptions.None)`: `A/B` in the root, `C/D` in `SlashFolder` and `B` in `A`.
  Each type has one member with a unique name, which identifies the type in the results.

## Slash names

The PLC segment is `PLC%2FSlashTest` in every path.

| `typePath` after the PLC     | `source`                          | `xml`                       |
| ---------------------------- | --------------------------------- | --------------------------- |
| `Types/A%2FB`                | type `A/B`                        | type `A/B`                  |
| `Types/a%2fb`                | type `A/B`                        | only tried before compiling |
| `Types/SlashFolder/C%2FD`    | type `C/D`                        | type `C/D`                  |
| `Types/A/B`                  | type `B` in the folder `A`        | type `B`                    |
| `Types/SlashFolder/C/D`      | `target_not_found`: no folder `C` | not run                     |
| `Types/C%2FD` (wrong folder) | `target_not_found`                | not run                     |

The freshly imported types were inconsistent. Portal generated their source, but refused the XML
export ("Inconsistent blocks and PLC data types (UDT) cannot be exported",
`worker_operation_failed`). The `xml` column was read after `compile_check` on `PLC/SlashTest`, which
finished with `Success`.

## Other paths

- Four reads of ordinary types succeeded: `source` and `xml`, in the root and in a folder. So did
  `source` reads of 10 more ordinary types from two PLCs.
- `UDT%2FGeneral%2F<name>` was read as one name, not as folders: `target_not_found`.
- `Nope%252FType` was looked up as the literal name `Nope%2FType`, and `Nope%41` as `Nope%41`.
- `PLC/SlashTest/Types/<name>` without the escape was a `validation_error`.
- `plc_write` dry runs of `create_type`, `delete_type` and `create_type_group` with an escaped path were
  rejected as `validation_error`.

## Not covered

- Reading a type whose name contains a literal `%2F` or `%25`, and `withDependencies`.
- Native source create, update, delete and group creation with `/` in the name.
- TIA Portal V21.
