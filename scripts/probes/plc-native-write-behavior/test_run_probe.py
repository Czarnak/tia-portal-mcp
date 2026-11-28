"""Offline supervisor tests. No Portal, helper executable or subprocess is started."""

import copy
import importlib.util
import pathlib
import queue
import io
import json
import tempfile
import unittest
from unittest import mock

MODULE_PATH = pathlib.Path(__file__).with_name("run_probe.py")
SPEC = importlib.util.spec_from_file_location("native_plc_probe_runner", MODULE_PATH)
probe = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(probe)


def snapshot(**changes):
    value = {
        "complete": True, "exists": True, "markerPresent": False, "linked": False,
        "typeGuid": None, "versionGuid": None, "versionState": None, "isDefault": None,
        "contentSha256": "before-hash", "members": ["Base:INT"], "children": [],
        "siblings": [{"name": "Target", "kind": "FB"}], "error": None,
    }
    value.update(changes)
    return value


def result(**changes):
    value = {
        "caseId": "R-FB-Plain-Xml", "operation": "content", "route": "xml",
        "attemptedMarker": "ProbeMarker", "nativeAttempted": True, "nativeReturned": True,
        "nativeError": None, "portalLost": False, "mutationMayHaveOccurred": True,
        "before": snapshot(),
        "after": snapshot(markerPresent=True, members=["Base:INT", "ProbeMarker:BOOL"], contentSha256="after-hash"),
        "readBackComplete": True, "intendedChangeApplied": True,
        "confirmationEvents": [], "helperDeclinedConfirmation": False,
        "nativeResultState": None, "nativeReportedFailure": None, "nativeMessages": None,
        "unexpectedConfirmation": False, "generatedObjects": None,
        "ownedBefore": [{"name": "Target", "kind": "FB"}],
        "ownedAfter": [{"name": "Target", "kind": "FB"}], "ownedInventoryChanged": False,
    }
    value.update(changes)
    return value


def inventory(**changes):
    value = {
        "complete": True, "portalPid": 1234, "projectPath": "fixture.ap21",
        "projectIsModified": False,
        "library": {"path": "fixture.al21", "openedByHelper": True, "isModified": False},
        "baseline": {"plcs": [{"name": "PLC_1"}], "projectLibrary": [], "globalLibrary": []},
        "ownedRemaining": [],
    }
    value.update(changes)
    return value


class MatrixTests(unittest.TestCase):
    def test_default_is_exact_core_28_and_optional_rows_are_explicit(self):
        matrix = probe.build_matrix()
        selected = probe.select_cases()
        self.assertEqual(28, len(selected))
        self.assertEqual(18, sum(row["operation"] == "content" for row in selected))
        self.assertEqual(6, sum(row["operation"] == "delete" for row in selected))
        self.assertEqual(4, sum(row["operation"] == "delete_group" for row in selected))
        self.assertEqual(46, len(matrix))
        self.assertIn("R-UDT-InWork-Source-Edited", matrix)
        self.assertIn("R-FC-Committed-SimaticSD", matrix)
        self.assertIn("R-FB-Plain-Xml-LAD", matrix)

    def test_requested_cases_keep_order_and_duplicate_or_unknown_is_rejected(self):
        selected = probe.select_cases(["G-InWorkFC", "R-FB-Plain-Xml"])
        self.assertEqual(["G-InWorkFC", "R-FB-Plain-Xml"], [row["caseId"] for row in selected])
        with self.assertRaises(ValueError):
            probe.select_cases(["G-Plain", "G-Plain"])
        with self.assertRaises(ValueError):
            probe.select_cases(["not-a-case"])

    def test_default_runs_plain_then_committed_controls_before_inwork(self):
        ranks = {"plain": 0, "Committed": 1, "InWork": 2}
        observed = [ranks[row["state"]] for row in probe.select_cases()]
        self.assertEqual(sorted(observed), observed)


