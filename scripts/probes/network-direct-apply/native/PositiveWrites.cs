using System;
using System.Linq;
using System.Text.Json;
using Siemens.Engineering;
using Siemens.Engineering.HW;

internal static partial class Program
{
    private static bool ProbeWrites(TiaPortal portal, Project project, JsonElement[] operations,
        string projectPath, string expectedHash, Action requirePortal)
    {
        var expectedOrder = new[] { "create_subnet", "add_network_device", "configure_network_device", "update_subnet", "delete_subnet" };
        Require(operations.Select(operation => RequiredString(operation, "operation")).SequenceEqual(expectedOrder),
            "L12 requires the archived write sequence.");

        var create = operations[0].GetProperty("subnet");
        var device = operations[1];
        var configure = operations[2].GetProperty("changes");
        var target = operations[2].GetProperty("target");
        var update = operations[3].GetProperty("subnetChanges");
        var subnetId = RequiredString(configure.GetProperty("subnet"), "subnetId");
        Require(RequiredString(create, "networkType") == "Ethernet" && create.EnumerateObject().Count() == 2
            && configure.EnumerateObject().Count() == 1 && update.EnumerateObject().Count() == 1
            && Enumerable.Range(3, 2).All(i => RequiredString(operations[i].GetProperty("target"), "subnetId") == subnetId),
            "L12 requires an Ethernet create, a subnet-only connection, and a rename and delete of the same existing subnet.");

        var newSubnetName = RequiredString(create, "name");
        var newDeviceName = RequiredString(device, "deviceName");
        var newItemName = RequiredString(device, "deviceItemName");
        var newItemType = RequiredString(device, "typeIdentifier");
        var newName = RequiredString(update, "name");
        var beforeSubnets = SubnetInventory(project);
        var beforeDevices = DeviceInventory(project);
        var beforeNode = ObserveNode(ResolveNode(project, target));
        var oldSubnetName = beforeSubnets.Single(subnet => subnet.Id == subnetId).Name;
        Require(newSubnetName != newName && beforeSubnets.All(subnet => subnet.Name != newSubnetName && subnet.Name != newName)
            && !beforeDevices.Contains(newDeviceName, StringComparer.OrdinalIgnoreCase) && beforeNode.SubnetId is null,
            "L12 requires unused names and an initially disconnected exact node.");
        Record(new { record = "before", targetSubnetId = subnetId, oldSubnetName, beforeNode.SubnetId,
            subnetCount = beforeSubnets.Length, deviceCount = beforeDevices.Length });

        // A known refusal or state mismatch stops the sequence, but the pinned fixture can still be discarded.
        var expected = CreatePositiveSubnet(portal, project, newSubnetName, requirePortal)
            && CreatePositiveDevice(project, newDeviceName, newItemName, newItemType, requirePortal)
            && ConnectPositiveNode(project, target, subnetId, requirePortal)
            && RenamePositiveSubnet(portal, project, subnetId, oldSubnetName, newName, requirePortal)
            && DeletePositiveSubnet(portal, project, target, subnetId, newName, requirePortal);
        requirePortal();
        Fixture.RecordRestore(portal, project, projectPath, expectedHash, restored => Require(
            SubnetInventory(restored).SequenceEqual(beforeSubnets)
            && DeviceInventory(restored).SequenceEqual(beforeDevices)
            && ObserveNode(ResolveNode(restored, target)) == beforeNode,
            "The restored subnet inventory, device inventory, or selected node differs from the starting state."));
        return expected;
    }

    private static bool CreatePositiveSubnet(TiaPortal portal, Project project, string name, Action requirePortal)
    {
        const string type = "System:Subnet.Ethernet";
        Subnet? returned = null;
        var error = RunSubnetTransaction(portal, project, "create_subnet",
            () => Call("Project.Subnets.Create", () => returned = project.Subnets.Create(type, name), requirePortal), requirePortal);
        var returnedId = returned is null ? null : SubnetId(returned);
        var observed = project.Subnets.Cast<Subnet>().SingleOrDefault(subnet => subnet.Name == name);
        var observedId = observed is null ? null : SubnetId(observed);
        var observedType = observed?.TypeIdentifier;
        var expected = error is null && returnedId is not null && observedId == returnedId && observedType == type;
        Record(new { record = "fresh", operation = "create_subnet", returnedId, observedId, observedType, expected });
        return expected;
    }

