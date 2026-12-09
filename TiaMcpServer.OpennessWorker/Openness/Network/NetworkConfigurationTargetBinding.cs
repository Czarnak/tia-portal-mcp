using System.Text.Json;
using TiaMcpServer.Contracts.Json;
using TiaMcpServer.Contracts.Network;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OpennessWorker.Worker;

namespace TiaMcpServer.OpennessWorker.Openness.Network;

/// <summary>Validates the IPC selector authority and freezes it before worker project activity.</summary>
public static class NetworkConfigurationTargetBinding
{
    public static NetworkObjectSelectorInfo Resolve(WorkerRequest request)
    {
        var supplied = request.NetworkObjectTarget;
        if (
            supplied is not null
            && (
                request.DeviceName is not null
                    && !string.Equals(
                        request.DeviceName,
                        supplied.DeviceName,
                        StringComparison.OrdinalIgnoreCase
                    )
                || request.NodeId is not null
                    && !string.Equals(request.NodeId, supplied.NodeId, StringComparison.Ordinal)
            )
        )
            throw new WorkerOperationException(
                WorkerFailureCategories.ValidationError,
                "Top-level device/node identity conflicts with networkObjectTarget."
            );
        var target =
            supplied
            ?? new NetworkObjectSelectorInfo
            {
                Kind = NetworkObjectKinds.Node,
                DeviceName = request.DeviceName,
                NodeId = request.NodeId,
            };
        if (
            string.IsNullOrWhiteSpace(target.DeviceName)
            || string.IsNullOrWhiteSpace(target.NodeId)
            || (target.Kind is not null && target.Kind != NetworkObjectKinds.Node)
        )
            throw new WorkerOperationException(
                WorkerFailureCategories.ValidationError,
                "Configuration requires a deviceName and nodeId node selector."
            );
        if (
            request.IoSystemNumber.HasValue
            && !string.IsNullOrWhiteSpace(request.SubnetId)
            && !string.IsNullOrWhiteSpace(request.IoSystemSubnetId)
            && !string.Equals(request.SubnetId, request.IoSystemSubnetId, StringComparison.Ordinal)
        )
            throw new WorkerOperationException(
                WorkerFailureCategories.ValidationError,
                "SubnetId and IoSystemSubnetId must identify the same subnet."
            );
        return JsonSerializer.Deserialize<NetworkObjectSelectorInfo>(
            JsonSerializer.Serialize(target, WorkerJson.Envelope),
            WorkerJson.Envelope
        )!;
    }

    internal static bool MatchesObservedNode(
        NetworkObjectSelectorInfo prepared,
        NetworkObjectSelectorInfo current
    )
    {
        if (
            !string.Equals(prepared.DeviceName, current.DeviceName, StringComparison.Ordinal)
            || !string.Equals(prepared.NodeId, current.NodeId, StringComparison.Ordinal)
            || prepared.InterfacePath is not { Count: > 0 } path
            || current.InterfacePath is not { } currentPath
            || currentPath.Count != path.Count
        )
            return false;

        for (var index = 0; index < path.Count; index++)
        {
            var expected = path[index];
            var observed = currentPath[index];
            if (
                expected.PositionNumber != observed.PositionNumber
                || !string.Equals(expected.Name, observed.Name, StringComparison.Ordinal)
                || (
                    expected.TypeIdentifier is not null
                    && !string.Equals(
                        expected.TypeIdentifier,
                        observed.TypeIdentifier,
                        StringComparison.Ordinal
                    )
                )
            )
                return false;
        }

        return true;
    }
}
