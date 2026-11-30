"""Replay selected October Network acceptance cases on a frozen candidate."""

import argparse
from contextlib import contextmanager
from datetime import datetime
import json
import os
from pathlib import Path
from queue import Queue
import subprocess
import sys
from threading import Thread
import time

from network_cases import CASE_NAMES, check_landed, check_write, load_cases

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "timing"))
from measure_write_timing import audit_metrics, await_response, read_responses, sha256_file


HARDWARE = {"operations": [{"operationId": "hardware", "operation": "read_hardware_config"}]}


def require(condition, message):
    if not condition:
        raise RuntimeError(message)


def parse_args():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--host", type=Path, required=True, help="absolute path to the published host exe")
    parser.add_argument("--host-sha256", required=True)
    parser.add_argument("--host-dll-sha256", help="required when the published host has a sidecar DLL")
    parser.add_argument("--worker-sha256", required=True)
    parser.add_argument("--server-version", required=True, help="exact MCP initialize serverInfo.version")
    parser.add_argument("--contract", choices=("2.0", "3.0"), default="3.0")
    parser.add_argument("--project", type=Path, required=True, help="absolute path to the disposable .ap21")
    parser.add_argument("--project-sha256", required=True)
    parser.add_argument("--portal-pid", type=int, required=True)
    parser.add_argument("--captures", type=Path, required=True, help="October full1 request and evidence directory")
    parser.add_argument("--out", type=Path, required=True, help="new directory for private evidence")
    parser.add_argument("--case", choices=CASE_NAMES, action="append", help="repeat to select cases")
    parser.add_argument("--request-timeout", type=int, default=1200, help="client deadline per request in seconds")
    parser.add_argument("--allow-discard", action="store_true", required=True,
                        help="authorize closing this disposable fixture without saving between cases")
    return parser.parse_args()


def checked_hash(path, expected):
    actual = sha256_file(path)
    require(expected is not None and actual == expected.lower(), f"Missing or mismatched SHA-256 for {path.name}")
    return actual


def save_json(path, value):
    with path.open("x", encoding="utf-8") as stream:
        json.dump(value, stream, ensure_ascii=False, indent=2)
        stream.write("\n")


def document(result, tool):
    value = result["structuredContent"]
    require(value["tool"] == tool and json.loads(result["content"][0]["text"]) == value,
            f"Unexpected canonical response for {tool}")
    return value


def hardware_value(value):
    require(value["success"] is True and value.get("omission") is None, "Hardware snapshot is incomplete")
    operations = value["batch"]["operations"]
    require(len(operations) == 1 and operations[0]["status"] == "succeeded"
            and operations[0].get("omission") is None, "Hardware snapshot item is incomplete")
    return operations[0]["result"]


class Client:
    def __init__(self, process, out, timeout):
        self.process = process
        self.out = out
        self.timeout = timeout
        self.request_id = 0
        self.pending = False
        self.responses = Queue()
        Thread(target=read_responses, args=(process.stdout, self.responses), daemon=True).start()

    def rpc(self, method, params, notification=False):
        require(not self.pending, "Previous request has no verified response")
        self.request_id += 1
        request = {"jsonrpc": "2.0", "method": method, "params": params}
        if not notification:
            request["id"] = self.request_id
            self.pending = True
        try:
            self.process.stdin.write(json.dumps(request) + "\n")
            self.process.stdin.flush()
            if notification:
                return None
            response = await_response(self.responses, self.request_id, self.timeout)
        except (Exception, KeyboardInterrupt):
            save_json(self.out / "unverified-request.json", {"hostPid": self.process.pid, "request": request})
            raise
        self.pending = False
        return response

    def call(self, tool, arguments, label):
        params = {"name": tool, "arguments": arguments}
        save_json(self.out / f"{label}-request.json", params)
        result = self.rpc("tools/call", params)
        save_json(self.out / f"{label}.json", result)
        return result, document(result, tool)

    def successful(self, tool, arguments, label):
        result, value = self.call(tool, arguments, label)
        require(result.get("isError") is False and value["success"] is True, f"{label} failed")
        return value


@contextmanager
def start_client(args):
    env = os.environ.copy()
    env.pop("TIA_MCP_PROJECT_PATH", None)
    command = [str(args.host), "--access-mode", "full", "--max-item-chars", "1000000",
               "--max-document-chars", "1000000", "--worker-timeout-minutes", "15"]
    with (args.out / "server-stderr.log").open("x", encoding="utf-8") as stderr:
        process = subprocess.Popen(command, cwd=args.out, env=env, text=True, encoding="utf-8",
                                   stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=stderr)
        client = Client(process, args.out, args.request_timeout)
        try:
            yield client
        finally:
            if not client.pending:
                process.stdin.close()
                try:
                    process.wait(timeout=10)
                except subprocess.TimeoutExpired:
                    process.terminate()
                    process.wait(timeout=10)


def verify_binding(client, args, prefix, *, clean):
    binding = client.successful("bind_project", {"projectPath": str(args.project),
                                                "portalProcessId": args.portal_pid}, prefix + "-bind")
    identity = binding["result"]["value"]["binding"]
    require(identity["state"] == "verified" and identity["portalProcessId"] == args.portal_pid
            and Path(identity["projectPath"]).resolve() == args.project, "Fixture binding mismatch")
    status = client.successful("get_project_status", {}, prefix + "-status")["result"]["value"]
    require(status["isOpen"] is True and Path(status["path"]).resolve() == args.project,
            "Fixture is not open on the verified binding")
    require(not clean or status["isModified"] is False, "Fixture contains unsaved changes")
    checked_hash(args.project, args.project_sha256)


