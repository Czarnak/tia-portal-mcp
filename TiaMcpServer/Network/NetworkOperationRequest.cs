using System.ComponentModel;
using System.Text.Json.Serialization;
using TiaMcpServer.OperationBatches;

namespace TiaMcpServer.Network;

/// <summary>
/// Strict request shape for one dedicated network operation. Only fields declared by the selected
/// operation are permitted by <see cref="NetworkOperationCatalog"/>.
///
/// <para>
/// Creation (<c>add_network_device</c>) stays flat because it names something that does not exist
/// yet. Configuration (<c>configure_network_device</c>) instead splits into an exact
/// <see cref="Target"/> — which existing object is being written — and <see cref="Changes"/> —
/// what to set on it. A null change member means "leave this alone"; there is no flat alias and no
/// compatibility converter, so a caller that still sends the legacy flat fields is rejected rather
/// than silently writing to a device-wide guess.
/// </para>
///
/// <para>
/// Phase 3 introspection adds two read operations: <c>list_network_objects</c> (paged discovery
/// driven by <see cref="ObjectKinds"/>) and <c>inspect_network_object</c> (attribute-level detail
/// driven by <see cref="Target"/>). The <see cref="Target"/> type is the same for both phases;
/// the selector shape enforced by the catalog differs by operation.
/// </para>
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class NetworkOperationRequest : IOperationBatchItem
{
    [Description(
        "Client-supplied unique identifier for this network operation; returned results are keyed by it."
    )]
    public string OperationId { get; set; } = string.Empty;

    [Description(
        "Network operation to run: read_hardware_config, search_equipment_catalog, add_network_device, configure_network_device, list_network_objects, inspect_network_object, create_subnet, update_subnet, or delete_subnet."
    )]
    public string Operation { get; set; } = string.Empty;

    [Description("Hardware catalog search query. Required by search_equipment_catalog.")]
    public string? Query { get; set; }

    [Description(
        "Optional result cap for search_equipment_catalog; must be 1 or greater when supplied."
    )]
    public int? MaxResults { get; set; }

    [Description("Exact equipment catalog type identifier. Required by add_network_device.")]
    public string? TypeIdentifier { get; set; }

    [Description(
        "Name for the new network device or device-scoped filter for list_network_objects. Required by add_network_device; for list_network_objects it is allowed only when every requested kind is deviceItem, networkInterface, node, or communicationConnection. For read_hardware_config: optional ordinal-ignore-case device filter — exactly one match reads only that device; zero or multiple matches report a non-fatal message and no devices. As a filter it names the station/root device as reported in read_hardware_config devices[].name, not a PLC/CPU device-item name; use plcName only for tag matching."
    )]
    public string? DeviceName { get; set; }

    [Description(
        "Optional device item name for add_network_device; defaults to deviceName when omitted."
    )]
    public string? DeviceItemName { get; set; }

    [Description(
        "Optional PLC software name for read_hardware_config tag matching. Exact ordinal match; when omitted, tag matching uses a PLC only when exactly one PLC exists. Blank when supplied is rejected."
    )]
    public string? PlcName { get; set; }

    [Description(
        "Optional read_hardware_config flag: when true, each device item carries structured ioDetails (addresses and channels). Defaults to false; detailed output can be large, so prefer deviceName filtering or split calls."
    )]
    public bool? IncludeIoDetails { get; set; }

    [Description(
        "Optional read_hardware_config flag: when true, each channel carries tagMatches resolved against the selected PLC's tag tables. Requires includeIoDetails=true; defaults to false."
    )]
    public bool? IncludeTagMatches { get; set; }

    [Description(
        "Exact existing object to configure or inspect. Required by configure_network_device and inspect_network_object."
    )]
    public NetworkObjectTarget? Target { get; set; }

    [Description(
        "Settings to change on the target. Required by configure_network_device; at least one change must be requested."
    )]
    public NetworkDeviceChanges? Changes { get; set; }

    // ------------------------------------------------------------------
    // Phase 3 introspection fields
    // ------------------------------------------------------------------

    [Description(
        "One or more network object kinds to enumerate. Required by list_network_objects. Valid values: deviceItem, networkInterface, node, subnet, ioSystem, communicationConnection."
    )]
    public IReadOnlyList<string>? ObjectKinds { get; set; }

    [Description(
        "Maximum number of objects to return in one page (1–200). Optional for read_hardware_config and list_network_objects."
    )]
    public int? PageSize { get; set; }

    [Description(
        "Opaque pagination cursor returned by a previous read_hardware_config or list_network_objects call. Optional for those operations."
    )]
    public string? Cursor { get; set; }

    [Description(
        "Attribute names to read on the inspected object. Optional for inspect_network_object; must be non-empty when supplied and must contain at most 200 unique names."
    )]
    public IReadOnlyList<string>? AttributeNames { get; set; }

    // ------------------------------------------------------------------
    // Phase 4 subnet lifecycle fields
    // ------------------------------------------------------------------

    [Description("Definition of the subnet to create. Required by create_subnet.")]
    public NetworkSubnetDefinition? Subnet { get; set; }

    [Description(
        "Settings to change on the targeted subnet. Required by update_subnet; at least one change must be requested."
    )]
    public NetworkSubnetChanges? SubnetChanges { get; set; }
}

