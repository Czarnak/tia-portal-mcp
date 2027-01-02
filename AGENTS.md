# Agent instructions

Rules for coding agents in this repository. This file holds only what an agent must know before
changing code. Per-operation contracts live in the domain references linked below.

## Keeping this file short

- Add a rule here only if it cannot be learned from the code or a linked document, and breaking
  it fails silently or breaks CI.
- Do not add per-operation contracts, contract versions, tool counts, limits, error-code lists or
  history. Put behavior in `docs/SupportedOperations/` or `docs/ARCHITECTURE.md`, and decisions in
  `docs/adr/`. When a new domain appears, add one row to the domain table below.
- `scripts/verify-docs.py` warns when this file exceeds 16 KB.

## Project overview

MCP server for Siemens TIA Portal V21 and V21.1. Windows-only at runtime, and Openness must be enabled.
Three access modes: `read-only` (startup and installer default), `read-write` (in-project edits,
compile, lifecycle with one confirmation per lifecycle call) and `full` (same tools, lifecycle
without server prompts). See [ARCHITECTURE §2–4](docs/ARCHITECTURE.md).

## Two-process architecture (critical)

The host (`TiaMcpServer`, net10.0) and the worker (`TiaMcpServer.OpennessWorker`, net48) are
separate processes. Siemens Openness uses .NET Framework remoting and **cannot run in a .NET 10
process**.

- Host and worker talk newline-delimited JSON over stdin/stdout. The host builds the worker into
  `openness-worker/` and restarts it after a crash or timeout.
- `ref/` holds compile-time Siemens stubs (`Siemens.Engineering.Base`, `.Step7`, `.WinCCUnified`), so CI
  builds without TIA Portal.
- **Never run Openness code in the host process.** Always go through the worker.

## Solution structure

| Project                       | TFM            | Role                                                                             |
| ----------------------------- | -------------- | -------------------------------------------------------------------------------- |
| `TiaMcpServer`                | net10.0        | MCP stdio server, tool registration, guarded write pipeline, CLI (doctor)        |
| `TiaMcpServer.Contracts`      | netstandard2.0 | Shared contracts, catalogs and Siemens-free logic                                |
| `TiaMcpServer.OpennessWorker` | net48          | Loads `Siemens.Engineering.*`, performs all TIA Portal operations                |
| `TiaMcpServer.Setup`          | net48          | Setup window of the release zip; only shows the host's `--json` answers          |
| `TiaMcpServer.Tests`          | net10.0        | xunit; links host source files via `<Compile Include>` (not a project reference) |
| `TiaMcpServer.FakeWorker`     | net10.0        | Scripted worker stand-in for IPC integration tests                               |

## Build and test

```powershell
dotnet restore TiaMcpServer.slnx
dotnet build TiaMcpServer.slnx -m:1          # -m:1 is required: parallel builds conflict on the worker
dotnet test TiaMcpServer.Tests --filter "Category!=Packaging"
dotnet tool restore; dotnet csharpier format .   # CI runs `dotnet csharpier check .`
```

- Stub build (no TIA Portal): add `/p:UseTiaPortalReferenceStubs=true`. Real assemblies:
  `/p:TiaPortalV21Dir="C:\Program Files\Siemens\Automation\Portal V21\PublicAPI\V21\net48"`
  (V21.1: the same `PublicAPI\V21\net48` folder under `Portal V21.1`, never `PublicAPI\V21.1`).
- The same build and tests run on Linux/macOS. Tests about Windows itself use `[WindowsFact]` /
  `[WindowsTheory]` with a `Windows-only:` reason, and only for that.
- When you touch a product `.csproj`, `Directory.Build.props`, `Directory.Build.targets`,
  `global.json`, `scripts/verify-doctor-package.ps1`, `scripts/verify-reference-stubs.ps1` or
  `reference-stubs/`, also run `dotnet test TiaMcpServer.Tests --filter "Category=Packaging"`.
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
  safety tokens, a snapshot reader, a `SafetyRead` catalog or the generic batch tools
  (`preview_write_batch`/`apply_write_batch`).
- Content tools act only through the verified binding and take no `projectPath`; only
  `bind_project` and `open_project` accept one. Unbound calls fail with `binding_conflict`. Only
  `open_project` and `create_project` open a project; reads never bind, switch or open.
  `library_read` may also read Portal-scope objects of the bound Portal.
- Access tiers are capability presets in `OperationPolicyCatalog`, enforced at discovery, host
  dispatch and worker dispatch. Unknown operations are denied in every mode.
- `ProjectCapabilityCatalog.OperationFor` is the only worker-method → capability map, for host and
  worker gates alike. A new worker method must map through it.
- Apply runs items in caller order and stops at the first failed item. Rejection before execution
  is a root `error` with `isError:true`. An attempted failure is `success:false`, `error:null`,
  `isError:false`; earlier items stay applied, nothing is rolled back or replayed.
