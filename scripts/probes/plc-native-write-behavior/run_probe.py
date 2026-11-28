"""Serial stdlib supervisor for the explicitly authorised raw native PLC probe."""

import copy
import argparse
import json
import os
from pathlib import Path
import queue
import re
import subprocess
import sys
import threading
import time


STATES = (("Plain", "plain"), ("InWork", "InWork"), ("Committed", "Committed"))
SEMANTIC_FIELDS = (
    "exists", "markerPresent", "linked", "typeGuid", "versionGuid", "versionState",
    "isDefault", "members", "children", "siblings", "groupTree",
)


def build_matrix():
    matrix = {}

    def add(case_id, kind, state, route, operation="content", **extra):
        matrix[case_id] = {
            "caseId": case_id, "kind": kind, "state": state, "route": route,
            "operation": operation, "language": "SCL", "inWorkSetup": "initial",
            "optional": False, **extra,
        }

    for kind in ("FB", "FC", "UDT"):
        for label, state in STATES:
            for route_label, route in (("Xml", "xml"), ("Source", "source")):
                add(f"R-{kind}-{label}-{route_label}", kind, state, route)
    for kind in ("FB", "FC"):
        for label, state in STATES:
            add(f"D-{kind}-{label}", kind, state, "xml", "delete")
    for label, state, pattern in (
        ("Plain", "plain", "plain"), ("Committed", "Committed", "committed"),
        ("InWorkFB", "InWork", "inWorkFB"), ("InWorkFC", "InWork", "inWorkFC"),
    ):
        add(f"G-{label}", "FB", state, "xml", "delete_group", groupPattern=pattern)
    for kind in ("FB", "FC", "UDT"):
        for route_label, route in (("Xml", "xml"), ("Source", "source")):
            add(f"R-{kind}-InWork-{route_label}-Edited", kind, "InWork", route,
                inWorkSetup="edited", optional=True)
    for kind in ("FB", "FC"):
        for label, state in STATES:
            add(f"R-{kind}-{label}-SimaticSD", kind, state, "simaticSD", optional=True)
            add(f"R-{kind}-{label}-Xml-LAD", kind, state, "xml", language="LAD", optional=True)
    return matrix


def select_cases(case_ids=None):
    matrix = build_matrix()
    ranks = {"plain": 0, "Committed": 1, "InWork": 2}
    ids = case_ids if case_ids is not None else sorted(
        [key for key, row in matrix.items() if not row["optional"]],
        key=lambda key: ranks[matrix[key]["state"]])
    if len(set(ids)) != len(ids):
        raise ValueError("A case may be selected only once; the supervisor never replays a case.")
    unknown = [key for key in ids if key not in matrix]
    if unknown:
        raise ValueError("Unknown case IDs: " + ", ".join(unknown))
    return [copy.deepcopy(matrix[key]) for key in ids]


def _confirmation_outcome(value):
    events = value.get("confirmationEvents") or []
    declined = value.get("helperDeclinedConfirmation") is True or any(
        (event.get("helperDeclined") is True or str(event.get("response", event.get("result", ""))).casefold()
            in {"no", "cancel", "abort", "notoall"})
        for event in events if isinstance(event, dict)
    )
    return "declined" if declined else "accepted" if events else "not_observed"


def _semantic(value):
    if isinstance(value, dict):
        return {key: _semantic(item) for key, item in value.items() if key not in {"contentSha256", "exportFile"}}
    if isinstance(value, list):
        return [_semantic(item) for item in value]
    return value


def _export_hashes(value):
    if isinstance(value, dict):
        return ([value["contentSha256"]] if "contentSha256" in value else []) + [
            part for item in value.values() for part in _export_hashes(item)]
    if isinstance(value, list):
        return [part for item in value for part in _export_hashes(item)]
    return []


