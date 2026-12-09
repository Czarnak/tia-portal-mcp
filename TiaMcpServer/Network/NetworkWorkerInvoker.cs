using TiaMcpServer.Contracts.Network;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.Worker;

namespace TiaMcpServer.Network;

/// <summary>Dispatches validated dedicated network operations to the existing worker client.</summary>
public static class NetworkWorkerInvoker
{
    public static Task<WorkerCallResult> InvokeReadAsync(
        OpennessWorkerClient client,
        NetworkOperationRequest operation
    ) =>
        operation.Operation switch
        {
            "read_hardware_config" => client.ReadHardwareConfigAsync(
                deviceName: operation.DeviceName,
                plcName: operation.PlcName,
                includeIoDetails: operation.IncludeIoDetails ?? false,
                includeTagMatches: operation.IncludeTagMatches ?? false
            ),
            "search_equipment_catalog" => client.SearchEquipmentCatalogAsync(
                operation.Query!,
                maxResults: operation.MaxResults
            ),
            "list_network_objects" => client.ListNetworkObjectsAsync(
                operation.ObjectKinds!,
                operation.DeviceName,
                operation.PageSize,
                operation.Cursor
            ),
            "inspect_network_object" => client.InspectNetworkObjectAsync(
                MapSelector(operation.Target!),
                operation.AttributeNames
            ),
            _ => Task.FromResult(
                WorkerCallResult.Fail(
                    WorkerFailureCategories.ValidationError,
                    $"Unsupported network read operation '{operation.Operation}'."
                )
            ),
        };

    /// <summary>
    /// Maps the host's JSON-decorated <see cref="NetworkObjectTarget"/> to a fresh
    /// <see cref="NetworkObjectSelectorInfo"/> for the worker protocol. Every item-path segment
    /// is deep-copied so the worker request never holds a reference to the caller's mutable list.
    /// </summary>
    private static NetworkObjectSelectorInfo MapSelector(NetworkObjectTarget target) =>
        new NetworkObjectSelectorInfo
        {
            Kind = target.Kind,
            DeviceName = target.DeviceName,
            InterfacePath = target
                .InterfacePath?.Select(segment => new NetworkInterfacePathSegmentInfo
                {
                    Name = segment.Name,
                    PositionNumber =
                        segment.PositionNumber
                        ?? throw new InvalidOperationException(
                            "Validated network interface owner segment is missing positionNumber."
                        ),
                    TypeIdentifier = segment.TypeIdentifier,
                })
                .ToList(),
            ItemPath = target.ItemPath is null
                ? null
                : target
                    .ItemPath.Select(segment => new DeviceItemPathSegmentInfo
                    {
                        Index =
                            segment.Index
                            ?? throw new InvalidOperationException(
                                "Validated network selector path segment is missing index."
                            ),
                        Name = segment.Name,
                        PositionNumber =
                            segment.PositionNumber
                            ?? throw new InvalidOperationException(
                                "Validated network selector path segment is missing positionNumber."
                            ),
                        TypeIdentifier = segment.TypeIdentifier,
                    })
                    .ToList(),
            InterfaceName = target.InterfaceName,
            InterfaceType = target.InterfaceType,
            InterfaceOperatingMode = target.InterfaceOperatingMode,
            NodeId = target.NodeId,
            NodeIndex = target.NodeIndex,
            SubnetId = target.SubnetId,
            Number = target.Number,
            IoSystemIndex = target.IoSystemIndex,
            IoSystemName = target.IoSystemName,
            ConnectionIndex = target.ConnectionIndex,
            ConnectionType = target.ConnectionType,
            LocalConnectionName = target.LocalConnectionName,
            LocalConnectionId = target.LocalConnectionId,
        };

    public static Task<WorkerCallResult> InvokeWriteAsync(
        OpennessWorkerClient client,
        NetworkOperationRequest operation
    )
    {
        return operation.Operation switch
        {
            "add_network_device" => client.AddNetworkDeviceAsync(
                operation.TypeIdentifier!,
                operation.DeviceName!,
                operation.DeviceItemName ?? operation.DeviceName!
            ),
            "configure_network_device" => client.ConfigureNetworkDeviceAsync(
                MapSelector(operation.Target!),
                operation.Changes!.IpAddress,
                operation.Changes!.SubnetMask,
                operation.Changes!.PnDeviceName,
                operation.Changes!.PnDeviceNameAutoGeneration,
                operation.Changes!.Subnet?.SubnetId,
                operation.Changes!.IoSystem?.SubnetId,
                operation.Changes!.IoSystem?.Number
            ),
            "create_subnet" => client.CreateSubnetAsync(
                operation.Subnet!.Name!,
                operation.Subnet!.NetworkType!,
                operation.Subnet!.HighestAddress,
                operation.Subnet!.TransmissionSpeed
            ),
            "update_subnet" => client.UpdateSubnetAsync(
                operation.Target!.SubnetId!,
                operation.SubnetChanges?.Name,
                operation.SubnetChanges?.HighestAddress,
                operation.SubnetChanges?.TransmissionSpeed
            ),
            "delete_subnet" => client.DeleteSubnetAsync(operation.Target!.SubnetId!),
            _ => Task.FromResult(
                WorkerCallResult.Fail(
                    WorkerFailureCategories.ValidationError,
                    $"Unsupported network write operation '{operation.Operation}'."
                )
            ),
        };
    }
}
