# Network direct apply probe

This MCP live probe reuses the October 29 Network native-rejection requests and fixture. It targets a frozen PR3 host and worker in `full` mode against one explicitly selected disposable standalone TIA Portal V21 project. The [October acceptance record](../../../docs/superpowers/acceptance/reports/2026-10-29-network-write-native-rejections-live-verification.md) describes the fixture and original observations.

| Case | Evidence checked |
| --- | --- |
| L11c | TIA rejects `ConnectToSubnet` after `Address` and `SubnetMask` land. The typed outcome contains those two settings, the subsequent item skips, and a fresh read confirms the settings and connection state. |
| L3 | TIA ignores a colliding rename. MCP returns `postcondition_failed`, and a fresh read shows the original name. |
| L12 | All five operations complete. Configure, rename, and delete use the same existing subnet. The separate create and add-device results land, and deletion supersedes rename verification. |
| L13mini | A successful create survives the following rejected configure, and the final item skips. |
| L14 | Preview returns effects, and the hardware and project status stay unchanged. |

The probe checks the delivered MCP document, matches it to the write audit record, and captures each request, result, readback, and restore. It records response text bytes, client elapsed time, and audit durations. Use a separate matched benchmark for performance claims. Use offline worker-trace tests to prove that apply avoids the descriptive snapshot, and deterministic fixtures to cover late identity drift and targets created earlier in the same call. The existing public selectors require exact native IDs for the latter to be tested live.

## Inputs for a future run

- Use the working copy's ignored `artifacts/network-native/task7-20261029-full1` directory as the capture input. It contains the original fixture selectors, requests, and expected readbacks. Keep it and the new captures local.
- Open the matching disposable `.ap21` in TIA Portal and identify its PID. The probe checks the saved project SHA-256, exact binding, clean status, and captured hardware before sending writes. Reserve exclusive use of the fixture and Portal for the run.
- Supply the frozen host executable, its version as reported by MCP initialize, and the SHA-256 values captured when freezing the host, adjacent `openness-worker/TiaMcpServer.OpennessWorker.exe`, and project. For a host with a sidecar DLL, also supply `--host-dll-sha256`.
- Choose a new output directory under ignored `artifacts/`. `--allow-discard` authorizes closing the disposable project without saving after successful apply checks. The probe reopens it, then verifies the saved hash, clean status, and hardware baseline. A timeout, unexpected result, or failed check ends the run. Inspect the saved captures and project state before recovery or retry.

When live execution is authorized, run from the repository root using Python 3.11 or later. Set the variables to the frozen values described above.

```powershell
python scripts/probes/network-direct-apply/run_probe.py `
  --host $networkProbeHost --host-sha256 $networkProbeHostHash `
  --worker-sha256 $networkProbeWorkerHash --server-version $networkProbeVersion `
  --project $networkProbeProject --project-sha256 $networkProbeProjectHash `
  --portal-pid $networkProbePortalPid --allow-discard `
  --captures artifacts/network-native/task7-20261029-full1 `
  --out artifacts/network-direct-apply/pr3-unique
```

Repeat `--case` to select specific cases. The default write contract is `3.0`. Pass `--contract 2.0` when running against the pre-PR3 baseline.