    private static bool CreatePositiveDevice(Project project, string name, string itemName, string itemType, Action requirePortal)
    {
        Device? returned = null;
        var error = Call("Project.Devices.CreateWithItem", () => returned = project.Devices.CreateWithItem(itemType, itemName, name), requirePortal);
        var returnedName = returned?.Name;
        var observed = ProjectDevices(project).SingleOrDefault(device => device.Name == name);
        var observedItem = observed?.DeviceItems.Cast<DeviceItem>().SingleOrDefault(item => item.Name == itemName);
        var observedType = observedItem?.TypeIdentifier;
        var expected = error is null && returnedName == name && observedType == itemType;
        Record(new { record = "fresh", operation = "add_network_device", returnedName, observedName = observed?.Name,
            observedItem = observedItem?.Name, observedType, expected });
        return expected;
    }

    private static bool ConnectPositiveNode(Project project, JsonElement target, string subnetId, Action requirePortal)
    {
        var node = ResolveNode(project, target);
        var subnet = ResolveSubnet(project, subnetId);
        var error = Call("Node.ConnectToSubnet", () => node.ConnectToSubnet(subnet), requirePortal);
        var connectedSubnetId = ObserveNode(ResolveNode(project, target)).SubnetId;
        var expected = error is null && connectedSubnetId == subnetId;
        Record(new { record = "fresh", operation = "configure_network_device", connectedSubnetId, expected });
        return expected;
    }

    private static bool RenamePositiveSubnet(TiaPortal portal, Project project, string subnetId, string oldName,
        string newName, Action requirePortal)
    {
        var error = RunSubnetTransaction(portal, project, "update_subnet", () =>
        {
            var subnet = ResolveSubnet(project, subnetId);
            Require(subnet.Name == oldName, "The subnet name differs immediately before rename.");
            return Call("Subnet.Name", () => subnet.Name = newName, requirePortal);
        }, requirePortal);
        var observedName = ResolveSubnet(project, subnetId).Name;
        var expected = error is null && observedName == newName;
        Record(new { record = "fresh", operation = "update_subnet", subnetId, observedName, expected });
        return expected;
    }

    private static bool DeletePositiveSubnet(TiaPortal portal, Project project, JsonElement target, string subnetId,
        string expectedName, Action requirePortal)
    {
        var error = RunSubnetTransaction(portal, project, "delete_subnet", () =>
        {
            var subnet = ResolveSubnet(project, subnetId);
            var node = ResolveNode(project, target);
            Require(subnet.Name == expectedName && node.ConnectedSubnet is { } connected && SubnetId(connected) == subnetId,
                "The exact renamed subnet and its selected connected node must agree immediately before deletion.");
            return Call("Subnet.Delete", () => subnet.Delete(), requirePortal);
        }, requirePortal);
        var exists = project.Subnets.Cast<Subnet>().Any(subnet => SubnetId(subnet) == subnetId);
        var deviceExists = ProjectDevices(project).Any(device => string.Equals(device.Name, RequiredString(target, "deviceName"),
            StringComparison.OrdinalIgnoreCase));
        var connectedSubnetId = deviceExists ? ObserveNode(ResolveNode(project, target)).SubnetId : null;
        var expected = error is null && !exists && deviceExists && connectedSubnetId is null;
        Record(new { record = "fresh", operation = "delete_subnet", subnetId, exists, deviceExists, connectedSubnetId, expected });
        return expected;
    }

    private static string? RunSubnetTransaction(TiaPortal portal, Project project, string operation,
        Func<string?> mutate, Action requirePortal)
    {
        requirePortal();
        using var exclusive = portal.ExclusiveAccess("Direct Network evidence");
        using var transaction = exclusive.Transaction(project, operation);
        var error = mutate();
        if (error is null)
            Call("Transaction.CommitOnDispose", () => transaction.CommitOnDispose(), requirePortal, reportRefusal: false);
        return error;
    }

    private static (string Id, string Name)[] SubnetInventory(Project project) => project.Subnets.Cast<Subnet>()
        .Select(subnet => (Id: SubnetId(subnet), Name: subnet.Name)).OrderBy(subnet => subnet.Id, StringComparer.Ordinal)
        .ThenBy(subnet => subnet.Name, StringComparer.Ordinal).ToArray();

    private static string[] DeviceInventory(Project project) => ProjectDevices(project).Select(device => device.Name)
        .OrderBy(name => name, StringComparer.Ordinal).ToArray();
}
