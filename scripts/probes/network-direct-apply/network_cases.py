"""October Network acceptance cases replayed against a frozen candidate."""

import json
from dataclasses import dataclass


CASE_NAMES = ("L11c", "L3", "L12", "L13mini", "L14")
ALL_WRITES = (
    "create_subnet", "add_network_device", "configure_network_device",
    "update_subnet", "delete_subnet",
)
WRITE_OPERATIONS = {
    "L11c": ("configure_network_device", "create_subnet"),
    "L3": ("update_subnet",),
    "L12": ALL_WRITES,
    "L13mini": ("create_subnet", "configure_network_device", "create_subnet"),
    "L14": ALL_WRITES,
}
WRITE_FIELDS = {
    "configure_network_device": {"target", "changes"},
    "create_subnet": {"subnet"},
    "update_subnet": {"target", "subnetChanges"},
    "delete_subnet": {"target"},
    "add_network_device": {"typeIdentifier", "deviceName", "deviceItemName"},
}
READS = {
    "L11c": (("landed", ("inspect_network_object", "read_hardware_config")),),
    "L3": (("postwrite-status", ()), ("landed", ("inspect_network_object",))),
    "L12": (("landed", ("read_hardware_config", "read_hardware_config")),),
    "L13mini": (("landed", ("inspect_network_object", "read_hardware_config")),),
    "L14": (("landed-hardware", ("read_hardware_config",)), ("landed-status", ())),
}
STATUSES = {
    "L11c": ("failed", "skipped"),
    "L3": ("failed",),
    "L12": ("succeeded",) * 5,
    "L13mini": ("succeeded", "failed", "skipped"),
}


@dataclass(frozen=True)
class Case:
    name: str
    write: tuple
    reads: tuple
    golden: dict


def require(condition, message):
    if not condition:
        raise ValueError(message)


def load_capture(capture_dir, label):
    return json.loads((capture_dir / f"{label}.json").read_text(encoding="utf-8-sig"))


def load_request(capture_dir, label, tool, names=(), *, preview=False):
    capture = load_capture(capture_dir, f"{label}-request")
    require(set(capture) == {"name", "arguments"} and capture["name"] == tool,
            f"{label}: expected {tool} request")
    arguments = capture["arguments"]
    keys = ({"operations"} if names else set()) | ({"dryRun"} if preview else set())
    require(isinstance(arguments, dict) and set(arguments) == keys,
            f"{label}: unexpected argument fields")
    if preview:
        require(arguments["dryRun"] is True, f"{label}: preview must set dryRun true")
    if names:
        operations = arguments["operations"]
        require(isinstance(operations, list)
                and tuple(op.get("operation") for op in operations) == names,
                f"{label}: unexpected operations")
        ids = [op.get("operationId") for op in operations]
        require(all(isinstance(operation_id, str) and operation_id for operation_id in ids)
                and len(ids) == len(set(ids)), f"{label}: invalid operation IDs")
        if tool == "network_write":
            for operation in operations:
                expected = {"operation", "operationId"} | WRITE_FIELDS[operation["operation"]]
                require(set(operation) == expected,
                        f"{label}: unexpected write operation fields")
    return arguments


def load_cases(capture_dir, selected=None):
    names = CASE_NAMES if selected is None else tuple(selected)
    require(names and set(names) <= set(CASE_NAMES) and len(names) == len(set(names)),
            "Choose one or more distinct Network cases")
    cases = []
    for name in names:
        preview = name == "L14"
        write_label = f"{name}-{'preview' if preview else 'write'}"
        arguments = load_request(
            capture_dir, write_label, "network_write", WRITE_OPERATIONS[name], preview=preview,
        )
        if name in {"L11c", "L13mini"}:
            changes = next(op["changes"] for op in arguments["operations"]
                           if op["operation"] == "configure_network_device")
            expected = {"ipAddress", "subnetMask", "subnet"} if name == "L11c" else {"ipAddress"}
            require(isinstance(changes, dict) and set(changes) == expected,
                    f"{write_label}: unexpected configure settings")
        if name == "L12":
            _, _, configure, rename, delete = arguments["operations"]
            require(configure["changes"]["subnet"]["subnetId"] == rename["target"]["subnetId"]
                    == delete["target"]["subnetId"], f"{write_label}: expected one shared subnet target")
        reads = []
        golden = {}
        for suffix, operations in READS[name]:
            label = f"{name}-{suffix}"
            tool = "network_read" if operations else "get_project_status"
            read_arguments = load_request(capture_dir, label, tool, operations)
            reads.append((label, tool, read_arguments))
            if name != "L14" and operations:
                golden[label] = read_items(load_capture(capture_dir, label)["structuredContent"], read_arguments, label)
        cases.append(Case(name, (write_label, arguments), tuple(reads), golden))
    return cases