/// <summary>
/// Names exactly one existing network object. Used both by configuration (Phase 2) and
/// by introspection (Phase 3). The <c>kind</c> field selects the selector shape; which
/// additional fields are required and which are inapplicable is enforced by the catalog.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class NetworkObjectTarget
{
    [Description(
        "Preferred node owner path from the device root to the item providing its NetworkInterface service. Nonempty; each segment requires nonblank name and nonnegative positionNumber, with optional nonblank typeIdentifier. Cannot be combined with itemPath."
    )]
    public IReadOnlyList<NetworkInterfacePathSegment>? InterfacePath { get; set; }

    [Description(
        "Network object kind. One of: deviceItem, networkInterface, node, subnet, ioSystem, communicationConnection. For configure_network_device, only 'node' or absent is accepted. For update_subnet and delete_subnet, kind is required and must be exactly 'subnet'."
    )]
    public string? Kind { get; set; }

    [Description(
        "Exact device name. Required for deviceItem, networkInterface, node, and communicationConnection kinds."
    )]
    public string? DeviceName { get; set; }

    [Description(
        "Path through the device item hierarchy. Required and non-empty for deviceItem, networkInterface, and communicationConnection kinds; every segment requires a non-negative index and positionNumber plus nonblank name and typeIdentifier."
    )]
    public IReadOnlyList<NetworkDeviceItemPathSegment>? ItemPath { get; set; }

    [Description(
        "Optional exact interface-name constraint for networkInterface kind or node kind with an owner path; must be nonblank when supplied."
    )]
    public string? InterfaceName { get; set; }

    [Description(
        "Network interface type (e.g. PROFINET, PROFIBUS). Optional for networkInterface kind."
    )]
    public string? InterfaceType { get; set; }

    [Description("Network interface operating mode. Optional for networkInterface kind.")]
    public string? InterfaceOperatingMode { get; set; }

    [Description(
        "Exact nodeId reported by read_hardware_config. Required for node kind and configure_network_device."
    )]
    public string? NodeId { get; set; }

    [Description(
        "Optional nonnegative consistency index within the selected owner's nodes. Required with legacy itemPath for node kind; optional with interfacePath. Requires an owner path."
    )]
    public int? NodeIndex { get; set; }

    [Description(
        "Exact subnetId reported by read_hardware_config. Required for subnet and ioSystem kinds."
    )]
    public string? SubnetId { get; set; }

    [Description("Non-negative IO system number within its subnet. Required for ioSystem kind.")]
    public int? Number { get; set; }

    [Description(
        "Optional zero-based sibling index captured from the owning subnet's IO-system collection; used to disambiguate duplicate numbers and must be non-negative when supplied."
    )]
    public int? IoSystemIndex { get; set; }

    [Description(
        "Optional captured IO system name evidence for ioSystem kind; used to disambiguate duplicate numbers and must be nonblank when supplied."
    )]
    public string? IoSystemName { get; set; }

    [Description(
        "Non-negative connection index within the owning device item composition. Required for communicationConnection kind."
    )]
    public int? ConnectionIndex { get; set; }

    [Description(
        "Connection type. Required for communicationConnection. Valid values: S7Connection, FdlConnection, IsoConnection, IsoOnTcpConnection, PtpConnection, TcpConnection, UdpConnection, HmiConnection."
    )]
    public string? ConnectionType { get; set; }

    [Description(
        "Local connection name. Required for communicationConnection and must be nonblank."
    )]
    public string? LocalConnectionName { get; set; }

    [Description(
        "Local connection identifier. Required for S7Connection, FdlConnection, IsoConnection, IsoOnTcpConnection, PtpConnection, TcpConnection, and UdpConnection; not applicable to HmiConnection."
    )]
    public string? LocalConnectionId { get; set; }
}