- Failure category is decided by exception type in `WorkerExecution.Classify`, never by message
  text (messages follow the Portal UI language): `engineering_rejected` only for an
  `EngineeringTargetInvocationException` from a `ProjectMutation` worker method, any other
  `EngineeringException` is `worker_operation_failed`, and `portal_lost` takes precedence. Do not change the
  shared classifier to unify domain-specific categories.
- Never absorb `NonRecoverableException`. Broad catches use `OpennessExceptions.IsRecoverable`.
  Portal-loss classification uses cached event evidence, never message matching or liveness
  probes. ([ADR-0011](docs/adr/0011-fail-closed-surface-and-portal-loss.md))
- Read paths never call a native mutating member (Open, Retrieve, Save, Close, Create, Delete or a
  setter).

## Structured JSON contract rules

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
  never a literal. Project-tree pages, hardware pages and the worker compile report deliberately
  keep their own fixed limits.

## Worker and Openness code

- Worker methods are dispatched by `method` in the `TiaMcpServer.OpennessWorker/Program.cs` switch,
  then registered in their domain catalog and invoker. A worker method is not automatically a
  public operation.
- HMI, Library and VCI define worker method names once in `TiaMcpServer.Contracts`
  (`HmiReadMethods`/`HmiWriteMethods`, `LibraryReadMethods`/`LibraryWriteMethods`, `VciMethods`).
  HMI methods are prefixed `hmi_` because `OperationPolicyCatalog` is one flat namespace.
- Content handlers use `WithEngineeringRoot` (`ProjectBase`), or `WithActiveContext` when they also
  need the Portal handle or transactions.
- Compare live Openness objects with `object.Equals`, never `ReferenceEquals`. Cycle guards over
  live hierarchies keep `ReferenceEquals`.
- Engineering paths, meaning any path from the MCP caller, startup options or TIA Portal (for
  example projects, libraries, archives, VCI roots, export targets, install roots, bundle names,
  Openness `FileInfo`/`DirectoryInfo` via `WindowsPath.FullNameOf`), go through
  `TiaMcpServer.Contracts.Paths.WindowsPath`, never `System.IO.Path`. Local runtime paths (for
  example temp/staging, audit, worker locator, installer) keep `System.IO.Path`. ([ADR-0022](docs/adr/0022-windows-path-semantics-off-windows.md))
- Never pass the `DirectoryInfo` returned by `Directory.CreateDirectory` to Openness; create a new
  `DirectoryInfo(path)`.
- Contract types live in `TiaMcpServer.Contracts` (netstandard2.0), with no Siemens dependency. The
  worker does not reference `Siemens.Engineering.WinCC.dll`; Classic HMIs fail `target_kind_unsupported`.
- Siemens DLLs are never committed to the repository or the NuGet package.

## Domain references

Read the domain reference before changing a domain.

| Domain                      | Tools                                                                          | Reference                                                             | Decisions                        |
| --------------------------- | ------------------------------------------------------------------------------ | --------------------------------------------------------------------- | -------------------------------- |
| Project, binding, lifecycle | `bind_project`, `get_project_status`, the six lifecycle tools, `compile_check` | [Project](docs/SupportedOperations/PROJECT_OPERATIONS_SUMMARY.md)     | ADR-0007, 0018, 0027, 0028       |
| Multiuser                   | `bind_project` inspections, local sessions                                     | [Multiuser](docs/SupportedOperations/MULTIUSER_OPERATIONS_SUMMARY.md) | ADR-0006                         |
| PLC                         | `plc_read`, `plc_write`, `read_cross_references`                               | [PLC](docs/SupportedOperations/PLC_OPERATIONS_SUMMARY.md)             | ADR-0001, 0021, 0023, 0029, 0030 |
| Network                     | `network_read`, `network_write`                                                | [Network](docs/SupportedOperations/NETWORK_OPERATIONS_SUMMARY.md)     | ADR-0003, 0024                   |
| HMI                         | `hmi_read`, `hmi_write`                                                        | [HMI](docs/SupportedOperations/HMI_OPERATIONS_SUMMARY.md)             | ADR-0009, 0025                   |
| VCI                         | `vci_read`, `vci_write`                                                        | [VCI](docs/SupportedOperations/VCI_OPERATIONS_SUMMARY.md)             | ADR-0010, 0014, 0026             |
| Library                     | `library_read`, `library_write`                                                | [Library](docs/SupportedOperations/LIBRARY_OPERATIONS_SUMMARY.md)     | ADR-0015, 0016, 0017, 0019       |
| Cross-cutting               | write pipeline, JSON, Portal loss                                              | [ARCHITECTURE](docs/ARCHITECTURE.md)                                  | ADR-0004, 0005, 0011, 0012       |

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