def check_write(case, result):
    label, arguments = case.write
    document = result["structuredContent"]
    operations = arguments["operations"]
    ids = [op["operationId"] for op in operations]
    require(result.get("isError", False) is False and document["tool"] == "network_write"
            and document["error"] is None and document["omission"] is None,
            f"{label}: expected a complete Network response without a root error")
    if case.name == "L14":
        require(document["phase"] == "preview" and document["success"] is True
                and document["batch"] is None and document["verification"] is None,
                f"{label}: expected successful preview without execution")
        check_effects(document, ids, label)
        return

    require(document["phase"] == "applied" and document["success"] is (case.name == "L12"),
            f"{label}: unexpected execution phase or outcome")
    if document["contractVersion"] == "2.0":
        check_effects(document, ids, label)
    else:
        require(document["effects"] == [], f"{label}: apply returned descriptive effects")
        preview_guards = {"network_delete_connected_subnet", "network_state_unverifiable"}
        require(all(guard["id"] not in preview_guards for guard in document["guards"]),
                f"{label}: apply returned preview-only guards")
    batch = document["batch"]
    items = batch["operations"]
    statuses = STATUSES[case.name]
    require(batch["operationCount"] == len(ids)
            and [item["operationId"] for item in items] == ids
            and [item["operation"] for item in items] == [op["operation"] for op in operations]
            and tuple(item["status"] for item in items) == statuses
            and all(item["omission"] is None for item in items)
            and batch["counts"] == {"succeeded": statuses.count("succeeded"), "failed": statuses.count("failed"),
                                   "skipped": statuses.count("skipped"), "omitted": 0},
            f"{label}: unexpected item order, status, or omission")
    require(all(item["skipReason"] == "earlierOperationFailed" for item in items if item["status"] == "skipped"),
            f"{label}: unexpected reason for skipped item")
    expected = [(op_id, "superseded" if case.name == "L12" and i == 3 else "trusted")
                for i, (op_id, status) in enumerate(zip(ids, statuses)) if status == "succeeded"]
    verification = document["verification"]
    require(verification["success"] is True and verification["omission"] is None
            and [(item["operationId"], item["check"]) for item in verification["operations"]] == expected
            and all(item["success"] is True for item in verification["operations"]),
            f"{label}: unexpected verification or supersession")
    if case.name in {"L12", "L13mini"}:
        created = items[0]["result"]
        require(created["name"] == operations[0]["subnet"]["name"] and bool(created["subnetId"]),
                f"{label}: unexpected created subnet identity")
    if case.name == "L12":
        _, added, configured, renamed, deleted = (item["result"] for item in items)
        _, add, configure, rename, delete = operations
        require(added["deviceName"] == add["deviceName"] and added["typeIdentifier"] == add["typeIdentifier"]
                and configured["deviceName"] == configure["target"]["deviceName"]
                and configured["appliedSettings"] == {"Subnet": configure["changes"]["subnet"]["subnetId"]}
                and renamed["name"] == deleted["name"] == rename["subnetChanges"]["name"]
                and renamed["subnetId"] == deleted["subnetId"] == delete["target"]["subnetId"],
                f"{label}: unexpected device, configured connection, or subnet identity")
        return
    index = statuses.index("failed")
    item = items[index]
    failure = item["failure"]
    if case.name == "L3":
        requested = operations[0]["subnetChanges"]["name"]
        actual = attributes(case.golden["L3-landed"][0])["Name"]
        require(failure["category"] == "postcondition_failed" and failure.get("engineeringError") is None
                and item["result"] is None and requested != actual
                and requested in failure["message"] and actual in failure["message"],
                f"{label}: ignored rename did not fail with the requested and actual names")
        return
    applied = {}
    if case.name == "L11c":
        changes = operations[index]["changes"]
        applied = {"Address": changes["ipAddress"], "SubnetMask": changes["subnetMask"]}
    native = failure.get("engineeringError") or {}
    require(failure["category"] == "engineering_rejected"
            and native.get("type") == "EngineeringTargetInvocationException"
            and item["result"]["appliedSettings"] == applied
            and (case.name != "L11c" or "ConnectToSubnet" in native["message"]),
            f"{label}: unexpected native rejection or applied settings")


