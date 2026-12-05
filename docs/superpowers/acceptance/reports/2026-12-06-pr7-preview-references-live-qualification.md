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

## Qualification boundary

The [PR6 milestone matrix](2026-12-05-pr6-write-milestone-acceptance.md) supplies earlier native
operation evidence. PR7's FakeWorker matrix separately covers all 63 operations in direct and
reference forms. Only cases recorded in this report establish live `previewId` evidence.