class ClassificationTests(unittest.TestCase):
    def assert_class(self, expected, value, stop=False):
        observed = probe.classify_result(value)
        self.assertEqual(expected, observed["classification"])
        self.assertEqual(stop, observed["stop"])
        return observed

    def test_returned_with_verified_requested_change_is_applied(self):
        observed = self.assert_class("applied", result())
        self.assertEqual("returned", observed["nativeOutcome"])
        self.assertEqual("intended_change_applied", observed["postconditionOutcome"])

    def test_link_loss_without_requested_change_does_not_claim_content_applied(self):
        before = snapshot(linked=True, typeGuid="type", versionGuid="v1", versionState="Committed")
        after = snapshot(markerPresent=False, contentSha256="changed")
        self.assert_class("changed_without_intended_change", result(before=before, after=after, intendedChangeApplied=False))

    def test_applied_content_with_link_loss_is_labelled_explicitly(self):
        before = snapshot(linked=True, typeGuid="type", versionGuid="v1", versionState="Committed")
        self.assert_class("applied_with_linkage_change", result(before=before))

    def test_explicit_returned_failure_is_not_silent_decline_or_roundtrip_success(self):
        for extra in [{}, {"intendedChangeKind": "roundTrip", "attemptedMarker": None, "route": "simaticSD"}]:
            with self.subTest(extra=extra):
                observed = self.assert_class("native_refusal", result(after=snapshot(), intendedChangeApplied=False,
                    nativeResultState="Failure", nativeReportedFailure=True, nativeMessages=["rejected"], **extra))
                self.assertEqual("returned_failure", observed["nativeOutcome"])

    def test_reported_failure_with_observed_changes_is_failed_with_changes(self):
        self.assert_class("failed_with_changes", result(nativeResultState="Failure", nativeReportedFailure=True))

    def test_roundtrip_linkage_change_has_no_changed_content_claim(self):
        before = snapshot(linked=True, typeGuid="type", versionGuid="v1", versionState="Committed")
        observed = self.assert_class("round_trip_returned_with_linkage_change", result(before=before,
            route="simaticSD", intendedChangeKind="roundTrip", attemptedMarker=None,
            after=snapshot(), intendedChangeApplied=False))
        self.assertEqual("round_trip_observation", observed["claimScope"])

    def test_generated_sibling_change_counts_even_when_target_marker_is_absent(self):
        observed = self.assert_class("failed_with_changes", result(nativeReturned=False,
            nativeError={"type": "EngineeringException"}, before=snapshot(siblings=["Target:FB"]),
            after=snapshot(siblings=["Target:FB", "Unexpected:DB"]), intendedChangeApplied=False))
        self.assertIn("siblings", observed["changedFields"])
        self.assertFalse(observed["exportHashChanged"])

    def test_real_helper_owned_inventory_receipt_detects_other_generated_objects(self):
        observed = self.assert_class("failed_with_changes", result(nativeReturned=False,
            nativeError={"type": "EngineeringException"}, after=snapshot(), intendedChangeApplied=False,
            ownedAfter=[{"name": "Target", "kind": "FB"}, {"name": "Unexpected", "kind": "DB"}],
            ownedInventoryChanged=True, generatedObjects=[{"Name": "Unexpected", "Type": "GlobalDB"}]))
        self.assertIn("ownedInventory", observed["changedFields"])

    def test_unexpected_confirmation_stops_without_implying_refusal(self):
        self.assert_class("unresolved", result(unexpectedConfirmation=True), stop=True)

    def test_unknown_native_result_state_is_unresolved_even_with_fresh_postcondition(self):
        for state in ["Warning", "Cancelled", "UnexpectedState"]:
            for applied in [False, True]:
                with self.subTest(state=state, applied=applied):
                    observed = self.assert_class("unresolved", result(nativeResultState=state,
                        after=result()["after"] if applied else snapshot(), intendedChangeApplied=applied), stop=True)
                    self.assertEqual("intended_change_applied" if applied else "intended_change_absent",
                        observed["postconditionOutcome"])

    def test_group_child_export_hash_and_export_filename_differences_are_diagnostic(self):
        before = snapshot(children=[snapshot(name="NestedFB", exportFile="observe-001.xml")])
        after = snapshot(children=[snapshot(name="NestedFB", exportFile="observe-002.xml", contentSha256="volatile")])
        observed = self.assert_class("native_refusal", result(operation="delete_group", attemptedMarker=None,
            before=before, after=after, nativeReturned=False, nativeError={"type": "EngineeringException"},
            intendedChangeApplied=False))
        self.assertFalse(observed["semanticFieldsChanged"])
        self.assertTrue(observed["exportHashChanged"])

    def test_group_child_member_or_empty_group_tree_change_is_semantic(self):
        before = snapshot(children=[snapshot(name="NestedFB")], groupTree={"groups": ["EmptyNested"]})
        for after in [snapshot(children=[snapshot(name="NestedFB", members=["Changed:BOOL"])],
                groupTree={"groups": ["EmptyNested"]}),
                snapshot(children=[snapshot(name="NestedFB")], groupTree={"groups": []})]:
            with self.subTest(after=after):
                self.assert_class("failed_with_changes", result(operation="delete_group", attemptedMarker=None,
                    before=before, after=after, nativeReturned=False, nativeError={"type": "EngineeringException"},
                    intendedChangeApplied=False))

    def test_non_object_snapshots_are_unresolved(self):
        for field in ["before", "after"]:
            with self.subTest(field=field):
                self.assert_class("unresolved", result(**{field: ["malformed"]}), stop=True)

    def test_native_exception_with_requested_change_absent_is_qualified_refusal(self):
        before = snapshot()
        observed = self.assert_class("native_refusal", result(
            nativeReturned=False, nativeError={"type": "EngineeringException", "message": "refused"},
            before=before, after=copy.deepcopy(before), intendedChangeApplied=False))
        self.assertEqual("exception", observed["nativeOutcome"])
        self.assertEqual("requested_postcondition_only", observed["claimScope"])
        self.assertNotIn("zeroChangeProven", observed)

    def test_exception_with_confirmed_changes_is_failed_with_changes(self):
        self.assert_class("failed_with_changes", result(
            nativeReturned=False, nativeError={"type": "EngineeringException", "message": "after write"}))

    def test_silent_decline_requires_fresh_complete_readback_and_real_changed_payload(self):
        same = snapshot()
        self.assert_class("silent_decline", result(after=same, intendedChangeApplied=False))
        for changes in [
            {"readBackComplete": False}, {"after": snapshot(complete=False)},
            {"before": snapshot(complete=False)}, {"attemptedMarker": ""},
            {"before": snapshot(markerPresent=True)},
        ]:
            with self.subTest(changes=changes):
                value = result(after=same, intendedChangeApplied=False)
                value.update(changes)
                self.assert_class("unresolved", value, stop=True)

    def test_hash_only_difference_is_diagnostic_and_does_not_overrule_marker_absence(self):
        observed = self.assert_class("native_refusal", result(
            nativeReturned=False, nativeError={"type": "EngineeringException"},
            after=snapshot(contentSha256="volatile-export-metadata"), intendedChangeApplied=False))
        self.assertTrue(observed["exportHashChanged"])
        self.assertFalse(observed["semanticFieldsChanged"])
        self.assertEqual("requested_postcondition_only", observed["claimScope"])

    def test_round_trip_does_not_claim_changed_content_or_silent_decline(self):
        observed = self.assert_class("round_trip_returned", result(
            route="simaticSD", intendedChangeKind="unchangedRoundTrip", attemptedMarker=None,
            after=snapshot(contentSha256="roundtrip-export"), intendedChangeApplied=False))
        self.assertEqual("round_trip_observation", observed["claimScope"])

    def test_helper_no_or_cancel_is_separate_from_native_refusal(self):
        for decision in ["No", "Cancel", "Abort"]:
            with self.subTest(decision=decision):
                observed = self.assert_class("confirmation_declined", result(
                    nativeReturned=False, nativeError={"type": "EngineeringUserAbortException"},
                    after=snapshot(), intendedChangeApplied=False,
                    helperDeclinedConfirmation=True,
                    confirmationEvents=[{"response": decision, "helperDeclined": True, "source": "authorised-owned-step"}]))
                self.assertEqual("declined", observed["confirmationOutcome"])

    def test_portal_loss_is_unresolved_without_inferred_crash_or_modal(self):
        observed = self.assert_class("portal_lost", result(portalLost=True, readBackComplete=False), stop=True)
        self.assertNotIn("crash", str(observed).lower())
        self.assertNotIn("modal", str(observed).lower())

    def test_delete_requires_verified_absence_not_a_hash_difference(self):
        self.assert_class("applied", result(operation="delete", attemptedMarker=None,
            after=snapshot(exists=False, markerPresent=None, linked=None, members=None), intendedChangeApplied=True))
        self.assert_class("silent_decline", result(operation="delete", attemptedMarker=None,
            after=snapshot(contentSha256="changed"), intendedChangeApplied=False))