def classify_result(result):
    if not isinstance(result, dict):
        return {"classification": "unresolved", "stop": True, "reason": "Missing native result."}
    before = result.get("before") if isinstance(result.get("before"), dict) else {}
    after = result.get("after") if isinstance(result.get("after"), dict) else {}
    native_error = result.get("nativeError")
    state = result.get("nativeResultState")
    unknown_state = state is not None and str(state).casefold() not in {"success", "failure"}
    reported_failure = (result.get("nativeReportedFailure") is True
        or str(result.get("nativeResultState", "")).casefold() == "failure")
    native_outcome = "exception" if native_error is not None else (
        "returned_unknown_state" if unknown_state else
        "returned_failure" if reported_failure else
        "returned" if result.get("nativeReturned") is True else "not_returned")
    changed_fields = [key for key in SEMANTIC_FIELDS if _semantic(before.get(key)) != _semantic(after.get(key))]
    if ("ownedBefore" in result and "ownedAfter" in result
            and _semantic(result["ownedBefore"]) != _semantic(result["ownedAfter"])):
        changed_fields.append("ownedInventory")
    observed = {
        "classification": "unresolved", "stop": True, "nativeOutcome": native_outcome,
        "confirmationOutcome": _confirmation_outcome(result),
        "postconditionOutcome": "unavailable", "claimScope": "requested_postcondition_only",
        "semanticFieldsChanged": bool(changed_fields), "changedFields": changed_fields,
        "exportHashChanged": _export_hashes(before) != _export_hashes(after),
    }

    def finish(label, reason, stop=False):
        observed.update(classification=label, reason=reason, stop=stop)
        return observed

    if result.get("portalLost") is True:
        return finish("portal_lost", "The helper reported Portal loss; no cause is inferred.", True)
    if result.get("unexpectedConfirmation") is True:
        return finish("unresolved", "A confirmation outside the owned-fixture gate was observed.", True)
    required = {"operation", "nativeAttempted", "nativeReturned", "nativeError", "portalLost",
                "before", "after", "readBackComplete", "intendedChangeApplied"}
    if not required.issubset(result) or result.get("portalLost") is not False:
        return finish("unresolved", "Native evidence is incomplete.", True)
    if (result.get("readBackComplete") is not True or before.get("complete") is not True
            or after.get("complete") is not True
            or not isinstance(before.get("exists"), bool) or not isinstance(after.get("exists"), bool)):
        return finish("unresolved", "Complete fresh before/after observations are unavailable.", True)
    if result.get("nativeAttempted") is not True:
        return finish("unresolved", "The requested native operation was not proved attempted.", True)

    operation = result["operation"]
    round_trip = str(result.get("intendedChangeKind", "")).casefold() in {"roundtrip", "unchangedroundtrip"}
    if operation == "content" and not round_trip:
        if (not result.get("attemptedMarker") or before.get("markerPresent") is not False
                or not isinstance(after.get("markerPresent"), bool)):
            return finish("unresolved", "A real changed payload and its fresh marker observation are required.", True)
        applied = after["markerPresent"]
    elif operation in {"delete", "delete_group"}:
        if before["exists"] is not True:
            return finish("unresolved", "The deletion target was not proved present before the call.", True)
        applied = after["exists"] is False
    elif operation == "content" and round_trip:
        applied = False
        observed["claimScope"] = "round_trip_observation"
    else:
        return finish("unresolved", "Unknown native operation evidence.", True)
    if not round_trip and result.get("intendedChangeApplied") is not applied:
        return finish("unresolved", "The helper postcondition contradicts the fresh marker/existence observation.", True)

    observed["postconditionOutcome"] = "intended_change_applied" if applied else (
        "changed_without_intended_change" if changed_fields else "intended_change_absent")
    if unknown_state:
        return finish("unresolved", "The native result state is outside the known Success/Failure states; the fresh postcondition is recorded separately.", True)
    if native_error is not None or reported_failure:
        if changed_fields:
            return finish("failed_with_changes", "Native failure and confirmed state changes were observed.")
        if observed["confirmationOutcome"] == "declined":
            return finish("confirmation_declined", "The helper recorded a declined confirmation; this is not a pure native refusal.")
        return finish("native_refusal", "The native API reported failure and fresh observations show the requested change absent; this is not a total zero-change claim.")
    if result.get("nativeReturned") is not True:
        return finish("unresolved", "Neither native return nor native exception was proved.", True)
    link_changed = (before["exists"] and after["exists"]
                    and isinstance(before.get("linked"), bool) and isinstance(after.get("linked"), bool)
                    and any(before.get(key) != after.get(key) for key in ("linked", "typeGuid", "versionGuid", "versionState")))
    if round_trip:
        if link_changed:
            return finish("round_trip_returned_with_linkage_change", "The native round-trip returned with changed linkage; no changed-content claim is made.")
        return finish("round_trip_returned", "The native round-trip returned; no changed-content claim is made.")
    if applied:
        if link_changed:
            return finish("applied_with_linkage_change", "The intended postcondition and changed linkage were observed after native return.")
        return finish("applied", "The native call returned and the intended marker/deletion postcondition was observed.")
    if observed["confirmationOutcome"] == "declined":
        return finish("confirmation_declined", "The helper recorded a declined confirmation; this is not a pure native refusal.")
    if changed_fields:
        return finish("changed_without_intended_change", "The native call returned with confirmed changes but the requested postcondition is absent.")
    return finish("silent_decline", "The native call returned but complete fresh observations show the real requested change absent; export hash differences are diagnostic only.")


