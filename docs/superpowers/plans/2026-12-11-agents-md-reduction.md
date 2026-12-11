# AGENTS.md Reduction Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Cut `AGENTS.md` from ~55 KB (354 lines) to about 13 KB by keeping only rules that agents need before they write code, and replacing the per-domain contracts with links.

**Architecture:** Documentation-only change, plus an informational size warning in `scripts/verify-docs.py`.
First, every fact that would be deleted is checked against the domain references, and any fact found only in `AGENTS.md` is moved there.
Then `AGENTS.md` is replaced with the draft in Appendix A, and inbound links are corrected.

**Tech Stack:** Markdown, Python 3 standard library (`scripts/verify-docs.py`, `unittest`).

**Spec:** No separate spec. The decisions come from the analysis in this session (2026-12-11) and are listed in Global Constraints.

## Global Constraints

- Audience: coding agents only. People are pointed at `docs/ARCHITECTURE.md` and `docs/development/`.
- No contract versions, tool counts, size limits, error-code inventories or dated history in `AGENTS.md`. Link to the domain reference instead.
- `AGENTS.md` gets the anti-growth rule (Appendix A, section "Keeping this file short").
- Target size: at most 14 KB after the rewrite (the Appendix A draft is about 13.5 KB; the verbatim "Plans, specs and evidence" section alone is about 1.4 KB). The size guard (Task 4) is informational only: a warning above 16 KB (bytes, UTF-8), never an error or a failing exit code.
- No fact is lost. A fact removed from `AGENTS.md` either already exists in `docs/ARCHITECTURE.md`, `docs/SupportedOperations/*` or `docs/adr/*`, or is moved there in Task 1.
- Keep the heading `## Plans, specs and evidence (lifecycle)` word for word. `docs/superpowers/README.md` refers to it by name, and it overrides the superpowers skills' default locations.
- Keep the guard-policy paragraph (ADR-0021) in `AGENTS.md`. Agents must read it before writing guards.
- Edit no acceptance report under `docs/superpowers/acceptance/reports/`. They are dated records.
- Commit messages: short one-liners.
- Run `python3 -I scripts/verify-docs.py --archive-tag docs-archive-2026-10-30` before every push.
- Do not push until the user has approved the plan.

## Review Focus

1. **A rule that existed only in `AGENTS.md` and is deleted without being moved.** Expected: Task 1's inventory has a row for every deleted paragraph, and each row names where the fact lives now.
2. **An inbound link that now points at removed content.** For example, a report or README saying "see AGENTS.md (Portal loss)". Expected: Task 3 lists every inbound reference, and each is either kept accurate or repointed.
3. **A per-domain link to a section that doesn't exist.** Expected: every link and anchor in the new file resolves (`verify-docs.py` checks files; Task 2 Step 3 checks anchors).
4. **A contract version left in the new file.** Expected: Task 2 Step 4's grep finds none.
5. **The size guard misjudging non-ASCII text (`→`, `—`), or failing CI.** Expected: the guard counts UTF-8 bytes, its test uses a non-ASCII fixture, and an oversized file adds a warning with exit code 0.

---

### Task 1: Inventory removed facts and move AGENTS-only facts

**Files:**
- Create: `docs/superpowers/evidence/2026-12-11-agents-md-reduction/inventory.md` (transient, pruned in Task 5)
- Modify (only if the inventory finds gaps): `docs/ARCHITECTURE.md`, `docs/SupportedOperations/<DOMAIN>_OPERATIONS_SUMMARY.md`

**Interfaces:**
- Produces: `inventory.md`, a table with columns `# | AGENTS.md paragraph (first words) | Fact | Found in (path#anchor) | Action`. `Action` is `kept-in-AGENTS`, `already-documented` or `moved`.

Paragraphs to inventory, in the order they appear in the current `AGENTS.md`:

