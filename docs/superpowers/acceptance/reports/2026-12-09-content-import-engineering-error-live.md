# Content-import native rejections carry `engineeringError`: live acceptance, 2026-12-09

## Scope

- TIA Portal V21 with a disposable standalone project that the owner opened in a UI Portal.
- A locally built server from branch `fix/content-import-engineering-error`, built against the
  installed V21 assemblies and run in read-write mode. A minimal stdio MCP client drove it.
- One existing SCL FC on an F-capable S7-1500 PLC. Every call bound by exact project path.
- The project was never saved; the owner closed it without saving.

## Results

| Case                                               | Native result                                          | Item                          | `engineeringError`                                                            | `importOutcome`                                                                                                                                         | Content afterwards  |
| -------------------------------------------------- | ------------------------------------------------------ | ----------------------------- | ----------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------- | ------------------- |
| XML, unsupported `ProgrammingLanguage` value       | `PlcBlockComposition.Import` threw                     | failed `engineering_rejected` | `EngineeringTargetInvocationException`, Portal's attribute-validation message | `importStage:"unknown"`, `importResultState:"unavailable"`, `compileStage:"unavailable"`, final read succeeded, `temporarySourceState:"not_applicable"` | hash unchanged      |
| Source, unterminated (`END_FUNCTION` removed)      | `GenerateBlocksFromSource` threw                       | failed `engineering_rejected` | `EngineeringTargetInvocationException`, "Unexpected file end."                | as above, `temporarySourceState:"removed"`                                                                                                              | hash unchanged      |
| Source, invalid section keyword                    | `GenerateBlocksFromSource` threw                       | failed `engineering_rejected` | `EngineeringTargetInvocationException`, eight row-numbered generation errors  | as above, `temporarySourceState:"removed"`                                                                                                              | hash unchanged      |
| Source, statement-level SCL syntax error (control) | generation **returned**; the block became inconsistent | succeeded                     | none                                                                          | `completed`/`success`, `compileStage:"failed"`, every compiler message `"Compiler diagnostic omitted."`                                                 | changed (not saved) |

- In every failed case `error.message` stayed the fixed summary ("Block import did not complete." /
  "Block source generation did not complete.").
- Verification reported the current content hash for each failed item. The read-back matched the
  pre-call document for every rejection.

## Observations

- Source generation tolerates statement-level SCL errors: it generates an inconsistent block, and
  the import succeeds with compile errors. Only structural errors in the source are refused. So a
  syntax error in SCL logic reaches the caller as a successful import with `compileStage:"failed"`,
  which is exactly the case where #268's omitted diagnostics hurt.
- The Siemens generation message names the temporary external source (`<block>_tiamcp_<8 hex>`).
  It contains no file-system path. `engineeringError` is verbatim by contract, so the name is
  delivered as is.
- Failed calls took 54–107 s end to end, and the successful source import took 107 s, including
  the whole-PLC compile and verification reads. Timing was not the subject of this run.

## Not covered

- A rejection of an XML document that passes schema validation but fails semantically.
- Library-instance blocks, and Portal loss during an import.