class InventoryTests(unittest.TestCase):
    def test_structural_inventory_restore_ignores_dirty_and_helper_open_flags(self):
        before = inventory()
        after = inventory(projectIsModified=True,
            library={"path": "fixture.al21", "openedByHelper": False, "isModified": True})
        observed = probe.compare_inventories(before, after)
        self.assertTrue(observed["complete"])
        self.assertTrue(observed["restored"])

    def test_missing_or_incomplete_inventory_never_proves_restore(self):
        for after in [inventory(complete=False), inventory(baseline={}), inventory(ownedRemaining=None)]:
            with self.subTest(after=after):
                observed = probe.compare_inventories(inventory(), after)
                self.assertFalse(observed["complete"])
                self.assertIsNone(observed["restored"])

    def test_remaining_fixture_or_changed_inventory_is_not_restored(self):
        observed = probe.compare_inventories(inventory(), inventory(ownedRemaining=["owned-block"]))
        self.assertTrue(observed["complete"])
        self.assertFalse(observed["restored"])
        changed = inventory()
        changed["baseline"]["plcs"].append({"name": "Unexpected"})
        self.assertFalse(probe.compare_inventories(inventory(), changed)["restored"])


class FakeClock:
    def __init__(self):
        self.seconds = 0

    def __call__(self):
        return self.seconds


