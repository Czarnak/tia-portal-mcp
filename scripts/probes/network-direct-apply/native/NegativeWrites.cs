using System;
using System.Linq;
using System.Text.Json;
using Siemens.Engineering;
using Siemens.Engineering.HW;

internal static partial class Program
{
    private static bool ProbeIncorrectWrite(string caseName, TiaPortal portal, Project project, JsonElement operation,
        string projectPath, string expectedHash, Action requirePortal)
    {
        switch (caseName)
        {
            case "L1":
                return ProbeDuplicateDevice(portal, project, operation, projectPath, expectedHash, requirePortal);
            case "L2":
                return ProbeIncorrectSubnet(portal, project, operation, projectPath, expectedHash, requirePortal,
                    repeatDelete: false);
            case "L4":
                return ProbeDuplicateAddress(portal, project, operation, projectPath, expectedHash, requirePortal);
            case "L12badDelete":
                return ProbeIncorrectSubnet(portal, project, operation, projectPath, expectedHash, requirePortal,
                    repeatDelete: true);
            default:
                throw new ArgumentOutOfRangeException(nameof(caseName));
        }
    }

    private static bool ProbeDuplicateDevice(TiaPortal portal, Project project, JsonElement operation,
        string projectPath, string expectedHash, Action requirePortal)
    {
        var name = RequiredString(operation, "deviceName");
        var type = RequiredString(operation, "typeIdentifier");
        var itemName = RequiredString(operation, "deviceItemName");
        var before = DeviceInventory(project);
        Require(before.Count(deviceName => string.Equals(deviceName, name, StringComparison.OrdinalIgnoreCase)) == 1,
            "The duplicate-device case requires exactly one existing device with the requested name.");
        Record(new { record = "before", requestedName = name, deviceNames = before });

        Device? returned = null;
        Call("Project.Devices.CreateWithItem", () => returned = project.Devices.CreateWithItem(type, itemName, name), requirePortal);
        var after = DeviceInventory(project);
        Record(new { record = "fresh", operation = "add_network_device", returnedName = returned?.Name, deviceNames = after,
            inventoryUnchanged = after.SequenceEqual(before), modified = project.IsModified });

        requirePortal();
        Fixture.RecordRestore(portal, project, projectPath, expectedHash, restored => Require(
            DeviceInventory(restored).SequenceEqual(before), "The restored device inventory differs from the starting state."));
        return true;
    }

    private static bool ProbeIncorrectSubnet(TiaPortal portal, Project project, JsonElement operation,
        string projectPath, string expectedHash, Action requirePortal, bool repeatDelete)
    {
        var subnet = operation.GetProperty("subnet");
        var name = RequiredString(subnet, "name");
        Require(RequiredString(subnet, "networkType") == "Ethernet", "This archived scenario requires an Ethernet subnet.");
        var before = SubnetInventory(project);
        Require(before.Count(entry => string.Equals(entry.Name, name, StringComparison.OrdinalIgnoreCase)) == (repeatDelete ? 0 : 1),
            "The requested subnet name does not meet the case precondition.");
        Record(new { record = "before", requestedName = name, subnets = DescribeSubnets(before) });

        Subnet? created = null;
        var createError = RunSubnetTransaction(portal, project, "Create subnet", () => Call("Project.Subnets.Create",
            () => created = project.Subnets.Create("System:Subnet.Ethernet", name), requirePortal), requirePortal);
        var after = SubnetInventory(project);
        var createdId = created is null ? null : SubnetId(created);
        Record(new { record = "fresh", operation = "create_subnet", returnedSubnetId = createdId,
            subnets = DescribeSubnets(after), inventoryUnchanged = after.SequenceEqual(before), modified = project.IsModified });

        // The deliberately stale handle must refer to the exact subnet created and deleted by this run.
        var setupVerified = false;
        if (repeatDelete && createError is null && created is { } owned && createdId is { } id
            && !before.Any(entry => entry.Id == id) && after.Count(entry => entry.Id == id && entry.Name == name) == 1)
        {
            var deleteError = RunSubnetTransaction(portal, project, "Delete probe-owned subnet", () => Call("Subnet.Delete",
                () => ResolveSubnet(project, id).Delete(), requirePortal), requirePortal);
            var afterDelete = SubnetInventory(project);
            Record(new { record = "fresh", operation = "delete_subnet_setup", subnets = DescribeSubnets(afterDelete),
                inventoryUnchanged = afterDelete.SequenceEqual(before), modified = project.IsModified });
            if (deleteError is null && afterDelete.SequenceEqual(before))
            {
                RunSubnetTransaction(portal, project, "Delete probe-owned stale subnet", () => CallStaleDelete(owned, requirePortal),
                    requirePortal);
                var afterRepeat = SubnetInventory(project);
                Record(new { record = "fresh", operation = "delete_subnet", subnets = DescribeSubnets(afterRepeat),
                    inventoryUnchanged = afterRepeat.SequenceEqual(before), modified = project.IsModified });
                setupVerified = true;
            }
        }

        requirePortal();
        Fixture.RecordRestore(portal, project, projectPath, expectedHash, restored => Require(
            SubnetInventory(restored).SequenceEqual(before), "The restored subnet inventory differs from the starting state."));
        return !repeatDelete || setupVerified;
    }