| Current section | Paragraph | Expected home |
|---|---|---|
| Project overview | whole paragraph | README.md "Tools", ARCHITECTURE §2–3 |
| Two-process | worker timeout bullet | ARCHITECTURE §6, `docs/guides/troubleshooting.md` |
| Multiuser | all three paragraphs | MULTIUSER_OPERATIONS_SUMMARY, ARCHITECTURE §5 |
| Write safety model | access tiers paragraph | ARCHITECTURE §2–4, ADR-0007, ADR-0018 |
| Write safety model | PLC writes, patch invariants, library instances, read-back | PLC_OPERATIONS_SUMMARY, ARCHITECTURE §8, ADR-0023/0029/0030 |
| Write safety model | Network writes, the Network contract paragraph, envelope-outcome paragraph | NETWORK_OPERATIONS_SUMMARY, ARCHITECTURE §7a, ADR-0024 |
| Write safety model | Lifecycle writes | PROJECT_OPERATIONS_SUMMARY, ADR-0027 |
| Write safety model | HMI writes | HMI_OPERATIONS_SUMMARY, ADR-0025 |
| Write safety model | VCI | VCI_OPERATIONS_SUMMARY, ADR-0026 |
| Write safety model | lease, canonical document, audit, removed switch, doctor, Portal loss, preview references | ARCHITECTURE §6/§8, ADR-0011, ADR-0028, guides |
| Write safety model | failure categories paragraph | ARCHITECTURE §6, ADR-0029, ADR-0030 |
| Write safety model | budgets and write admission | ARCHITECTURE §7a, `docs/guides/mcp-client-configuration.md` |
| Key conventions | HMI worker methods, Library reads/writes/lifecycle/types/metadata | HMI and LIBRARY summaries, ADR-0015/0016/0017/0019 |

- [ ] **Step 1: Fill the inventory table.** Use one row per distinct fact, not per sentence. For each, search with `grep -rnF "<distinctive term>" docs README.md`, ignoring `docs/superpowers/`, and record the first authoritative hit (prefer SupportedOperations, then ARCHITECTURE, then ADR).
- [ ] **Step 2: Mark rows that Appendix A keeps** as `kept-in-AGENTS` (for example `object.Equals`, `WindowsPath`, failure classified by type).
- [ ] **Step 3: For each row with no hit,** add the fact to its expected home in the existing style of that document, and mark the row `moved`.
- [ ] **Step 4: Record contradictions you find** (for example `AGENTS.md` says Library write contract `2.0`, while the code and LIBRARY_OPERATIONS_SUMMARY say `2.1`). The reference that agrees with the code wins. Log the contradiction in the table and do not copy the stale value anywhere.
- [ ] **Step 5: Verify.** Run `grep -c "| *$" docs/superpowers/evidence/2026-12-11-agents-md-reduction/inventory.md`. Expected: `0`, meaning no row has an empty `Action` cell. Then run `python3 -I scripts/verify-docs.py --archive-tag docs-archive-2026-10-30`. Expected: `0 error(s)`; the transient-file warnings are fine.
- [ ] **Step 6: Commit.**

```bash
git add docs/superpowers/evidence/2026-12-11-agents-md-reduction docs/ARCHITECTURE.md docs/SupportedOperations
git commit -m "docs: move AGENTS-only facts to references"
```

### Task 2: Replace AGENTS.md with the reduced version

**Files:**
- Modify: `AGENTS.md` (full replacement)

**Interfaces:**
- Consumes: `inventory.md` from Task 1. Every `kept-in-AGENTS` row must appear in the new file.
- Produces: the new `AGENTS.md`, whose section headings are listed in Appendix A.

- [ ] **Step 1: Replace `AGENTS.md` with Appendix A.** Wording may be tightened, but no rule may be dropped and no contract detail added.
- [ ] **Step 2: Verify the size.** Run `wc -c AGENTS.md`. Expected: ≤ 14336.
- [ ] **Step 3: Verify the links and anchors.** Run `python3 -I scripts/verify-docs.py --archive-tag docs-archive-2026-10-30`. Expected: `0 error(s)`. Then, for each `#anchor` link in `AGENTS.md`, confirm the target heading exists with `grep -n "^#.*<heading text>" <file>`.
- [ ] **Step 4: Verify no versions or history remain.** Run `grep -nE 'contract(Version)? *`?[0-9]+\.[0-9]|[0-9]+ tools|was removed|retired' AGENTS.md`. Expected: no output, except the single line forbidding tokens and snapshot readers (allowed wording: "Do not reintroduce").
- [ ] **Step 5: Verify every kept rule is present.** For each `kept-in-AGENTS` row in the inventory, `grep -nF "<key term>" AGENTS.md` must match.
- [ ] **Step 6: Commit.**