def compare_inventories(before, after):
    keys = ("plcs", "projectLibrary", "globalLibrary")
    old = before.get("baseline") if isinstance(before, dict) else None
    new = after.get("baseline") if isinstance(after, dict) else None
    remaining = after.get("ownedRemaining") if isinstance(after, dict) else None
    if (not isinstance(old, dict) or not isinstance(new, dict)
            or before.get("complete") is not True or after.get("complete") is not True
            or not all(key in old and key in new for key in keys) or not isinstance(remaining, list)):
        return {"complete": False, "restored": None, "reason": "Inventory comparison is incomplete."}
    equal = {key: old[key] == new[key] for key in keys}
    return {"complete": True, "restored": all(equal.values()) and not remaining,
            "componentsEqual": equal, "ownedRemaining": remaining, "claimScope": "structural_inventory",
            "dirtyFlags": {"before": before.get("projectIsModified"), "after": after.get("projectIsModified")}}


class ProbeUnresolved(RuntimeError):
    def __init__(self, message, kind="unresolved", detail=None):
        super().__init__(message)
        self.kind = kind
        self.detail = detail


class Session:
    def __init__(self, send, receive, emit, *, clock, timeout=300, pending_interval=15):
        self.send = send
        self.receive = receive
        self.emit = emit
        self.clock = clock
        self.timeout = timeout
        self.pending_interval = pending_interval
        self.sequence = 0
        self.terminal_reason = None
        self.last_progress = None

    def await_ready(self):
        return self._wait("ready", None, "startup")

    def request(self, command, **fields):
        if self.terminal_reason is not None:
            raise ProbeUnresolved("This helper session is terminal; no further command is sent.", "terminal")
        self.sequence += 1
        request_id = f"q{self.sequence:04d}"
        request = {"id": request_id, "command": command, **fields}
        try:
            self.send(request)
        except Exception as error:
            self.mark_unresolved("send_failed")
            raise ProbeUnresolved("The helper command could not be sent reliably.", "send_failed", str(error)) from error
        response = self._wait("response", request_id, command)
        if response.get("ok") is False or (
                isinstance(response.get("result"), dict) and response["result"].get("portalLost") is True):
            self.mark_unresolved("helper_error_or_portal_loss")
        return response

    def mark_unresolved(self, reason):
        self.terminal_reason = reason

    def _wait(self, wanted, request_id, command):
        if self.terminal_reason is not None:
            raise ProbeUnresolved("This helper session is terminal.", "terminal")
        start = self.clock()
        deadline = start + self.timeout
        next_notice = start + self.pending_interval
        while True:
            now = self.clock()
            if now >= deadline:
                self.mark_unresolved("timeout")
                raise ProbeUnresolved("No helper response was observed before the deadline; native outcome remains unresolved.", "timeout")
            if now >= next_notice:
                self.emit({"event": "pending", "id": request_id, "command": command,
                    "elapsedSeconds": round(now - start, 3), "lastProgress": self.last_progress,
                    "message": "Still waiting for a helper response; no cause is inferred."})
                next_notice += self.pending_interval
            try:
                event = self.receive(min(deadline - now, max(0.001, next_notice - now)))
            except queue.Empty:
                continue
            except ProbeUnresolved:
                self.mark_unresolved("protocol_error")
                raise
            except Exception as error:
                self.mark_unresolved("protocol_error")
                raise ProbeUnresolved("The helper event stream could not be read.", "protocol_error", str(error)) from error
            if event is None:
                self.mark_unresolved("helper_stdout_closed")
                raise ProbeUnresolved("Helper stdout closed before the expected response; native outcome remains unresolved.", "helper_stdout_closed")
            if not isinstance(event, dict):
                self.mark_unresolved("protocol_error")
                raise ProbeUnresolved("A helper event was not a JSON object.", "protocol_error")
            self.emit(event)
            if event.get("event") == "progress":
                if request_id is not None and event.get("id") not in {None, request_id}:
                    self.mark_unresolved("protocol_error")
                    raise ProbeUnresolved("Progress belongs to a different command.", "protocol_error")
                self.last_progress = event
                continue
            if event.get("event") == "helper_stderr":
                continue
            if event.get("event") == wanted and (wanted == "ready" or event.get("id") == request_id):
                if wanted == "response" and not isinstance(event.get("ok"), bool):
                    self.mark_unresolved("protocol_error")
                    raise ProbeUnresolved("A helper response has no boolean ok field.", "protocol_error")
                return event
            self.mark_unresolved("protocol_error")
            raise ProbeUnresolved("An unexpected helper event or response ID was observed.", "protocol_error")