def check_effects(document, ids, label):
    require([effect["operationId"] for effect in document["effects"]] == ids
            and all(effect["effect"] is not None and effect["omission"] is None for effect in document["effects"]),
            f"{label}: missing or incomplete descriptive effects")


def read_items(document, arguments, label):
    reads = arguments["operations"]
    items = document["batch"]["operations"]
    require(document["success"] is True and document["error"] is None and document.get("omission") is None
            and [(item["operationId"], item["operation"]) for item in items]
            == [(read["operationId"], read["operation"]) for read in reads]
            and all(item["status"] == "succeeded" and item["omission"] is None
                    and item["result"] is not None for item in items),
            f"{label}: incomplete Network readback")
    return [item["result"] for item in items]


def attributes(result):
    return {item["name"]: item["value"]["value"] for item in result["attributes"]}


def topology(result):
    # An identifier allocated during replay can differ from the archived one.
    return (
        sorted((subnet["name"], subnet["networkType"]) for subnet in result["subnets"]),
        sorted(device["name"] for device in result["devices"]),
    )


def item_nodes(items):
    for item in items:
        for interface in item.get("networkInterfaces") or []:
            yield from interface.get("nodes") or []
        yield from item_nodes(item.get("items") or [])


def selected_node(result, target):
    # Readback path components can include type evidence outside the write identity.
    def identity(path):
        return [(part["name"], part["positionNumber"]) for part in path]

    target_path = identity(target["interfacePath"])
    nodes = [node for device in result["devices"] if device["name"] == target["deviceName"]
             for node in item_nodes(device["items"])
             if node["nodeId"] == target["nodeId"]
             and identity((node.get("selector") or {}).get("interfacePath") or []) == target_path]
    require(len(nodes) == 1, "Readback did not identify exactly one configured node")
    return nodes[0]


def check_landed(case, readbacks, baseline):
    for label, tool, arguments in case.reads:
        document = readbacks[label]
        if tool == "get_project_status":
            require(document["success"] is True and document["error"] is None
                    and document["result"]["value"]["isOpen"] is True
                    and document["result"]["value"]["isModified"] is False,
                    f"{label}: expected an open, unmodified fixture")
            continue
        landed = read_items(document, arguments, label)
        if case.name == "L14":
            hardware = baseline["batch"]["operations"][0]["result"] if "batch" in baseline else baseline
            require(landed[0] == hardware, f"{label}: preview changed the hardware inventory")
            continue
        golden = case.golden[label]
        for read, actual, expected in zip(arguments["operations"], landed, golden):
            actual_values, expected_values = (
                (attributes(actual), attributes(expected)) if read["operation"] == "inspect_network_object"
                else (topology(actual), topology(expected))
            )
            require(actual_values == expected_values, f"{label}: unexpected landed state for {read['operationId']}")
        if case.name in {"L11c", "L12", "L13mini"}:
            configure = next(op for op in case.write[1]["operations"]
                             if op["operation"] == "configure_network_device")
            hardware_index = 0 if case.name == "L12" else 1
            actual_node = selected_node(landed[hardware_index], configure["target"])
            expected_node = selected_node(golden[hardware_index], configure["target"])
            keys = ("ipAddress", "subnetMask", "pnDeviceName", "subnetName", "ioSystemName")
            require(all(actual_node[key] == expected_node[key] for key in keys),
                    f"{label}: unexpected settings or connections for the configured node")