```bash
git add AGENTS.md
git commit -m "docs: reduce AGENTS.md to agent rules and links"
```

### Task 3: Repoint inbound references

**Files:**
- Modify: `README.md:250`
- Modify: `README.md` `hmi_write` bullet (write contract `2.0` → `3.0`; code: `TiaMcpServer/Hmi/HmiWriteModels.cs:10`, reference: HMI_OPERATIONS_SUMMARY line 273)
- Modify: `scripts/probes/plc-native-write-behavior/README.md:10`
- Check, no change expected: `docs/README.md:40`, `docs/superpowers/README.md:7`, `docs/development/codebase-review.md:8,90,96`
- Leave unchanged (dated records): `docs/superpowers/acceptance/reports/2026-10-20-b16-q3-worker-portal-loss-live-verification.md:8`, `docs/superpowers/acceptance/reports/2026-11-09-library-metadata-pr-b-live-verification.md:33`, `docs/superpowers/acceptance/reports/inputs/2026-11-28-plc-native-write-behavior/README.md:17`

- [ ] **Step 1: Update `README.md:250`.** Replace "For architecture and build reference, see AGENTS.md" with: `For architecture, see [ARCHITECTURE.md](https://github.com/Czarnak/tia-portal-mcp/blob/main/docs/ARCHITECTURE.md); for building, see [Building](https://github.com/Czarnak/tia-portal-mcp/blob/main/docs/development/building.md). Agent instructions are in [AGENTS.md](https://github.com/Czarnak/tia-portal-mcp/blob/main/AGENTS.md).` The links stay absolute because `README.md` is also the NuGet readme.
- [ ] **Step 2: Update the probes README line.** Change it to `The repository-wide guard policy is [ADR-0021](../../../docs/adr/0021-native-evidence-before-write-guards.md), summarized in [AGENTS.md](../../../AGENTS.md).`
- [ ] **Step 2a: Fix the README HMI contract drift.** In the `hmi_write` bullet, replace ``with write contract `2.0` `` with ``with write contract `3.0` ``. Verify: `grep -n 'hmi_write' README.md | grep -c "contract \`2.0\`"` prints `0`.
- [ ] **Step 3: Confirm the unchanged references.** Run `grep -n "Plans, specs and evidence" AGENTS.md docs/superpowers/README.md`. Expected: one hit in each. `docs/README.md:40` still says "Agent-facing build and convention reference", which stays accurate.
- [ ] **Step 4: Verify.** Run `python3 -I scripts/verify-docs.py --archive-tag docs-archive-2026-10-30`. Expected: `0 error(s)`.
- [ ] **Step 5: Commit.**

```bash
git add README.md scripts/probes/plc-native-write-behavior/README.md
git commit -m "docs: repoint AGENTS.md links and fix HMI contract in README"
```

### Task 4: Informational size warning for AGENTS.md

**Files:**
- Modify: `scripts/verify-docs.py` (docstring, constants, `check()`)
- Test: `scripts/tests/test_verify_docs.py`

**Interfaces:**
- Produces: constant `AGENTS_MAX_BYTES = 16384` and constant `AGENTS = "AGENTS.md"` in `scripts/verify-docs.py`. `check(repo, archive_tag, fail_on_transient)` keeps its signature and appends `f"{AGENTS}: {size} bytes exceeds {AGENTS_MAX_BYTES}; move contract detail to docs/"` to `warnings` (never `errors`) when the file is larger; the exit code is unchanged. A missing `AGENTS.md` is not an error, so the existing test fixtures stay valid.