class TimedEvents:
    def __init__(self, clock, events=()):
        self.clock = clock
        self.events = list(events)

    def __call__(self, timeout):
        if not self.events:
            self.clock.seconds += timeout
            raise queue.Empty()
        delay, event = self.events[0]
        if delay > timeout:
            self.events[0] = (delay - timeout, event)
            self.clock.seconds += timeout
            raise queue.Empty()
        self.events.pop(0)
        self.clock.seconds += delay
        return event


class ProtocolTests(unittest.TestCase):
    def session(self, events=(), timeout=31):
        clock = FakeClock()
        sent, observed = [], []
        session = probe.Session(sent.append, TimedEvents(clock, events), observed.append,
            clock=clock, timeout=timeout)
        return session, sent, observed, clock

    def test_timeout_emits_pending_at_15_seconds_and_is_final_without_replay(self):
        session, sent, observed, clock = self.session()
        with self.assertRaises(probe.ProbeUnresolved) as failure:
            session.request("run", caseId="R-FB-Plain-Xml")
        self.assertEqual("timeout", failure.exception.kind)
        self.assertEqual(31, clock.seconds)
        self.assertEqual(2, sum(event["event"] == "pending" for event in observed))
        self.assertEqual(1, len(sent))
        self.assertEqual("run", sent[0]["command"])
        self.assertNotIn("crash", str(failure.exception).lower())
        self.assertNotIn("modal", str(failure.exception).lower())
        with self.assertRaises(probe.ProbeUnresolved):
            session.request("cleanup")
        self.assertEqual(1, len(sent))

    def test_progress_does_not_renew_the_request_deadline(self):
        progress = {"event": "progress", "id": "q0001", "step": "native", "boundary": "before"}
        session, sent, observed, clock = self.session([(14, progress), (14, progress)])
        with self.assertRaises(probe.ProbeUnresolved):
            session.request("run", caseId="R-FB-Plain-Xml")
        self.assertEqual(31, clock.seconds)
        self.assertEqual(2, sum(event["event"] == "progress" for event in observed))
        self.assertEqual(1, len(sent))

    def test_wrong_response_id_is_terminal_and_never_sends_cleanup(self):
        session, sent, _, _ = self.session([(0, {"event": "response", "id": "other", "ok": True, "result": {}})])
        with self.assertRaises(probe.ProbeUnresolved) as failure:
            session.request("run")
        self.assertEqual("protocol_error", failure.exception.kind)
        with self.assertRaises(probe.ProbeUnresolved):
            session.request("cleanup")
        self.assertEqual(1, len(sent))

    def test_stdout_close_is_not_classified_as_a_portal_crash(self):
        session, sent, _, _ = self.session([(0, None)])
        with self.assertRaises(probe.ProbeUnresolved) as failure:
            session.request("run")
        self.assertEqual("helper_stdout_closed", failure.exception.kind)
        self.assertEqual(1, len(sent))
        self.assertNotIn("crash", str(failure.exception).lower())

    def test_normal_ready_progress_and_response_are_serial(self):
        session, sent, observed, _ = self.session([
            (0, {"event": "ready", "inventory": inventory()}),
            (1, {"event": "progress", "id": "q0001", "step": "read", "boundary": "before"}),
            (1, {"event": "response", "id": "q0001", "ok": True, "result": inventory()}),
        ])
        ready = session.await_ready()
        response = session.request("inventory")
        self.assertIsInstance(ready, dict)
        self.assertEqual("ready", ready["event"])
        self.assertTrue(response["ok"])
        self.assertEqual("q0001", sent[0]["id"])
        self.assertEqual(["ready", "progress", "response"], [event["event"] for event in observed])


