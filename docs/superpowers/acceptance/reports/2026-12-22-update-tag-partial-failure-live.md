# Failed `update_tag` read-back live verification

When TIA Portal rejected an `update_tag` partway, `plc_write` reported which requested properties
had already changed. In every failed case the reported values matched a separate
`list_tag_tables` read. An unsupported external-access flag was not reproduced: the
S7-1500 PLC used for the test accepted all three flags.

## Setup

- TIA Portal V21, build `2100.0.121.1`, with a user interface. A disposable project copy (name
  withheld) that already had unsaved changes. All writes went to one scratch tag table in an
  S7-1500 PLC.
- Installed global tool `4.7.1-local.49.g504dc1f0`, built from commit `504dc1f0`, in `full` mode.
  `plc_write` contract `3.1`.

## Failed updates

Each update requested the properties in the order the worker sets them. `applied` and `mismatch`
are the `kind` values in `tagStateDifferences`.

| Case                                                       | Native refusal                                                   | `applied`             | `mismatch`                   |
| ---------------------------------------------------------- | ---------------------------------------------------------------- | --------------------- | ---------------------------- |
| Rename, `Byte` to `Word`, address with a control character | `set_LogicalAddress`, `engineering_rejected`                     | `newName`, `dataType` | `logicalAddress`             |
| Rename, data type with a control character, new address    | `set_DataTypeName`, `engineering_rejected`                       | `newName`             | `dataType`, `logicalAddress` |
| Rename to 177 characters, new data type                    | `set_Name`, `engineering_rejected`                               | none                  | `newName`, `dataType`        |
| Rename to a name held in the same table, new data type     | none; the worker's name check failed with `postcondition_failed` | none                  | `newName`, `dataType`        |

Portal's message stayed in `failure.engineeringError` for the three native refusals. Every failed
item had one `tagState` check, and root `success` was `false`.

## Several items in one call

A call created a tag, updated it and then created another tag. The update renamed the tag and
changed its type before Portal refused the address.

- The first creation was `superseded`, and its message pointed to the failed update for the final state.
- The failed update listed `newName` and `dataType` as `applied`, and `logicalAddress` and
  `externalWritable` as `mismatch`.
- The last creation was skipped, and its tag was absent from the following read.

## Values Portal accepted

These requests did not fail, so they cannot be used to provoke a partial update:

- An unknown data type name and the address `%QQ9999999.9` were stored as given. An address ending
  in `<>` was also stored.
- Setting `externalAccessible` to `false` on a `Timer` tag, followed by `externalWritable` set to
  `true`, succeeded with `externalAccessible` read back as `true`.
- Setting `externalAccessible` to `false` without requesting the other two flags also turned off `externalVisible` and
  `externalWritable`. The check reported both as `unrequestedChange`.

## Not covered live

- An external-access flag that the tag does not support. This probably needs another controller
  type. None was added for the test, because the server cannot delete a device again.
- A read failure before the update or after the refusal, and Portal loss during the update.
  `PlcWriteExecutionEvidenceTests` covers these cases.

## Restoration

The scratch table was deleted. A final `list_tag_tables` read of the PLC matched the inventory taken
before the test. The project was neither saved nor closed.