- [ ] **Step 1: Write the failing tests** in the existing `unittest` class, using its temporary-repository fixture helpers:
  - `test_oversized_agents_file_is_an_error`: write an `AGENTS.md` of `"é" * 8193` (16,386 UTF-8 bytes but only 8,193 characters). Assert that one warning contains `"AGENTS.md: 16386 bytes exceeds 16384"` and that no error mentions `AGENTS.md`.
  - `test_agents_file_at_limit_is_accepted`: write exactly 16384 ASCII bytes. Assert no warning or error mentions `AGENTS.md`.
- [ ] **Step 2: Run the tests and see them fail.** Run `python3 -I scripts/tests/test_verify_docs.py`. Expected: `test_oversized_agents_file_is_an_error` fails.
- [ ] **Step 3: Implement the check** in `check()`: `os.path.getsize(os.path.join(repo, AGENTS))` if the file exists. Add one docstring line describing the check.
- [ ] **Step 4: Run the tests and see them pass.** Run `python3 -I scripts/tests/test_verify_docs.py`, then `python3 -I scripts/verify-docs.py --archive-tag docs-archive-2026-10-30`. Expected: all tests `OK`, `0 error(s)`.
- [ ] **Step 5: Commit.**

```bash
git add scripts/verify-docs.py scripts/tests/test_verify_docs.py
git commit -m "docs: warn when AGENTS.md exceeds 16 KB"
```

### Task 5: Prune working files (final commit before merge)

- [ ] **Step 1: Move nothing.** The inventory is transient: its lasting content went into the references in Task 1.
- [ ] **Step 2: Delete this plan and its evidence directory.** Run `git rm -r docs/superpowers/plans/2026-12-11-agents-md-reduction.md docs/superpowers/evidence/2026-12-11-agents-md-reduction`.
- [ ] **Step 3: Verify.** Run `python3 -I scripts/verify-docs.py --archive-tag docs-archive-2026-10-30 --fail-on-transient`. Expected: `0 error(s), 0 warning(s)`.
- [ ] **Step 4: Commit.** Run `git commit -m "docs: prune working files"`.

---

## Out of scope

- None. The README `hmi_write` contract drift (`2.0` vs `3.0`) is fixed in Task 3 Step 2a, at the user's request.

---

## Appendix A: Draft of the new AGENTS.md

````markdown
# Agent instructions

Rules for coding agents in this repository. This file holds only what an agent must know before
changing code. Per-operation contracts live in the domain references linked below.

## Keeping this file short

- Add a rule here only if it cannot be learned from the code or a linked document, and breaking
  it fails silently or breaks CI.
- Do not add per-operation contracts, contract versions, tool counts, limits, error-code lists or
  history. Put behavior in `docs/SupportedOperations/` or `docs/ARCHITECTURE.md`, and decisions in
  `docs/adr/`. When a new domain appears, add one row to the domain table below.
- `scripts/verify-docs.py` warns when this file exceeds 16 KB. Treat the warning as a prompt to move detail out.

## Project overview

MCP server for Siemens TIA Portal V21. Windows-only at runtime, and Openness must be enabled.
Three access modes: `read-only` (startup and installer default), `read-write` (in-project edits,
compile, lifecycle with one confirmation per lifecycle call) and `full` (same tools, lifecycle
without server prompts). See [ARCHITECTURE §2–4](docs/ARCHITECTURE.md).

## Two-process architecture (critical)

The host (`TiaMcpServer`, net10.0) and the worker (`TiaMcpServer.OpennessWorker`, net48) are
separate processes. Siemens Openness uses .NET Framework remoting and **cannot run in a .NET 10
process**.

- Host and worker talk newline-delimited JSON over stdin/stdout. The host builds the worker into
  `openness-worker/` and restarts it after a crash or timeout.
- `ref/` holds compile-time Siemens stubs, so CI builds without TIA Portal.
- **Never run Openness code in the host process.** Always go through the worker.

## Solution structure

