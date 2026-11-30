# Network direct apply probe

The direct Openness probe captures native returns, exceptions and fresh state. The MCP replay qualifies the product's projection, audit, ordering and preview on a frozen host and worker. Both use the same explicitly selected disposable standalone V21 fixture from the [October acceptance record](../../../docs/superpowers/acceptance/reports/2026-10-29-network-write-native-rejections-live-verification.md).

## Direct Openness

`native/NetworkNativeProbe.csproj` builds a standalone .NET Framework 4.8 executable against the installed V21 assemblies. It calls Siemens Openness directly. The case names select the native portion of each October case.

| Case | Direct call and observation |
| --- | --- |
| L12 | Exercise all five write operations with direct native calls. Create a subnet and a catalog device, connect an existing node to an existing subnet, rename that subnet, then delete it. Check the landed state after each call and the fixture state after discard. |
| L1 | Ask Openness to create a catalog device under an existing device name. Record the native outcome and fresh device inventory. |
| L2 | Ask Openness to create a subnet under an existing subnet name. Record the native outcome and fresh subnet inventory. |
| L4 | Submit an address that a second exact node already uses. Record whether the setter returns or throws, and read both nodes again. |
| L11c | Set `Address` and `SubnetMask`, call `Node.ConnectToSubnet`, then resolve the node again and check the settings and connection. |
| L3 | Set `Subnet.Name` inside a native transaction, commit if the setter returns, then re-resolve the subnet and read its name. |
| L13mini | Set a malformed `Address`, then resolve the node again and read the address. |
| L12badDelete | Create and delete a probe-owned subnet, then call `Delete()` again on the original handle. Record the native outcome and confirm the subnet is absent from the fresh inventory. |

Pass `--inputs` an ignored JSON file containing the case names as keys and the original `{operations: [...]}` arguments as values. Copy the arguments from the matching October captures in `artifacts/network-native/task7-20261029-full1`. Pass the exact Portal PID, absolute project path and known SHA-256, one `--case`, and `--allow-discard`. Capture each run's stdout as private JSONL. Use a clean, exclusively reserved fixture. The probe verifies the saved hash and discards its known edits before checking the restored state. A loss of access or an unverified native call requires inspection before recovery. The cases do not deliberately crash Portal.

For `L4`, include `otherTarget` on the private configure operation using the other node's exact selector from `L4-landed-request.json`. `L12badDelete` uses the `create_subnet` operation from the `L12` input. The standalone probe consumes these inputs.

```powershell
dotnet build scripts/probes/network-direct-apply/native/NetworkNativeProbe.csproj `
  -c Release -m:1 --output $networkNativeBin
& (Join-Path $networkNativeBin 'NetworkNativeProbe.exe') `
  --pid $networkProbePortalPid --project $networkProbeProject `
  --project-sha256 $networkProbeProjectHash --inputs $networkNativeInputs `
  --case L12 --allow-discard > $networkNativeEvidence
```

Run the other cases separately to capture rejection, silent decline and accepted invalid input. The evidence records the native outcome and landed state independently.

## MCP replay

`run_probe.py` targets a frozen PR3 host and worker in `full` mode and reuses the original requests and fixture.

| Case | Evidence checked |
| --- | --- |
| L11c | TIA rejects `ConnectToSubnet` after `Address` and `SubnetMask` land. The typed outcome contains those two settings, the subsequent item skips, and a fresh read confirms the settings and connection state. |
| L3 | TIA ignores a colliding rename. MCP returns `postcondition_failed`, and a fresh read shows the original name. |
| L12 | All five operations complete. Configure, rename, and delete use the same existing subnet. The separate create and add-device results land, and deletion supersedes rename verification. |
| L13mini | A successful create survives the following rejected configure, and the final item skips. |
| L14 | Preview returns effects, and the hardware and project status stay unchanged. |

The probe checks the delivered MCP document, matches it to the write audit record, and captures each request, result, readback, and restore. It records response text bytes, client elapsed time, and audit durations. Use a separate matched benchmark for performance claims. Use offline worker-trace tests to prove that apply avoids the descriptive snapshot, and deterministic fixtures to cover late identity drift and targets created earlier in the same call. The existing public selectors require exact native IDs for the latter to be tested live.

Contract 3.0 apply checks require empty effects and exclude preview-only guards. The contract 2.0 baseline checks retain the descriptive apply effects. Both contracts require effects for L14 preview.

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
