namespace TiaMcpServer.Contracts.Plc;

/// <summary>
/// Result of <c>list_opcua_server_interfaces</c>: every PLC selected by <c>plcName</c> (all PLCs
/// when omitted), with its SIMATIC and user-configured OPC UA server interfaces exported as
/// NodeSet XML under a fresh subfolder of the caller's <c>exportDirectory</c> (see
/// <see cref="ExportDirectory"/>). The SIMATIC interface is not surfaced by
/// <c>browse_project_tree</c> or any other <c>plc_read</c> operation, so this is the only way to
/// inspect its current node set through this server. Read/export-only: OPC UA server
/// configuration, communication groups, access control and role mapping are neither read nor
/// writable here.
/// </summary>
public sealed class PlcOpcUaServerInterfaceInventoryInfo
{
    /// <summary>False when a PLC or one of its interfaces could not be read; see <see cref="Messages"/>.</summary>
    public bool IsComplete { get; set; } = true;

    /// <summary>One entry per PLC, device item or interface that could not be read or exported.</summary>
    public List<string> Messages { get; set; } = new();

    /// <summary>
    /// The fresh, newly created subfolder of the caller's <c>exportDirectory</c> that this call's
    /// files were written under; never an existing folder, and nothing under it is ever deleted or
    /// overwritten. Each <see cref="PlcOpcUaServerInterfaceExportInfo.FilePath"/> is a descendant of
    /// this path.
    /// </summary>
    public string ExportDirectory { get; set; } = string.Empty;

    public List<PlcOpcUaServerInterfacePlcInfo> Plcs { get; set; } = new();
}

public sealed class PlcOpcUaServerInterfacePlcInfo
{
    public string PlcName { get; set; } = string.Empty;

    public string DeviceName { get; set; } = string.Empty;

    /// <summary>
    /// False when the PLC exposes no <c>OpcUaProvider</c> service at all (no OPC UA server
    /// configured for this PLC); the lists below are then empty and this is not an error.
    /// </summary>
    public bool HasOpcUaProvider { get; set; }

    /// <summary>Companion namespace references of the server interface group, as Openness reports them.</summary>
    public List<string> ReferenceNamespaces { get; set; } = new();

    /// <summary>
    /// The SIMATIC-internal interface(s); normally exactly one when the PLC has OPC UA enabled.
    /// Invisible to <c>browse_project_tree</c>.
    /// </summary>
    public List<PlcOpcUaServerInterfaceExportInfo> SimaticInterfaces { get; set; } = new();

    /// <summary>User-configured server interfaces (zero or more).</summary>
    public List<PlcOpcUaServerInterfaceExportInfo> ServerInterfaces { get; set; } = new();
}

public sealed class PlcOpcUaServerInterfaceExportInfo
{
    public string Name { get; set; } = string.Empty;

    /// <summary>Null for a SIMATIC interface, which has no enabled flag of its own.</summary>
    public bool? Enabled { get; set; }

    public DateTime? LastModified { get; set; }

    /// <summary>
    /// Absolute path of the exported NodeSet XML file, under the inventory's
    /// <see cref="PlcOpcUaServerInterfaceInventoryInfo.ExportDirectory"/>; null when the export
    /// failed or was refused because the target file already existed (see the inventory's
    /// messages). A failed native export can leave a partial file behind, so never read a file
    /// whose entry has a null path.
    /// </summary>
    public string? FilePath { get; set; }
}
