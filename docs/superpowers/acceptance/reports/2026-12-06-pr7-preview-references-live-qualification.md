# PR7 preview references live qualification

## Candidate and scope

On 2026-12-06, the installed-reference candidate was frozen from `ffa9a0bb` on
`feat/pr7-preview-references`. The Release build completed with zero errors and 15 warnings.
It used installed V21 Openness `2100.0.121.1`, assembly version `21.0.0.0`.

| Frozen binary | SHA-256 |
| --- | --- |
| `TiaMcpServer.exe` | `802221ca7cdebbbb24839098d9d65fd04193a0429a4dc0229fe255a6b58a0efe` |
| `TiaMcpServer.dll` | `8139094cf434dbe2b3e66e2bf2afd2d284edbe34e65ddb7f066748e08a0c9d557` |
| `TiaMcpServer.OpennessWorker.exe` | `0587f86b2811b1932cddd663d5cc3b75a1700bf8ac329b336f161d11b83dd3d` |

The authorized fixture was the already-open disposable `MixOfEverything.ap21` in Portal
PID `31836`. The candidate enumerated one eligible Portal, bound using its exact path and PID,
and read a clean open project. Discovery found PLC software `Software_PLC`, Unified HMI
software `HMI_RT_1` and `NormalName`, and Classic software `WinCC_RT`. Native calls use the
frozen candidate through MCP stdio. The harness records wire frames, canonical text and its
SHA-256, structured output, elapsed time, and matching local write audit records. Private captures
are under `priv/pr7-live-2026-12-06/`.

The sandboxed candidate returned an empty Portal inventory. Running the same frozen binaries in
the interactive Windows environment made the authorized Portal visible. The first interactive
run established binding and read the project tree. The harness was then corrected to read the
tree's `status` envelope, and the complete preflight was rerun.

## Preflight result

An occupied `create_project` dry run returned `phase:preview` and the `target_exists` block guard,
with no `previewId` and no elicitation. The one matching audit record carried the exact response
and confirmation `none/not_requested`. A fresh status result was byte-for-byte identical to the
initial status, including the open clean owner. The canonical preview response SHA-256 was
`ef9c9379873e081f9c1df0c06d78ff84ecffaf7c45869221bd238343f6791962`.

## Full-mode project lifecycle

All six standalone lifecycle tools passed by reference in one full-mode client. Eight apply
calls used an ID from a successful preview, with zero elicitation. The harness matched the preview
and invocation arguments, the restored apply arguments, the canonical response and its hash
against audit on each pair.

| Tool | Independent postcondition |
| --- | --- |
| `save_project_as` | Fresh status selected the created `Pr7Copy.ap21` under the run-owned directory. The file existed. |
| `open_project` | A same-owner open retained `Pr7Copy.ap21`. An unbound open later returned to `MixOfEverything.ap21`. Fresh status identified the exact owner after each. |
| `save_project` | Fresh status found the copied owner open and clean. |
| `archive_project` | `saveBeforeArchive:false` left the copy open. The nonempty `Pr7Archive.zap21` was 78,625,574 bytes, SHA-256 `f282ae5d68077c252b13ab9e52646a230139f7933fc056f3766d6c7b844a588b`. |
| `close_project` | Closing `Pr7Copy.ap21` and `Pr7New.ap21` left the same Portal PID running with no project in the inventory after each close. |
| `create_project` | A preview made while unbound applied to the newly created `Pr7New.ap21`. Fresh status and filesystem existence agreed. |

The lifecycle stage returned the Portal to the original disposable owner and observed it open and
clean. Generated projects and the archive were retained in the run directory.

## Read-write confirmation finding on `ffa9a0bb`

A compressed archive preview published an ID. A `save_project` call with that archive ID was
rejected with `binding_conflict`, and the correct `archive_project` call then reached one form.
Returning `decline` yielded `blocked` and audit confirmation `client/declined`. The destination
contained no archive. An immediate second call with the same ID failed with `binding_conflict`
before elicitation, while the verified binding and worker session IDs in audit stayed identical.

The host applied the first-mutation send observer to every request with the `ProjectLifecycle`
access capability. That capability includes `probe_project_status_for_lifecycle`, a non-opening
read used to prepare the prompt. Sending the read therefore marked the attempt as a possible
mutation and retired its reference. The same classification also moved the first-send expiry
check ahead of the actual mutation. This candidate fails the decline-then-retry requirement.

## Content writes and binding changes on `ffa9a0bb`

A forced open alongside the clean user-opened fixture reached TIA Portal, which refused because
another project was already open. The next preflight re-established the original clean owner.
`save_project_as` then created and selected the run-owned `Pr7Content.ap21` copy. One ID minted on
the original project was refused on the copy, and a separate unused ID was still refused after
returning to the original. Both refusals were `binding_conflict` without restored audit arguments.