class FakeSession:
    def __init__(self, run_result=None, fail_at=None, incomplete_prepare=False, baseline=None):
        self.commands = []
        self.run_result = result() if run_result is None else run_result
        self.fail_at = fail_at
        self.incomplete_prepare = incomplete_prepare
        self.unresolved = None
        self.baseline = inventory() if baseline is None else baseline

    def await_ready(self):
        return {"event": "ready"}

    def request(self, command, **fields):
        self.commands.append((command, fields))
        if command == self.fail_at:
            raise probe.ProbeUnresolved("A helper response was not observed.")
        if command == "inventory":
            value = copy.deepcopy(self.baseline)
        elif command == "run":
            value = self.run_result
        elif command == "prepare" and self.incomplete_prepare:
            return {"ok": False, "error": {"type": "PreparationFailure"}}
        else:
            value = {}
        return {"ok": True, "result": value}

    def mark_unresolved(self, reason):
        self.unresolved = reason


class RunnerTests(unittest.TestCase):
    def test_normal_run_has_explicit_cleanup_final_inventory_and_exit(self):
        session = FakeSession()
        summary = probe.run_session(session, probe.select_cases(["R-FB-Plain-Xml"]))
        self.assertEqual(["inventory", "prepare", "run", "cleanup", "inventory", "exit"],
            [command for command, _ in session.commands])
        self.assertEqual("complete", summary["status"])
        self.assertTrue(summary["inventoryComparison"]["restored"])
        self.assertEqual("applied", summary["caseResults"][0]["assessment"]["classification"])

    def test_incomplete_readback_stops_without_cleanup_or_exit(self):
        session = FakeSession(run_result=result(readBackComplete=False))
        summary = probe.run_session(session, probe.select_cases(["R-FB-Plain-Xml", "R-FC-Plain-Xml"]))
        self.assertEqual("unresolved", summary["status"])
        self.assertEqual(["inventory", "prepare", "run"], [command for command, _ in session.commands])
        self.assertIsNotNone(session.unresolved)

    def test_native_timeout_never_replays_runs_next_case_or_cleans_up(self):
        session = FakeSession(fail_at="run")
        summary = probe.run_session(session, probe.select_cases(["R-FB-Plain-Xml", "R-FC-Plain-Xml"]))
        self.assertEqual("unresolved", summary["status"])
        self.assertEqual(["inventory", "prepare", "run"], [command for command, _ in session.commands])
        self.assertEqual("run", summary["unresolved"]["phase"])

    def test_prepare_failure_is_not_a_native_refusal_and_does_not_auto_cleanup(self):
        session = FakeSession(incomplete_prepare=True)
        summary = probe.run_session(session, probe.select_cases(["R-FB-Plain-Xml"]))
        self.assertEqual("unresolved", summary["status"])
        self.assertEqual(["inventory", "prepare"], [command for command, _ in session.commands])
        self.assertEqual("prepare", summary["unresolved"]["phase"])

    def test_inventory_only_never_prepares_runs_or_cleans_up(self):
        session = FakeSession()
        summary = probe.run_session(session, [], inventory_only=True)
        self.assertEqual("inventory_only_complete", summary["status"])
        self.assertEqual(["inventory", "exit"], [command for command, _ in session.commands])

    def test_wrong_target_inventory_stops_before_preparing_any_fixture(self):
        session = FakeSession(baseline=inventory(portalPid=9999))
        summary = probe.run_session(session, probe.select_cases(["R-FB-Plain-Xml"]),
            expected_target={"pid": 1234, "project": "fixture.ap21", "library": "fixture.al21"})
        self.assertEqual("unresolved", summary["status"])
        self.assertEqual(["inventory"], [command for command, _ in session.commands])