| Project                       | TFM            | Role                                                                                          |
| ----------------------------- | -------------- | --------------------------------------------------------------------------------------------- |
| `TiaMcpServer`                | net10.0        | MCP stdio server, tool registration, guarded write pipeline, CLI (doctor)                     |
| `TiaMcpServer.Contracts`      | netstandard2.0 | Shared contracts, catalogs and Siemens-free logic                                             |
| `TiaMcpServer.OpennessWorker` | net48          | Loads `Siemens.Engineering.*`, performs all TIA Portal operations                             |
| `TiaMcpServer.Tests`          | net10.0        | xunit; links host source files via `<Compile Include>` (not a project reference)              |
| `TiaMcpServer.FakeWorker`     | net10.0        | Scripted worker stand-in for IPC integration tests                                            |

## Build and test

```powershell
dotnet restore TiaMcpServer.slnx
dotnet build TiaMcpServer.slnx -m:1          # -m:1 is required: parallel builds conflict on the worker
dotnet test TiaMcpServer.Tests --filter "Category!=Packaging"
dotnet tool restore; dotnet csharpier format .   # CI runs `dotnet csharpier check .`
```

- Stub build (no TIA Portal): add `/p:UseTiaPortalReferenceStubs=true`. Real assemblies:
  `/p:TiaPortalV21Dir="C:\Program Files\Siemens\Automation\Portal V21\PublicAPI\V21\net48"`.
- The same build and tests run on Linux/macOS. Tests about Windows itself use `[WindowsFact]` /
  `[WindowsTheory]` with a `Windows-only:` reason, and only for that.
- When you touch a product `.csproj`, `Directory.Build.props`, `global.json`,
  `scripts/verify-doctor-package.ps1`, `scripts/verify-reference-stubs.ps1` or `reference-stubs/`,
  also run `dotnet test TiaMcpServer.Tests --filter "Category=Packaging"`.
- Tests link host files explicitly: add new Network/Tools files to `TiaMcpServer.Tests.csproj`
  (`Safety/Pipeline` uses a glob). Check the wiring before assuming a new file is tested.
- Tests that pin production source go through `SourcePins` (whitespace-insensitive). Never pin raw
  line layout. `.csharpierignore` keeps stubs, fixtures, evidence and probe sources unformatted.
- `global.json` pins SDK 10.0.400 (`latestFeature`, no prerelease). Use plain `dotnet`.

## Write safety rules

**Native-behavior guards need evidence.** Leave semantic acceptance and explicit refusals to TIA
Portal. Add a native-behavior guard only for a demonstrated Portal crash or a silent failure to
perform the requested operation. Before adding or broadening one, inspect existing live reports
and probe the exact native operation independently of the proposed guard. Record the native
return or exception separately from fresh postconditions, including partial changes and library
linkage. A modal refusal, successful unlinking or an untested combination does not by itself
justify a block guard. Scope protection to the evidence and keep untested paths unqualified.
Request-shape, access, binding, stale-content and target-identity protections stay part of the
shared write contract. ([ADR-0021](docs/adr/0021-native-evidence-before-write-guards.md),
[ADR-0012](docs/adr/0012-portal-as-rejection-authority.md))

- Every write domain builds on the guarded single-call pipeline in `Safety/Pipeline` (validate,
  verified binding, resolve targets, guards, `dryRun`, mutate, verify, audit). Do not reintroduce
  safety tokens, a snapshot reader, a `SafetyRead` catalog or generic batch tools.
- Content tools act only through the verified binding and take no `projectPath`; only
  `bind_project` and `open_project` accept one. Unbound calls fail with `binding_conflict`. Only
  `open_project` and `create_project` open a project; reads never bind, switch or open.
- Access tiers are capability presets in `OperationPolicyCatalog`, enforced at discovery, host
  dispatch and worker dispatch. Unknown operations are denied in every mode.
- `ProjectCapabilityCatalog.OperationFor` is the only worker-method → capability map, for host and
  worker gates alike. A new worker method must map through it.
- Rejection before execution is a root `error` with `isError:true`. An attempted failure is
  `success:false`, `error:null`, `isError:false`; earlier items stay applied, nothing is rolled
  back or replayed.