| Domain | Live reference result and independent observation |
| --- | --- |
| HMI | Empty tag table create and delete passed on Unified `HMI_RT_1`. `list_tag_tables` observed the exact created table and its subsequent absence. The used create ID was refused. |
| VCI | Workspace create and delete passed. `list_workspaces` observed the exact workspace and then its absence. The used create ID was refused. The run-owned root retained `.vci/workspace.vci.config`. |
| Library | Project type folder create and delete passed. `list_children` observed the exact folder and then its absence. The used create ID was refused. |
| PLC | SCL FC create and delete passed. A direct source update seeded the block and the obsolete patch preview published an ID. A separate direct patch changed the source. Applying the old ID failed the item with `state_changed`. An independent export retained the intervening source byte-for-byte, with `source:sha256:72dcd4bb81f9198a037cf44b62145278fbd65a56e311897f2225a4f71146f2f6`. Fresh content lookup after the reference deletion returned `target_not_found`. |
| PLC tag table | The harness stopped on the initial `target_not_found` for the deliberately absent table. It issued no table-write request. |
| Network | The broad hardware result was 960,853 characters against a 60,000-character value budget. This attempt issued no Network write. |

After cleanup, the run closed `Pr7Content.ap21` without saving and reopened the original fixture.
Fresh status observed the original open and clean. The generated copy and VCI filesystem evidence
remain in the run directory.

## Corrected candidate and read-write rerun

Commit `cd2261a4` restricts the send observer to actual mutation requests. The two regression
tests failed on the original code. After the fix, 145 focused tests passed with reference stubs,
including the FakeWorker operation matrix, a bound archive decline followed by acceptance on the
same ID, and a transport case proving expiry still blocks the first actual mutation after all
three lifecycle reads.

The installed-reference Release host build completed with zero errors and four warnings.
The corrected freeze used the same installed V21 Openness version.

| Frozen binary | SHA-256 |
| --- | --- |
| `TiaMcpServer.exe` | `82e040886937a8e96db7fedc07c4fe1fc1b3d284b54f257a8af17144e682d1ae` |
| `TiaMcpServer.dll` | `e98af5148b9c1e67de9bc51a1c1f59b95e0bad116abc5dfdb3d6351892d2f69d` |
| `TiaMcpServer.OpennessWorker.exe` | `b613fc9042b76613450140276cc27dd1f0089c44334333f35705891d42d3c8e8` |

On the original disposable owner, the corrected archive preview published an ID. The wrong-tool
attempt was refused. The first correct apply elicited once, recorded `client/declined`, and
produced no archive. A retry of that same ID elicited once, recorded `client/confirmed`, and
created a 78,622,407-byte archive. Reuse after success failed with `binding_conflict`. The client
script supplied the elicitation responses.

`library_write` `create_global` and `close_global` also passed by reference on contract `2.1`.
Each apply elicited once and recorded `client/confirmed`. An independent enumeration observed
the exact run-owned library open following create and found no open handle at its exact path
following close. The run retained the library file and prompted archive.

## Server restart on `cd2261a4`

A full-mode host published a save preview ID and exited. A new host independently bound the same
open project in the same Portal PID. Applying the old ID returned `binding_conflict` and produced
an invocation-only audit. Fresh status still showed the original owner open and clean.

## Bounded Network run and fixture end state

On `cd2261a4`, the full-mode client made a fresh `Pr7Targeted.ap21` copy. It used
`list_network_objects` filtered to `subnet` for its independent observations. Ethernet subnet
create and delete passed by reference. The filtered inventory started without `Pr7LiveNet20261206`,
reported the created subnet with exact selector ID `590-5`, and reported the name absent after
deleting that selector. The create and delete previews took about 72 and 52 seconds respectively.
Apply took about 1.7 and 0.5 seconds in this run.

The run closed the targeted copy without saving, observed the Portal empty, and reopened the
original project. After the write clients detached, a separate read-only candidate independently
bound `MixOfEverything.ap21` on PID `31836` and observed it open and clean. Open-file sharing
prevented a source file digest comparison. The observations establish owner identity and dirty
state. Run-owned copies, archives, the closed global library and the VCI root were retained.

## Coverage and unverified cases

Across the two frozen builds there were 27 successful reference apply calls, covering 18 distinct
operations and all 11 write tools. The stale PLC patch is separate refusal evidence. The corrected
build reran the read-write path that exposed the defect and exercised the Network and restart
cases. Full-mode and content cases attributed above to `ffa9a0bb` retain that provenance.

| Area | Remaining live scope |
| --- | --- |
| Project lifecycle | Other read-write lifecycle mutations, local and server project sessions, dirty-source and overwrite cases beyond the recorded refusal, and archive restoration. |
| PLC and HMI | Successful patch mutation by reference, PLC tag-table and other PLC writes, linked or safety content, Unified tag and alarm writes, and other HMI owners. |
| Network, VCI and Library | Device configuration and connected subnet changes, VCI mapping, format and synchronization operations, and other Library metadata, types, versions, and mixed-batch cases. |
| Shared reference behavior | Live expiry and quota boundaries, concurrent claims, simulated partial mutation or lost response, and worker or Portal restart and failure. Offline cases cover these or representative equivalents. |

The [PR6 milestone matrix](2026-12-05-pr6-write-milestone-acceptance.md) supplies earlier native
operation evidence. PR7's FakeWorker matrix separately covers all 63 operations in direct and
reference forms. Only cases recorded in this report establish live `previewId` evidence.
