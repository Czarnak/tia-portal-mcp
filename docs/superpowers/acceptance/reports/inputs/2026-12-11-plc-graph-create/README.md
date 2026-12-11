Raw output of the `scripts/probes/plc-graph-create/` helper (commit `14d9b67d` and later) for
[GRAPH create_block](../../2026-12-11-graph-create-block-live.md). Every journal is the helper's
unchanged stdout: direct Openness calls, native returns and exceptions, fresh postconditions,
diagnostic compiles and cleanup, with no MCP envelope. The project path appears only as a SHA-256.

| File | Contents |
| --- | --- |
| `p260-software-plc-journal.jsonl` | P1 `CreateFB(…, GRAPH)` and P3 pre-fix generator import on `Software_PLC` |
| `p260-r1-swplc-same-journal.jsonl`, `-r2-plc1-cross-`, `-r3-plc1-same-` | P2 imports of a renamed UI-created GRAPH FB export: same CPU, cross-CPU, same CPU |
| `p260-r4-*-journal.jsonl` | the aborted run: variant a, then a fatal parse error on a malformed prepared input before cleanup |
| `p260-r5-*-journal.jsonl` | P4 variants a–e on both PLCs |
| `p260-r6-*-journal.jsonl` | P4 variant f on both PLCs |
| `p260-r7-fixture-*-journal.jsonl` | P4 production template imported twice on each PLC |
| `ui-created-graph-fb-export.xml` | the owner's UI-created GRAPH FB as exported by Portal (template source) |
| `p3-generator-graph-fb.xml` | the pre-fix generator document submitted in P3 |
| `variant-*.xml` (no `after-compile`) | the submitted P4 variant documents, before the helper set the owned name |
| `variant-a-after-compile-*.xml`, `variant-f-after-compile-Software_PLC.xml`, `fixture-after-compile-Software_PLC.xml` | Portal exports of the imported blocks after their diagnostic compile |