- Failure category is decided by exception type in `WorkerExecution.Classify`, never by message
  text (messages follow the Portal UI language). `portal_lost` takes precedence. Do not change the
  shared classifier to unify domain-specific categories.
- Never absorb `NonRecoverableException`. Broad catches use `OpennessExceptions.IsRecoverable`.
  Portal-loss classification uses cached event evidence, never message matching or liveness
  probes. ([ADR-0011](docs/adr/0011-fail-closed-surface-and-portal-loss.md))
- Read paths never call a native mutating member (Open, Retrieve, Save, Close, Create, Delete or a
  setter).

## Structured JSON contract

The contract lives in `TiaMcpServer/Json/CanonicalJson.cs`, `TiaMcpServer/Tools/StructuredToolResult.cs`
and `TiaMcpServer/OperationBatches/StructuredOperationBatch*.cs`
([ADR-0005](docs/adr/0005-canonical-json-contract.md), [ARCHITECTURE §7a](docs/ARCHITECTURE.md)).

- New structured tools build on `StructuredToolResult` / `StructuredOperationBatch`. Do not
  hand-roll a parallel canonical-JSON mechanism.
- A tool's `content` text and `structuredContent` come from one `CanonicalJson.Serialize` call.
- Worker success payloads are typed: one CLR result type per operation; a payload that does not
  decode is `protocol_error` and is never echoed. Pattern: `TiaMcpServer/Network/NetworkPayloadContract.cs`.
- Worker payloads are written with `WorkerJson.SerializePayload` (`ExplicitNullPayload`) and read
  with `CanonicalJson.DeserializeWorkerPayload`. Every member is required unless marked
  `[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]`, and each such member is added to
  `ConditionalMemberRegisterTests` with a description. Never hand-write required-member lists.
- Validate typed recovery evidence (for example `configureNetworkDeviceOutcome`,
  `libraryWriteOutcome`) with its `ValidateEnvelopeOutcome` before the permissive reader. Never
  normalize malformed evidence into an empty applied subset.
- No nested JSON strings in results.
- Every tool is structured or listed in the legacy register of
  `TiaMcpServer.Tests/Tools/ToolOutputContractConformanceTests.cs`. A migrating tool leaves the
  register and gains a success probe and a rejection probe.
- Response budgets: read `StructuredOperationBatchPayloadBudget.MaxItemChars` / `MaxDocumentChars`,
  never a literal.

## Worker and Openness code

- Worker methods are dispatched by `method` in the `TiaMcpServer.OpennessWorker/Program.cs` switch,
  then registered in their domain catalog and invoker. A worker method is not automatically a
  public operation.
- Worker method names are defined once in `TiaMcpServer.Contracts` (for example
  `HmiReadMethods.All`, `LibraryReadMethods`). HMI methods are prefixed `hmi_` because
  `OperationPolicyCatalog` is one flat namespace.
- Content handlers use `WithEngineeringRoot` (`ProjectBase`), or `WithActiveContext` when they also
  need the Portal handle or transactions.
- Compare live Openness objects with `object.Equals`, never `ReferenceEquals`. Cycle guards over
  live hierarchies keep `ReferenceEquals`.
- Engineering paths (projects, libraries, archives, VCI roots, export targets, Openness
  `FileInfo`/`DirectoryInfo` via `WindowsPath.FullNameOf`) go through
  `TiaMcpServer.Contracts.Paths.WindowsPath`, never `System.IO.Path`. Local runtime paths (temp,
  audit, installer) keep `System.IO.Path`. ([ADR-0022](docs/adr/0022-windows-path-semantics-off-windows.md))
- Never pass the `DirectoryInfo` returned by `Directory.CreateDirectory` to Openness; create a new
  `DirectoryInfo(path)`.
- Contract types live in `TiaMcpServer.Contracts` (netstandard2.0), with no Siemens dependency. The
  worker does not reference `Siemens.Engineering.WinCC.dll` (Classic HMI is unsupported).
- Siemens DLLs are never committed to the repository or the NuGet package.

## Domain references

Read the domain reference before changing a domain. Contract versions, limits, error codes and
guards are documented there, not here.

