<!--
PR title: use a conventional commit, for example `feat(network): add subnet rename`.
Types and scopes are listed in CONTRIBUTING.md.

Tick every box that is true. In "Contract and write-safety impact", delete the items
that do not apply instead of leaving them unticked.
-->

## Summary

<!-- What changed and why. Describe the design here; cite working files as commit SHAs, they are deleted before merge. -->

## Related issue

<!-- `Closes #123` closes the issue when this PR merges; `Refs #123` only links it. -->

## Type of change

- [ ] `feat`: new feature
- [ ] `fix`: bug fix
- [ ] `refactor`: restructuring without behavior change
- [ ] `perf`: performance improvement
- [ ] `test`: test-only change
- [ ] `docs`: documentation only
- [ ] `build`: .NET SDK, project files, or packaging
- [ ] `ci`: GitHub Actions workflows
- [ ] `chore`: other maintenance
- [ ] **Breaking change**: changes a tool's input or output contract or the CLI behavior (migration notes are in the Summary)

## Components touched

- [ ] Host (`TiaMcpServer/`)
- [ ] Contracts (`TiaMcpServer.Contracts/`)
- [ ] Openness worker (`TiaMcpServer.OpennessWorker/`)
- [ ] Tests or FakeWorker (`TiaMcpServer.Tests/`, `TiaMcpServer.FakeWorker/`)
- [ ] Documentation (`docs/`, root `*.md`)
- [ ] CI, packaging, or scripts (`.github/`, `scripts/`, project files)

## Verification

- [ ] `dotnet build TiaMcpServer.slnx -m:1 /p:UseTiaPortalReferenceStubs=true` succeeds
- [ ] `dotnet test TiaMcpServer.Tests` passes locally
- [ ] New or changed behavior is covered by tests (xUnit, hand-written fakes, `{ClassUnderTest}Tests.cs`)

Live TIA Portal check (tick one; the first is required when the Openness worker is touched, unless the maintainer verifies instead):

- [ ] Tested against a real TIA Portal installation. Version and update level: <!-- e.g. V21 Update 1, or V21.1 -->. Portal build: <!-- file version of Siemens.Automation.Portal.exe -->. Acceptance report: <!-- path or n/a -->
- [ ] Stub build only; the maintainer verifies on a real installation before merge
- [ ] Not applicable; no runtime behavior change (docs, CI, or tests only)

## Contract and write-safety impact

<!-- Delete the items that do not apply. -->

- [ ] No change to any MCP tool's input schema, output schema, or response shape
- [ ] Tool contract changed: migration notes are in the Summary and the matching `docs/SupportedOperations/` page is updated
- [ ] Write path touched: it runs through the guarded write pipeline (validate, verified binding, plan, guards, `dryRun`, mutate, verify, audit) under one pinned binding lease, with no token
- [ ] Write path touched: every entered call still appends exactly one audit v2 record
- [ ] Read-only mode still exposes only the observation tools; no new write capability leaks into it
- [ ] New worker method: added to the dispatch in `TiaMcpServer.OpennessWorker/Program.cs` and registered in its domain catalog and invoker
- [ ] Structured JSON tool: built on `StructuredToolResult` / `StructuredOperationBatch`; `content` and `structuredContent` come from one `CanonicalJson.Serialize` call; worker payloads are typed; no nested JSON strings
- [ ] No `Siemens.Engineering*.dll` added to the repository or the package

## Documentation

- [ ] User-visible changes are documented (`docs/guides/`, `docs/SupportedOperations/`)
- [ ] Every new file under `docs/` is reachable from `docs/README.md`
- [ ] No plan, spec or evidence file is left under `docs/superpowers/{plans,specs,evidence}/` (pruned in the last commit; raw Openness evidence promoted to `acceptance/reports/inputs/`)
- [ ] A lasting decision is recorded as an ADR in `docs/adr/` (or: none)
- [ ] Links added to `README.md` are absolute `https://github.com/Czarnak/tia-portal-mcp/blob/main/...` URLs
- [ ] `docs/ARCHITECTURE.md` is updated if the design changed, and open follow-ups are recorded in `docs/IMPROVEMENT_LOG.md`

## Notes for the reviewer

<!-- Risky parts, anything you are unsure about, and follow-ups deliberately left out of this PR. -->