/// <summary>
/// One segment of the path through a device's item hierarchy. Strict — unknown fields
/// are rejected to prevent silent misidentification.
///
/// <para>
/// Carries the same four evidence fields as <see cref="TiaMcpServer.Contracts.Network.DeviceItemPathSegmentInfo"/>
/// so a selector embedded in a <c>read_hardware_config</c> result can be forwarded directly into an
/// inspect request without field transformation.
/// </para>
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class NetworkDeviceItemPathSegment
{
    [Description("Zero-based sibling index within the parent device item composition.")]
    public int? Index { get; set; }

    [Description("Name of the module at this level of the device hierarchy.")]
    public string Name { get; set; } = string.Empty;

    [Description("Position number of the module at this level of the device hierarchy.")]
    public int? PositionNumber { get; set; }

    [Description("Type identifier of the module at this level of the device hierarchy.")]
    public string TypeIdentifier { get; set; } = string.Empty;
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class NetworkInterfacePathSegment
{
    [Description("Exact ordinal name of the item at this owner-path level; required and nonblank.")]
    public string Name { get; set; } = string.Empty;

    [Description("Position number at this owner-path level; required and nonnegative.")]
    public int? PositionNumber { get; set; }

    [Description(
        "Optional captured type identifier used as an extra consistency constraint; nonblank when supplied."
    )]
    public string? TypeIdentifier { get; set; }
}

/// <summary>What to set on the targeted node. Every member is optional; null means no change.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class NetworkDeviceChanges
{
    [Description("New IP address for the targeted node. Omit to leave it unchanged.")]
    public string? IpAddress { get; init; }

    [Description("New subnet mask for the targeted node. Omit to leave it unchanged.")]
    public string? SubnetMask { get; init; }

    [Description("New PROFINET device name for the targeted node. Omit to leave it unchanged.")]
    public string? PnDeviceName { get; init; }

    [Description(
        "Optional boolean for the node's 'Generate PROFINET device name automatically' setting, written before pnDeviceName. Pass false together with pnDeviceName when the node generates its name automatically; otherwise that request fails before any change. Omit to leave it unchanged."
    )]
    public bool? PnDeviceNameAutoGeneration { get; init; }

    [Description("Subnet to connect the targeted node to. Omit to leave the connection unchanged.")]
    public NetworkSubnetTarget? Subnet { get; init; }

    [Description(
        "IO system to attach the targeted node to. Omit to leave the attachment unchanged."
    )]
    public NetworkIoSystemTarget? IoSystem { get; init; }
}

/// <summary>Names exactly one existing subnet.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class NetworkSubnetTarget
{
    [Description("Exact subnetId reported by read_hardware_config for the subnet to connect to.")]
    public string? SubnetId { get; init; }
}

/// <summary>Names exactly one existing IO system by its subnet and its number within that subnet.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class NetworkIoSystemTarget
{
    [Description(
        "Exact subnetId of the subnet that owns the IO system. Must match changes.subnet.subnetId when a subnet change is also requested."
    )]
    public string? SubnetId { get; init; }

    [Description("IO system number within that subnet, as reported by read_hardware_config.")]
    public int? Number { get; init; }
}

/// <summary>
/// What to create as a new subnet. Deliberately has no writable identifier: a subnet's
/// <c>subnetId</c> is assigned by Openness at creation time and cannot be dictated by the caller.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class NetworkSubnetDefinition
{
    [Description("Name for the new subnet. Required and must be nonblank.")]
    public string? Name { get; set; }

    [Description("Network type for the new subnet. Required. Valid values: Ethernet, Profibus.")]
    public string? NetworkType { get; set; }

    [Description(
        "Highest station address (0-126). Applicable only to Profibus subnets; optional even then."
    )]
    public int? HighestAddress { get; set; }

    [Description(
        "Bus transmission speed. Applicable only to Profibus subnets; optional even then."
    )]
    public string? TransmissionSpeed { get; set; }
}

/// <summary>
/// What to change on an existing subnet. Every member is optional; null means no change.
/// Deliberately has no writable identifier and no <c>networkType</c>: neither can be changed on an
/// existing subnet through this contract.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class NetworkSubnetChanges
{
    [Description("New name for the targeted subnet. Omit to leave it unchanged.")]
    public string? Name { get; set; }

    [Description(
        "New highest station address (0-126) for the targeted subnet. Omit to leave it unchanged."
    )]
    public int? HighestAddress { get; set; }

    [Description("New bus transmission speed for the targeted subnet. Omit to leave it unchanged.")]
    public string? TransmissionSpeed { get; set; }
}
