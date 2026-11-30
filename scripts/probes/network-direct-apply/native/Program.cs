using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using Siemens.Engineering;
using Siemens.Engineering.HW;
using Siemens.Engineering.HW.Features;

internal static partial class Program
{
    private static int Main(string[] args)
    {
        Fixture.InstallResolver();
        try
        {
            var options = Parse(args);
            Run(options);
            return 0;
        }
        catch (Exception error)
        {
            Record(new { record = "stopped", exceptionType = error.GetType().FullName });
            return 1;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Run(Dictionary<string, string> options)
    {
        var caseName = options["--case"];
        var projectPath = options["--project"];
        var expectedHash = options["--project-sha256"];
        var pid = int.Parse(options["--pid"]);
        using var inputs = JsonDocument.Parse(File.ReadAllText(options["--inputs"]));
        var selector = caseName switch
        {
            "L1" => "add_network_device",
            "L2" or "L12badDelete" => "create_subnet",
            "L3" => "update_subnet",
            _ => "configure_network_device"
        };
        var operations = inputs.RootElement.GetProperty(caseName == "L12badDelete" ? "L12" : caseName)
            .GetProperty("operations").EnumerateArray().ToArray();
        var operation = operations.Single(candidate => RequiredString(candidate, "operation") == selector);
        Require(string.Equals(Fixture.Hash(projectPath), expectedHash, StringComparison.OrdinalIgnoreCase),
            "The saved fixture hash differs before attach.");

        var process = TiaPortal.GetProcesses().Single(candidate => candidate.Id == pid);
        using var portal = process.Attach();
        var disposed = 0;
        portal.Disposed += (_, _) => Interlocked.Exchange(ref disposed, 1);
        Action requirePortal = () => Require(Volatile.Read(ref disposed) == 0, "Portal was disposed unexpectedly.");
        var project = portal.Projects.Cast<Project>().Single(candidate => string.Equals(
            Path.GetFullPath(candidate.Path.FullName), projectPath, StringComparison.OrdinalIgnoreCase));
        Require(!project.IsModified && string.Equals(Fixture.Hash(projectPath), expectedHash, StringComparison.OrdinalIgnoreCase),
            "The attached fixture is modified or its saved hash differs.");
        Record(new { record = "start", caseName, pid, projectPathMatches = true, savedHashMatches = true, modified = false });

        var expected = caseName switch
        {
            "L12" => ProbeWrites(portal, project, operations, projectPath, expectedHash, requirePortal),
            "L1" or "L2" or "L4" or "L12badDelete" =>
                ProbeIncorrectWrite(caseName, portal, project, operation, projectPath, expectedHash, requirePortal),
            "L3" => ProbeRename(portal, project, operation, projectPath, expectedHash, requirePortal),
            _ => ProbeNode(caseName, portal, project, operation, projectPath, expectedHash, requirePortal)
        };
        Record(new { record = "case", caseName, expected });
        Require(expected, "The native outcome differs from the archived case.");
    }

    private static bool ProbeNode(string caseName, TiaPortal portal, Project project, JsonElement operation,
        string projectPath, string expectedHash, Action requirePortal)
    {
        var target = operation.GetProperty("target");
        var changes = operation.GetProperty("changes");
        var node = ResolveNode(project, target);
        var before = ObserveNode(node);
        Record(new { record = "before", before.Address, before.SubnetMask, before.SubnetId });

        var address = RequiredString(changes, "ipAddress");
        var isPartialCase = caseName == "L11c";
        var mask = isPartialCase ? RequiredString(changes, "subnetMask") : null;
        var subnet = isPartialCase ? ResolveSubnet(project, RequiredString(changes.GetProperty("subnet"), "subnetId")) : null;

        var addressError = Call("Node.SetAttribute(Address)", () => ((IEngineeringObject)node).SetAttribute("Address", address), requirePortal);
        string? maskError = null;
        string? connectError = null;
        if (isPartialCase && addressError is null)
        {
            maskError = Call("Node.SetAttribute(SubnetMask)", () => ((IEngineeringObject)node).SetAttribute("SubnetMask", mask!), requirePortal);
            if (maskError is null)
                connectError = Call("Node.ConnectToSubnet", () => node.ConnectToSubnet(subnet!), requirePortal);
        }

        var after = ObserveNode(ResolveNode(project, target));
        Record(new { record = "fresh", after.Address, after.SubnetMask, after.SubnetId, modified = project.IsModified });
        requirePortal();
        Fixture.RecordRestore(portal, project, projectPath, expectedHash, restored => Require(
            ObserveNode(ResolveNode(restored, target)) == before, "The restored node does not match the starting state."));
        return isPartialCase
            ? addressError is null && maskError is null && IsTargetInvocation(connectError)
                && after.Address == address && after.SubnetMask == mask && after.SubnetId == before.SubnetId
            : IsTargetInvocation(addressError) && after == before;
    }

    private static bool ProbeRename(TiaPortal portal, Project project, JsonElement operation,
        string projectPath, string expectedHash, Action requirePortal)
    {
        var subnetId = RequiredString(operation.GetProperty("target"), "subnetId");
        var desired = RequiredString(operation.GetProperty("subnetChanges"), "name");
        var before = ResolveSubnet(project, subnetId).Name;
        var collisionOwner = project.Subnets.Cast<Subnet>().Single(subnet => subnet.Name == desired);
        Require(SubnetId(collisionOwner) != subnetId, "The requested name must belong to another subnet.");
        Record(new { record = "before", name = before, requestedName = desired, existingNameOwner = true });

        string? renameError;
        using (var exclusive = portal.ExclusiveAccess("Direct Network evidence"))
        using (var transaction = exclusive.Transaction(project, "Direct subnet rename evidence"))
        {
            var target = ResolveSubnet(project, subnetId);
            Require(target.Name == before, "Subnet identity changed before the native setter.");
            renameError = Call("Subnet.Name", () => target.Name = desired, requirePortal);
            if (renameError is null)
                Call("Transaction.CommitOnDispose", () => transaction.CommitOnDispose(), requirePortal, reportRefusal: false);
        }

        var after = ResolveSubnet(project, subnetId).Name;
        Record(new { record = "fresh", name = after, modified = project.IsModified });
        requirePortal();
        Fixture.RecordRestore(portal, project, projectPath, expectedHash, restored => Require(
            ResolveSubnet(restored, subnetId).Name == before, "The restored subnet name does not match the starting state."));
        return renameError is null && after == before && after != desired;
    }

    private static string? Call(string name, Action operation, Action requirePortal, bool reportRefusal = true)
    {
        requirePortal();
        Record(new { record = "begin", call = name });
        try
        {
            operation();
        }
        catch (EngineeringException ex) when (reportRefusal)
        {
            requirePortal();
            Record(new { record = "native", call = name, outcome = "threw", exceptionType = ex.GetType().FullName });
            return ex.GetType().Name;
        }
        requirePortal();
        Record(new { record = "native", call = name, outcome = "returned" });
        return null;
    }

    private static Node ResolveNode(Project project, JsonElement target)
    {
        var name = RequiredString(target, "deviceName");
        var devices = ProjectDevices(project)
            .Select(device => new { Device = device, Name = device.Name }).ToArray();
        Require(devices.All(device => !string.IsNullOrWhiteSpace(device.Name)), "A device identity is unreadable.");
        var selected = devices.Single(device => string.Equals(device.Name, name, StringComparison.OrdinalIgnoreCase)).Device;

        DeviceItem? owner = null;
        foreach (var segment in target.GetProperty("interfacePath").EnumerateArray())
        {
            var segmentName = RequiredString(segment, "name");
            var position = segment.GetProperty("positionNumber").GetInt32();
            var composition = owner is null ? selected.DeviceItems : owner.DeviceItems;
            owner = composition.Cast<DeviceItem>().Single(item => item.PositionNumber == position && item.Name == segmentName);
            if (segment.TryGetProperty("typeIdentifier", out var type) && type.ValueKind != JsonValueKind.Null)
                Require(owner.TypeIdentifier == type.GetString(), "The interface owner type differs.");
        }
        var network = (owner as IEngineeringServiceProvider)?.GetService<NetworkInterface>()
            ?? throw new InvalidOperationException("The exact path has no network interface service.");
        var id = RequiredString(target, "nodeId");
        var nodes = network.Nodes.Cast<Node>().Select(node => new { Node = node, Id = node.NodeId }).ToArray();
        Require(nodes.All(node => !string.IsNullOrWhiteSpace(node.Id)), "A node identity is unreadable.");
        return nodes.Single(node => node.Id == id).Node;
    }

    private static IEnumerable<Device> ProjectDevices(Project project) => project.Devices.Cast<Device>()
        .Concat(GroupDevices(project.DeviceGroups.Cast<DeviceUserGroup>()))
        .Concat(project.UngroupedDevicesGroup.Devices.Cast<Device>());

    private static IEnumerable<Device> GroupDevices(IEnumerable<DeviceUserGroup> groups)
    {
        foreach (var group in groups)
        {
            foreach (Device device in group.Devices)
                yield return device;
            foreach (var device in GroupDevices(group.Groups.Cast<DeviceUserGroup>()))
                yield return device;
        }
    }

    private static Subnet ResolveSubnet(Project project, string id) => project.Subnets.Cast<Subnet>()
        .Single(subnet => string.Equals(SubnetId(subnet), id, StringComparison.Ordinal));

    private static string SubnetId(Subnet subnet) => ((IEngineeringObject)subnet).GetAttribute("SubnetId") as string
        is { Length: > 0 } id ? id : throw new InvalidOperationException("A subnet identity is unreadable.");

    private static (string? Address, string? SubnetMask, string? SubnetId) ObserveNode(Node node)
    {
        var engineering = (IEngineeringObject)node;
        return (engineering.GetAttribute("Address") as string, engineering.GetAttribute("SubnetMask") as string,
            node.ConnectedSubnet is { } subnet ? SubnetId(subnet) : null);
    }

    private static Dictionary<string, string> Parse(string[] args)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var index = 0; index < args.Length; index++)
        {
            var key = args[index];
            options.Add(key, key == "--allow-discard" ? "true" : args[++index]);
        }
        Require(options.Count == 6 && options.ContainsKey("--allow-discard")
            && options["--case"] is "L1" or "L2" or "L3" or "L4" or "L11c" or "L12" or "L12badDelete" or "L13mini"
            && int.TryParse(options["--pid"], out var pid) && pid > 0
            && IsAbsolute(options["--project"]) && Path.GetExtension(options["--project"]).Equals(".ap21", StringComparison.OrdinalIgnoreCase)
            && IsAbsolute(options["--inputs"]) && options["--project-sha256"].Length == 64
            && options["--project-sha256"].All(Uri.IsHexDigit), "Invalid probe arguments.");
        options["--project"] = Path.GetFullPath(options["--project"]);
        return options;
    }

    private static bool IsAbsolute(string value) => Path.IsPathRooted(value)
        && string.Equals(value, Path.GetFullPath(value), StringComparison.OrdinalIgnoreCase);

    private static string RequiredString(JsonElement element, string name) => element.GetProperty(name).GetString()
        is { Length: > 0 } value ? value : throw new InvalidOperationException($"Missing input {name}.");

    private static bool IsTargetInvocation(string? exceptionType) => exceptionType == "EngineeringTargetInvocationException";

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static void Record<T>(T value)
    {
        Console.WriteLine(JsonSerializer.Serialize(value));
        Console.Out.Flush();
    }
}
