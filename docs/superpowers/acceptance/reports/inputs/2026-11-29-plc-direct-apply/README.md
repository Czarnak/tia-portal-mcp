# PLC direct apply: selected native observations and submitted fixture inputs

[Report](../../2026-11-29-plc-direct-apply-live-verification.md)

Partial selected native helper observations and four exact submitted test-fixture content values. This directory contains no MCP response/audit trace, timing output, cleanup/restoration dump or unrelated inventory.

- `selected-native-observations.json` selects preparation and inspection observations for five test-owned cases. Fields are selected unchanged; private host paths and export-file locators are omitted. Its source journal prefix hash, byte length, row numbers, response IDs and row hashes identify provenance without retaining the source journal.
- `manifest.json` fingerprints retained files and identifies each submitted content value and private source artifact by role. It records equality with the request spec and the helper-payload line-ending conversion.
- `type-xml.xml`, `type-source.udt`, `linked-fb.xml` and `partial-fc.scl` reproduce the actual submitted content as UTF-8 without BOM with LF endings. They contain fixture names only and have no redaction or further normalization. The original helper payloads had CRLF endings and therefore different byte hashes.

The helper's `candidateAttempted` flag describes only its own mutation path. Preparation and subsequent inspection do not establish the separate MCP call's native return, exception, dispatch or success. Consult the report for the independently audited MCP outcomes. Presence, content, library linkage and native outcome remain separate claims; differing export hashes do not establish a requested semantic change or total zero change.

The selected cases are plain UDT XML and source replacement, committed linked FB XML replacement, InWork FC source refusal observation, and InWork FB delete refusal observation. Target paths are engineering-relative test-owned paths. No complete original project or global-library inventory is retained.

Reusable native helper source is linked from [scripts/probes/plc-native-write-behavior](../../../../../../scripts/probes/plc-native-write-behavior/README.md).
