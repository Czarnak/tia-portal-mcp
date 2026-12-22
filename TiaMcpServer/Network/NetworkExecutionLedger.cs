using TiaMcpServer.Contracts.Network;
using TiaMcpServer.Json;
using TiaMcpServer.Worker;

namespace TiaMcpServer.Network;

/// <summary>Records the identity and mutation evidence for each attempted item in caller order.</summary>
internal sealed class NetworkExecutionLedger
{
    private sealed record Entry(
        NetworkOperationRequest Item,
        NetworkWriteExecutionTargetInfo? Target,
        bool MayHaveChanged
    );

    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly List<NetworkOperationRequest> _items = [];

    public IReadOnlyList<NetworkOperationRequest> Items => _items;

    public void Record(NetworkOperationRequest item, WorkerCallResult result)
    {
        _entries.Add(
            item.OperationId,
            new(
                item,
                result.NetworkWriteExecution?.Target ?? RequestedDevice(item, result),
                NetworkWriteExecutionContract.MayHaveMutated(result)
            )
        );
        _items.Add(item);
    }

    // A device can be created while its name is unreadable. The requested name then identifies it.
    // A failed add stays unidentified: it may not have created the device.
    private static NetworkWriteExecutionTargetInfo? RequestedDevice(
        NetworkOperationRequest item,
        WorkerCallResult result
    ) =>
        result.Success && item.Operation == "add_network_device"
            ? new() { Kind = NetworkWriteExecutionTargetInfo.Device, DeviceName = item.DeviceName }
            : null;

    public bool MayHaveChanged(string operationId) => _entries[operationId].MayHaveChanged;

    public IReadOnlyList<string> ObjectKeys(NetworkOperationRequest item, bool asLater)
    {
        if (_entries[item.OperationId].Target is { } observed)
            return asLater
                ? [ObjectKey(observed)]
                : [ObjectKey(observed), .. ConnectedSubnetKeys(item)];
        if (!asLater)
            return [];

        return item.Operation switch
        {
            "configure_network_device" => _items
                .TakeWhile(earlier => earlier.OperationId != item.OperationId)
                .Select(earlier => _entries[earlier.OperationId])
                .Where(earlier => MatchesAttemptedNode(earlier, item.Target!))
                .Select(earlier => ObjectKey(earlier.Target!))
                .Distinct(StringComparer.Ordinal)
                .ToArray(),
            "update_subnet" or "delete_subnet" => [SubnetKey(item.Target!.SubnetId!)],
            _ => [],
        };
    }

    private static bool MatchesAttemptedNode(Entry earlier, NetworkObjectTarget requested)
    {
        if (
            earlier.Target
                is not {
                    Kind: NetworkWriteExecutionTargetInfo.Node,
                    InterfacePath: { } actualPath
                } actual
            || !string.Equals(
                actual.DeviceName,
                requested.DeviceName,
                StringComparison.OrdinalIgnoreCase
            )
            || actual.NodeId != requested.NodeId
        )
            return false;

        var prior = earlier.Item.Target!;
        if (
            Conflicts(prior.InterfaceName, requested.InterfaceName)
            || Conflicts(prior.NodeIndex, requested.NodeIndex)
        )
            return false;

        var requestedPath = requested.InterfacePath
            ?? requested
                .ItemPath?.Select(segment => new NetworkInterfacePathSegment
                {
                    Name = segment.Name,
                    PositionNumber = segment.PositionNumber,
                    TypeIdentifier = segment.TypeIdentifier,
                })
                .ToArray();
        if (requestedPath is null)
            return true;
        if (actualPath.Count != requestedPath.Count)
            return false;
        for (var index = 0; index < actualPath.Count; index++)
        {
            var segment = actualPath[index];
            var constraint = requestedPath[index];
            var earlierType = segment.TypeIdentifier
                ?? prior.InterfacePath?[index].TypeIdentifier
                ?? prior.ItemPath?[index].TypeIdentifier;
            if (
                segment.Name != constraint.Name
                || segment.PositionNumber != constraint.PositionNumber
                || Conflicts(earlierType, constraint.TypeIdentifier)
                || Conflicts(prior.ItemPath?[index].Index, requested.ItemPath?[index].Index)
            )
                return false;
        }
        return true;
    }

    private static bool Conflicts<T>(T known, T requested) =>
        known is not null
        && requested is not null
        && !EqualityComparer<T>.Default.Equals(known, requested);

    // A successful connection is verified on the subnet too, so a later change to that subnet
    // (for example its deletion) supersedes it. Failed items have no own verification entry.
    private static IEnumerable<string> ConnectedSubnetKeys(NetworkOperationRequest item) =>
        item.Operation != "configure_network_device"
            ? []
            : new[] { item.Changes?.Subnet?.SubnetId, item.Changes?.IoSystem?.SubnetId }
                .OfType<string>()
                .Distinct(StringComparer.Ordinal)
                .Select(SubnetKey);

    private static string DeviceKey(string deviceName) =>
        CanonicalJson.Serialize(new[] { "device", deviceName.ToUpperInvariant() });

    // Node keys extend their device key with '\n' (never present in serialized JSON), so the
    // verifier's prefix rule lets a later device-scoped change supersede earlier node changes.
    private static string ObjectKey(NetworkWriteExecutionTargetInfo target) =>
        target.Kind switch
        {
            NetworkWriteExecutionTargetInfo.Device => DeviceKey(target.DeviceName!),
            NetworkWriteExecutionTargetInfo.Node => DeviceKey(target.DeviceName!)
                + "\n"
                + CanonicalJson.Serialize(
                    new[]
                    {
                        "node",
                        target.NodeId!,
                        // Type evidence constrains selection without changing the stable owner identity.
                        NetworkInterfacePathEncoding.Encode(
                            target
                                .InterfacePath!.Select(
                                    segment => new NetworkInterfacePathSegmentInfo
                                    {
                                        Name = segment.Name,
                                        PositionNumber = segment.PositionNumber,
                                    }
                                )
                                .ToArray()
                        ),
                    }
                ),
            NetworkWriteExecutionTargetInfo.Subnet => SubnetKey(target.SubnetId!),
            _ => throw new InvalidOperationException("Unexpected Network execution target kind."),
        };

    private static string SubnetKey(string subnetId) =>
        CanonicalJson.Serialize(new[] { "subnet", subnetId });
}