def record_audit(args, result, value, label, operations, started, elapsed):
    response_text = result["content"][0]["text"]
    records = []
    audit_dir = Path(os.environ["LOCALAPPDATA"]) / "TiaMcpServer" / "audit"
    for path in sorted(audit_dir.glob("writes-*.jsonl"), reverse=True)[:2]:
        with path.open(encoding="utf-8-sig") as stream:
            for line in stream:
                record = json.loads(line)
                if record.get("tool") == "network_write" and record.get("responseText") == response_text:
                    if datetime.fromisoformat(record["timestamp"]).timestamp() >= started - 1:
                        records.append(record)
    require(len(records) == 1, f"{label}: expected one fresh audit record")
    record = records[0]
    binding = record["binding"]
    require(binding["state"] == "verified" and binding["portalProcessId"] == args.portal_pid
            and Path(binding["projectPath"]).resolve() == args.project, f"{label}: audit binding mismatch")
    require(record["phase"] == value["phase"] and record["contractVersion"] == args.contract,
            f"{label}: audit phase or contract mismatch")
    confirmation = {"by": "none" if value["phase"] == "preview" else "policy", "outcome": "not_requested"}
    require(record["confirmation"] == confirmation, f"{label}: audit confirmation mismatch")
    submitted = [(item["operationId"], item["operation"]) for item in operations]
    for key in ("requestedOperations", "items"):
        require([(item["operationId"], item["operation"]) for item in record[key]] == submitted,
                f"{label}: audit operation order differs")
    statuses = ([item["status"] for item in value["batch"]["operations"]]
                if value["batch"] is not None else ["skipped"] * len(operations))
    require([item["status"] for item in record["items"]] == statuses, f"{label}: audit statuses differ")
    save_json(args.out / f"{label}-audit.json", record)
    timing = audit_metrics(result, record, (args.out / f"{label}.json").stat().st_mtime,
                           "network_write", args.contract)
    save_json(args.out / f"{label}-measurement.json",
              {**timing, "elapsedMs": elapsed * 1000, "responseTextBytes": len(response_text.encode("utf-8"))})


def qualify(client, args, cases, archived_hardware):
    hello = client.rpc("initialize", {"protocolVersion": "2025-06-18", "capabilities": {},
                                      "clientInfo": {"name": "network-direct-apply-probe", "version": "1"}})
    save_json(args.out / "initialize.json", hello)
    require(hello["serverInfo"] == {"name": "TiaMcpServer", "version": args.server_version},
            "Candidate server version does not match")
    client.rpc("notifications/initialized", {}, notification=True)
    verify_binding(client, args, "preflight", clean=True)
    baseline = client.successful("network_read", HARDWARE, "preflight-hardware")
    require(hardware_value(baseline) == archived_hardware, "Hardware differs from the captured October fixture")

    for case in cases:
        label, arguments = case.write
        started = time.time()
        start = time.monotonic()
        result, value = client.call("network_write", arguments, label)
        elapsed = time.monotonic() - start
        require(value["contractVersion"] == args.contract, f"{label}: unexpected write contract")
        check_write(case, result)
        record_audit(args, result, value, label, arguments["operations"], started, elapsed)
        readbacks = {name: client.successful(tool, read_args, name) for name, tool, read_args in case.reads}
        check_landed(case, readbacks, baseline)
        if not arguments.get("dryRun", False):
            prefix = case.name + "-restore"
            verify_binding(client, args, prefix + "-before", clean=False)
            client.successful("close_project", {"saveBeforeClose": False}, prefix + "-close")
            client.successful("open_project", {"projectPath": str(args.project)}, prefix + "-open")
            verify_binding(client, args, prefix, clean=True)
            restored = client.successful("network_read", HARDWARE, prefix + "-hardware")
            require(hardware_value(restored) == archived_hardware, "Restored hardware differs from the baseline")
        else:
            checked_hash(args.project, args.project_sha256)
        print(f"{case.name}: PASS", flush=True)


def main():
    args = parse_args()
    require(__debug__, "Run without Python optimization so shared audit checks stay enabled")
    require(args.host.is_absolute() and args.project.is_absolute() and args.project.suffix.lower() == ".ap21",
            "An absolute host path and an absolute standalone .ap21 fixture path are required")
    require(args.portal_pid > 0 and args.request_timeout > 0, "PID and request timeout must be positive")
    args.host = args.host.resolve(strict=True)
    args.project = args.project.resolve(strict=True)
    args.out = args.out.resolve()
    worker = args.host.parent / "openness-worker" / "TiaMcpServer.OpennessWorker.exe"
    fingerprints = {"hostSha256": checked_hash(args.host, args.host_sha256),
                    "workerSha256": checked_hash(worker, args.worker_sha256),
                    "projectSha256": checked_hash(args.project, args.project_sha256)}
    sidecar = args.host.with_suffix(".dll")
    if sidecar.is_file() or args.host_dll_sha256 is not None:
        fingerprints["hostDllSha256"] = checked_hash(sidecar, args.host_dll_sha256)
    cases = load_cases(args.captures, args.case or CASE_NAMES)
    golden = json.loads((args.captures / "preflight-hardware.json").read_text(encoding="utf-8-sig"))
    archived_hardware = hardware_value(document(golden, "network_read"))
    args.out.mkdir(parents=True, exist_ok=False)
    save_json(args.out / "provenance.json", {**fingerprints, "host": str(args.host), "worker": str(worker),
              "project": str(args.project), "portalPid": args.portal_pid, "contract": args.contract,
              "serverVersion": args.server_version, "cases": [case.name for case in cases]})
    try:
        with start_client(args) as client:
            qualify(client, args, cases, archived_hardware)
    except (Exception, KeyboardInterrupt):
        print("Probe stopped. Inspect the captures and the fixture before another run.", file=sys.stderr)
        raise


if __name__ == "__main__":
    main()