def _same_path(left, right):
    return isinstance(left, str) and isinstance(right, str) and (
        os.path.normcase(os.path.abspath(left)) == os.path.normcase(os.path.abspath(right)))


def _require_inventory(value, expected_target):
    if not isinstance(value, dict) or value.get("complete") is not True:
        raise ProbeUnresolved("A complete fresh inventory is unavailable.", "inventory_incomplete")
    if expected_target is not None:
        library = value.get("library") or {}
        if (value.get("portalPid") != expected_target["pid"]
                or not _same_path(value.get("projectPath"), expected_target["project"])
                or not _same_path(library.get("path"), expected_target["library"])):
            raise ProbeUnresolved("The observed Portal/project/library identity does not match the explicit target.", "target_mismatch")
    return value


def run_session(session, cases, *, inventory_only=False, on_update=None, expected_target=None):
    summary = {"status": "running", "phase": "ready", "caseResults": []}
    update = on_update or (lambda value: None)
    case_id = None

    def command(name, **fields):
        summary["phase"] = name
        update(summary)
        response = session.request(name, **fields)
        if not isinstance(response, dict) or response.get("ok") is not True:
            raise ProbeUnresolved("The helper command did not complete successfully.", "helper_error", response)
        return response.get("result")

    try:
        update(summary)
        summary["ready"] = session.await_ready()
        summary["baseline"] = _require_inventory(command("inventory"), expected_target)
        update(summary)
        if inventory_only:
            command("exit")
            summary.update(status="inventory_only_complete", phase="finished")
            update(summary)
            return summary
        for case in cases:
            case_id = case["caseId"]
            summary["currentCaseId"] = case_id
            definition = {key: value for key, value in case.items() if key != "optional"}
            prepared = command("prepare", **definition)
            native = command("run", caseId=case_id)
            assessment = classify_result(native)
            summary["caseResults"].append({"definition": case, "preparation": prepared,
                "native": native, "assessment": assessment})
            update(summary)
            if assessment["stop"]:
                raise ProbeUnresolved(assessment["reason"], assessment["classification"])
        case_id = None
        summary.pop("currentCaseId", None)
        summary["cleanup"] = command("cleanup")
        summary["finalInventory"] = _require_inventory(command("inventory"), expected_target)
        summary["inventoryComparison"] = compare_inventories(summary["baseline"], summary["finalInventory"])
        if summary["inventoryComparison"].get("restored") is not True:
            raise ProbeUnresolved("Final structural inventory restoration was not proved.", "inventory_not_restored")
        command("exit")
        summary.update(status="complete", phase="finished")
    except (Exception, KeyboardInterrupt) as error:
        kind = error.kind if isinstance(error, ProbeUnresolved) else "supervisor_error"
        session.mark_unresolved(kind)
        summary["status"] = "unresolved"
        summary["unresolved"] = {"kind": kind, "phase": summary["phase"],
            "caseId": case_id, "message": str(error)}
        if isinstance(error, ProbeUnresolved) and error.detail is not None:
            summary["unresolved"]["detail"] = error.detail
        # No finally cleanup, exit request, native retry or Portal termination follows.
    update(summary)
    return summary