    private static object DescribeSubnets((string Id, string Name)[] subnets) =>
        subnets.Select(subnet => new { subnetId = subnet.Id, name = subnet.Name }).ToArray();

    private static string? CallStaleDelete(Subnet subnet, Action requirePortal)
    {
        const string call = "Subnet.Delete (stale handle)";
        requirePortal();
        Record(new { record = "begin", call });
        try
        {
            subnet.Delete();
        }
        catch (Exception ex) when (ex is not NonRecoverableException && (ex is EngineeringException or InvalidOperationException))
        {
            requirePortal();
            Record(new { record = "native", call, outcome = "threw", exceptionType = ex.GetType().FullName });
            return ex.GetType().Name;
        }
        requirePortal();
        Record(new { record = "native", call, outcome = "returned" });
        return null;
    }

    private static bool ProbeDuplicateAddress(TiaPortal portal, Project project, JsonElement operation,
        string projectPath, string expectedHash, Action requirePortal)
    {
        var target = operation.GetProperty("target");
        var otherTarget = operation.GetProperty("otherTarget");
        var address = RequiredString(operation.GetProperty("changes"), "ipAddress");
        var node = ResolveNode(project, target);
        var otherNode = ResolveNode(project, otherTarget);
        var before = ObserveNode(node);
        var otherBefore = ObserveNode(otherNode);
        Require(!Equals(node, otherNode) && before.Address != address && otherBefore.Address == address,
            "The duplicate-address case requires another exact node to hold the requested address.");
        Record(new { record = "before", requestedAddress = address, address = before.Address, otherAddress = otherBefore.Address });

        Call("Node.SetAttribute(Address)", () => ((IEngineeringObject)node).SetAttribute("Address", address), requirePortal);
        var after = ObserveNode(ResolveNode(project, target));
        var otherAfter = ObserveNode(ResolveNode(project, otherTarget));
        Record(new { record = "fresh", operation = "configure_network_device", address = after.Address,
            otherAddress = otherAfter.Address, duplicateAddress = after.Address == address && otherAfter.Address == address,
            targetUnchanged = after == before, otherUnchanged = otherAfter == otherBefore, modified = project.IsModified });

        requirePortal();
        Fixture.RecordRestore(portal, project, projectPath, expectedHash, restored => Require(
            ObserveNode(ResolveNode(restored, target)) == before && ObserveNode(ResolveNode(restored, otherTarget)) == otherBefore,
            "The restored nodes do not match the starting state."));
        return true;
    }
}