| Domain | Tools | Reference | Decisions |
| --- | --- | --- | --- |
| Project, binding, lifecycle | `bind_project`, `get_project_status`, the six lifecycle tools, `compile_check` | [Project](docs/SupportedOperations/PROJECT_OPERATIONS_SUMMARY.md) | ADR-0007, 0018, 0027, 0028 |
| Multiuser | `bind_project` inspections, local sessions | [Multiuser](docs/SupportedOperations/MULTIUSER_OPERATIONS_SUMMARY.md) | ADR-0006 |
| PLC | `plc_read`, `plc_write`, `read_cross_references` | [PLC](docs/SupportedOperations/PLC_OPERATIONS_SUMMARY.md) | ADR-0001, 0021, 0023, 0029, 0030 |
| Network | `network_read`, `network_write` | [Network](docs/SupportedOperations/NETWORK_OPERATIONS_SUMMARY.md) | ADR-0003, 0024 |
| HMI | `hmi_read`, `hmi_write` | [HMI](docs/SupportedOperations/HMI_OPERATIONS_SUMMARY.md) | ADR-0009, 0025 |
| VCI | `vci_read`, `vci_write` | [VCI](docs/SupportedOperations/VCI_OPERATIONS_SUMMARY.md) | ADR-0010, 0014, 0026 |
| Library | `library_read`, `library_write` | [Library](docs/SupportedOperations/LIBRARY_OPERATIONS_SUMMARY.md) | ADR-0015, 0016, 0017, 0019 |
| Cross-cutting | write pipeline, JSON, Portal loss | [ARCHITECTURE](docs/ARCHITECTURE.md) | ADR-0004, 0005, 0011, 0012 |

## Plans, specs and evidence (lifecycle)

These rules override the default output locations of the superpowers skills (brainstorming: "Write
the validated design (spec) to"; writing-plans: "Save plans to") and of any similar tool.

- Specs go to `docs/superpowers/specs/YYYY-MM-DD-<topic>-design.md`, plans to
  `docs/superpowers/plans/YYYY-MM-DD-<topic>.md`, run evidence to
  `docs/superpowers/evidence/YYYY-MM-DD-<topic>/`. These are a transient per-PR working area: empty
  on `main`.
- Never link a transient file from outside `docs/superpowers/`; cite it as "PR #N, commit `<sha>`".
- Before pushing documentation changes, run
  `python -I scripts/verify-docs.py --archive-tag docs-archive-2026-10-30` (`python3` on Linux/macOS).
- Before the PR merges, delete everything you added there in a final commit (`docs: prune working
  files`). First move what must survive: a decision to `docs/adr/` (see its README), behavior to
  `docs/ARCHITECTURE.md` or `docs/SupportedOperations/`, follow-ups to `docs/IMPROVEMENT_LOG.md`,
  the live-verification report to `docs/superpowers/acceptance/reports/`, and verified raw Openness
  call/response files to `docs/superpowers/acceptance/reports/inputs/` (listed in its `README.md`).
  MCP-level traces, preflights, restoration dumps and timing outputs are not kept; use
  `scripts/timing/` for measurements.

## Documentation rules

- `docs/` is grouped by audience; the map is [docs/README.md](docs/README.md). A new document is
  not complete until it is reachable from `docs/README.md`.
- `README.md` is also the NuGet readme: every cross-document link in it must be an absolute
  `https://github.com/Czarnak/tia-portal-mcp/blob/main/...` URL. Other documents use relative links.
- When a change reverses or narrows a recorded decision, add a superseding ADR and update
  `docs/ARCHITECTURE.md` (see its §11). Do not edit an old ADR's body.
- Do not copy acceptance results or dated "live verified" statements into this file.

## Project history

This file records no history. Decisions: [docs/adr/README.md](docs/adr/README.md). Live
verification: `docs/superpowers/acceptance/reports/`. Open follow-ups: `docs/IMPROVEMENT_LOG.md`.
Removed plans and specs: `git show docs-archive-2026-10-30:<path>`, or
`git log -S"<term>" -- docs/`.
````