def parse_args(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("executable", "project", "library", "output"):
        parser.add_argument("--" + name, type=Path, required=True)
    parser.add_argument("--pid", type=int, required=True)
    parser.add_argument("--run-id", required=True)
    parser.add_argument("--case", action="append")
    parser.add_argument("--inventory-only", action="store_true")
    parser.add_argument("--timeout-seconds", type=float, default=300)
    args = parser.parse_args(argv)
    if args.pid <= 0 or not 0 < args.timeout_seconds < float("inf"):
        parser.error("PID and timeout must be positive and finite.")
    if re.fullmatch(r"[A-Za-z0-9]{4,12}", args.run_id) is None:
        parser.error("run-id must be 4-12 ASCII letters/digits, matching the helper.")
    if args.inventory_only and args.case:
        parser.error("--inventory-only cannot be combined with --case.")
    try:
        select_cases(args.case)
    except ValueError as error:
        parser.error(str(error))
    return args


def helper_argv(args):
    return [str(args.executable), "--pid", str(args.pid), "--project", str(args.project),
        "--library", str(args.library), "--output", str(args.output / "native"), "--run-id", args.run_id]


class Journal:
    def __init__(self, output, metadata, emit):
        self.output, self.metadata, self.output_event = output, metadata, emit
        self.lock = threading.Lock()

    def append(self, name, text):
        with self.lock, (self.output / name).open("a", encoding="utf-8", newline="") as stream:
            stream.write(text)
            stream.flush()

    def record(self, name, value):
        self.append(name, json.dumps(value, ensure_ascii=False) + "\n")

    def emit(self, event):
        self.record("events.jsonl", event)
        # Full responses remain in files; console output stays useful during long API calls.
        keys = ("event", "id", "caseId", "command", "step", "boundary", "elapsedSeconds", "message", "ok",
            "status", "output", "helperPid")
        self.output_event({key: event[key] for key in keys if key in event})

    def update(self, summary):
        summary["metadata"] = self.metadata
        temporary = self.output / "summary.json.tmp"
        temporary.write_text(json.dumps(summary, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
        os.replace(temporary, self.output / "summary.json")


class ProcessTransport:
    def __init__(self, process, journal):
        self.process, self.journal = process, journal
        self.events = queue.Queue()
        self.readers = [threading.Thread(target=self._stdout, daemon=True),
            threading.Thread(target=self._stderr, daemon=True)]
        for reader in self.readers:
            reader.start()

    def _stdout(self):
        try:
            for line in self.process.stdout:
                self.journal.append("helper_stdout.jsonl", line)
                try:
                    self.events.put(json.loads(line))
                except ValueError:
                    self.events.put(ProbeUnresolved("Helper stdout contained invalid JSON.", "protocol_error"))
                    return
        except Exception as error:
            self.events.put(ProbeUnresolved("Helper stdout could not be captured.", "capture_error", str(error)))
        finally:
            self.events.put(None)

    def _stderr(self):
        try:
            for line in self.process.stderr:
                self.journal.append("helper_stderr.log", line)
        except Exception as error:
            self.events.put(ProbeUnresolved("Helper stderr could not be captured.", "capture_error", str(error)))

    def send(self, request):
        # Capture intent before writing; an I/O error never causes automatic replay.
        self.journal.record("requests.jsonl", request)
        self.process.stdin.write(json.dumps(request, ensure_ascii=False) + "\n")
        self.process.stdin.flush()

    def receive(self, timeout):
        event = self.events.get(timeout=timeout)
        if isinstance(event, Exception):
            raise event
        return event


def console_event(value):
    print(json.dumps(value, ensure_ascii=False), flush=True)


def execute(args, *, popen=subprocess.Popen, emit=console_event, repository=None):
    repository = Path(repository or Path(__file__).resolve().parents[3]).resolve()
    results = (repository / "TestResults").resolve()
    output = args.output.resolve()
    if not args.output.is_absolute() or not output.is_relative_to(results) or output == results:
        raise ValueError("--output must be a fresh absolute directory below this repository's TestResults.")
    for name, suffix in (("executable", ".exe"), ("project", ".ap21"), ("library", ".al21")):
        path = getattr(args, name).resolve(strict=True)
        if not path.is_file() or path.suffix.casefold() != suffix:
            raise ValueError("--" + name + " must name an existing " + suffix + " file.")
        setattr(args, name, path)
    args.output = output
    output.parent.mkdir(parents=True, exist_ok=True)
    output.mkdir()  # Exclusive creation protects every earlier run's evidence.
    for name in ("requests.jsonl", "helper_stdout.jsonl", "helper_stderr.log", "events.jsonl"):
        (output / name).touch(exist_ok=False)
    cases = [] if args.inventory_only else select_cases(args.case)
    metadata = {"portalPid": args.pid, "project": str(args.project), "library": str(args.library),
        "runId": args.run_id, "executable": str(args.executable), "timeoutSeconds": args.timeout_seconds,
        "selectedCases": [case["caseId"] for case in cases], "helperPid": None}
    journal = Journal(output, metadata, emit)
    summary = {"status": "running", "phase": "launch", "caseResults": []}
    journal.update(summary)
    process = None
    try:
        process = popen(helper_argv(args), stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE,
            text=True, encoding="utf-8", errors="replace", bufsize=1, shell=False,
            creationflags=subprocess.CREATE_NO_WINDOW if os.name == "nt" else 0)
        metadata["helperPid"] = process.pid
        journal.update(summary)
        transport = ProcessTransport(process, journal)
        session = Session(transport.send, transport.receive, journal.emit, clock=time.monotonic,
            timeout=args.timeout_seconds)
        summary = run_session(session, cases, inventory_only=args.inventory_only, on_update=journal.update,
            expected_target={"pid": args.pid, "project": str(args.project), "library": str(args.library)})
        if summary["status"] != "unresolved":
            try:
                code = process.wait(timeout=min(args.timeout_seconds, 30))
            except subprocess.TimeoutExpired as error:
                raise ProbeUnresolved("The exit response arrived but helper exit was not observed; no process was terminated.",
                    "helper_exit_timeout") from error
            metadata["helperExitCode"] = code
            for reader in transport.readers:
                reader.join(timeout=1)
            if code != 0:
                raise ProbeUnresolved("The helper exited with a nonzero status.", "helper_exit_failure", code)
    except (Exception, KeyboardInterrupt) as error:
        summary["status"] = "unresolved"
        summary["unresolved"] = {"kind": error.kind if isinstance(error, ProbeUnresolved) else "supervisor_error",
            "phase": summary["phase"], "message": str(error)}
        if isinstance(error, ProbeUnresolved) and error.detail is not None:
            summary["unresolved"]["detail"] = error.detail
    # An unresolved session is deliberately left alone: no cleanup, exit, wait or termination.
    journal.update(summary)
    journal.emit({"event": "supervisor_finished", "status": summary["status"], "output": str(output),
        "helperPid": metadata["helperPid"]})
    return summary


def main(argv=None):
    try:
        summary = execute(parse_args(argv))
    except (OSError, ValueError) as error:
        console_event({"event": "supervisor_error", "message": str(error)})
        return 2
    return 0 if summary["status"] in {"complete", "inventory_only_complete"} else 2


if __name__ == "__main__":
    sys.exit(main())