class FakeProcess:
    def __init__(self, events, *, exit_code=0, wait_timeout=False):
        self.pid = 4321
        self.stdin = io.StringIO()
        self.stdout = io.StringIO("".join(json.dumps(event) + "\n" for event in events))
        self.stderr = io.StringIO("helper diagnostic\n")
        self.exit_code = exit_code
        self.wait_timeout = wait_timeout
        self.wait_calls = []
        self.kill_calls = 0

    def wait(self, timeout):
        self.wait_calls.append(timeout)
        if self.wait_timeout:
            raise probe.subprocess.TimeoutExpired("fake-helper", timeout)
        return self.exit_code

    def poll(self):
        return None

    def kill(self):
        self.kill_calls += 1
        raise AssertionError("The supervisor must never kill a helper or Portal.")

    terminate = kill


def helper_events(native=None, *, inventory_only=False):
    values = [inventory(), {}] if inventory_only else [inventory(),
        {"prepared": True, "supported": True, "readBackComplete": True},
        native or result(), {}, inventory(), {}]
    return [{"event": "ready"}] + [{"event": "response", "id": f"q{number:04d}",
        "ok": True, "result": value, "error": None} for number, value in enumerate(values, 1)]


class CommandLineTests(unittest.TestCase):
    def args(self, root, **changes):
        executable = root / "helper.exe"
        executable.touch(exist_ok=True)
        project, library = root / "fixture.ap21", root / "fixture.al21"
        project.touch(exist_ok=True)
        library.touch(exist_ok=True)
        values = {"executable": executable, "pid": 1234, "project": project, "library": library,
            "output": root / "TestResults" / "run", "run_id": "abc12345", "timeout_seconds": 300,
            "case": ["R-FB-Plain-Xml"]}
        values.update(changes)
        argv = []
        for key, value in values.items():
            option = "--" + key.replace("_", "-")
            if isinstance(value, list):
                for item in value:
                    argv.extend([option, str(item)])
            elif value is True:
                argv.append(option)
            elif value is not False:
                argv.extend([option, str(value)])
        return probe.parse_args(argv)

    def test_cli_validates_positive_pid_deadline_and_safe_run_id(self):
        with tempfile.TemporaryDirectory() as temp:
            root = pathlib.Path(temp)
            with mock.patch("sys.stderr", new=io.StringIO()):
                for changes in [{"pid": 0}, {"timeout_seconds": 0}, {"run_id": "../bad"},
                        {"run_id": "é123"}, {"inventory_only": True}]:
                    with self.subTest(changes=changes), self.assertRaises(SystemExit):
                        self.args(root, **changes)

    def test_helper_argv_uses_new_native_child_and_exact_explicit_target(self):
        with tempfile.TemporaryDirectory() as temp:
            root = pathlib.Path(temp)
            args = self.args(root)
            argv = probe.helper_argv(args)
            self.assertIsInstance(argv, list)
            self.assertEqual(str(root / "helper.exe"), argv[0])
            self.assertEqual(str(root / "TestResults" / "run" / "native"), argv[argv.index("--output") + 1])
            self.assertEqual("1234", argv[argv.index("--pid") + 1])
            self.assertEqual(str(root / "fixture.ap21"), argv[argv.index("--project") + 1])

    def test_normal_execution_captures_requests_streams_and_atomic_summary(self):
        with tempfile.TemporaryDirectory() as temp:
            root = pathlib.Path(temp)
            args = self.args(root)
            events = helper_events()
            for event in events:
                if isinstance(event.get("result"), dict) and "portalPid" in event["result"]:
                    event["result"].update(projectPath=str(args.project))
                    event["result"]["library"]["path"] = str(args.library)
            child = FakeProcess(events)
            launcher, emitted = mock.Mock(return_value=child), []
            summary = probe.execute(args, popen=launcher, emit=emitted.append, repository=root)
            self.assertIsInstance(summary, dict)
            self.assertEqual("complete", summary["status"])
            self.assertEqual(1, launcher.call_count)
            self.assertFalse(launcher.call_args.kwargs.get("shell", False))
            requests = [json.loads(line) for line in (args.output / "requests.jsonl").read_text().splitlines()]
            self.assertEqual(["inventory", "prepare", "run", "cleanup", "inventory", "exit"],
                [request["command"] for request in requests])
            stored = json.loads((args.output / "summary.json").read_text())
            self.assertEqual("complete", stored["status"])
            self.assertEqual(4321, stored["metadata"]["helperPid"])
            self.assertIn('"event": "ready"', (args.output / "helper_stdout.jsonl").read_text())
            self.assertIn("helper diagnostic", (args.output / "helper_stderr.log").read_text())
            self.assertTrue(emitted)
            self.assertFalse((args.output / "summary.json.tmp").exists())
            self.assertEqual(0, child.kill_calls)

    def test_unresolved_attempt_never_waits_kills_cleans_or_exits(self):
        with tempfile.TemporaryDirectory() as temp:
            root = pathlib.Path(temp)
            args = self.args(root)
            events = helper_events(result(readBackComplete=False))[:4]
            events[1]["result"].update(projectPath=str(args.project))
            events[1]["result"]["library"]["path"] = str(args.library)
            child = FakeProcess(events)
            summary = probe.execute(args, popen=mock.Mock(return_value=child), emit=lambda event: None, repository=root)
            self.assertIsInstance(summary, dict)
            self.assertEqual("unresolved", summary["status"])
            self.assertEqual([], child.wait_calls)
            self.assertEqual(0, child.kill_calls)
            requests = [json.loads(line) for line in (args.output / "requests.jsonl").read_text().splitlines()]
            self.assertEqual(["inventory", "prepare", "run"], [request["command"] for request in requests])

    def test_existing_or_outside_results_output_never_launches(self):
        with tempfile.TemporaryDirectory() as temp:
            root = pathlib.Path(temp)
            existing = root / "TestResults" / "existing"
            existing.mkdir(parents=True)
            for output in [existing, root / "outside"]:
                with self.subTest(output=output):
                    launcher = mock.Mock()
                    with self.assertRaises((ValueError, FileExistsError)):
                        probe.execute(self.args(root, output=output), popen=launcher,
                            emit=lambda event: None, repository=root)
                    launcher.assert_not_called()

    def test_exit_timeout_records_unresolved_and_never_terminates(self):
        with tempfile.TemporaryDirectory() as temp:
            root = pathlib.Path(temp)
            args = self.args(root, case=[], inventory_only=True)
            events = helper_events(inventory_only=True)
            events[1]["result"].update(projectPath=str(args.project))
            events[1]["result"]["library"]["path"] = str(args.library)
            child = FakeProcess(events, wait_timeout=True)
            summary = probe.execute(args, popen=mock.Mock(return_value=child), emit=lambda event: None, repository=root)
            self.assertIsInstance(summary, dict)
            self.assertEqual("unresolved", summary["status"])
            self.assertEqual("helper_exit_timeout", summary["unresolved"]["kind"])
            self.assertEqual(0, child.kill_calls)


if __name__ == "__main__":
    unittest.main()
