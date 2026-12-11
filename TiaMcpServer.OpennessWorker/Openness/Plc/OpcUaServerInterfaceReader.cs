using Siemens.Engineering;
using Siemens.Engineering.SW;
using Siemens.Engineering.SW.OpcUa;
using TiaMcpServer.Contracts.Plc;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OpennessWorker.Worker;

namespace TiaMcpServer.OpennessWorker.Openness.Plc;

/// <summary>
/// Exports the SIMATIC and user-configured OPC UA server interfaces of one or more PLCs as
/// NodeSet XML, via <see cref="OpcUaProvider"/> (<c>Siemens.Engineering.SW.OpcUa</c>). This is
/// the only way this server can inspect the SIMATIC interface's current node set: it has no
/// project-tree node and <c>browse_project_tree</c>/the rest of <c>plc_read</c> never surfaces it.
/// Read/export-only, mirroring the upstream project's existing "not supported" line for OPC UA
/// server configuration, communication groups, access control and role mapping — none of that is
/// read or written here, only the exported node set of whatever is already configured.
/// </summary>
public static class OpcUaServerInterfaceReader
{
    /// <summary>
    /// Reads the OPC UA server interface inventory of every PLC selected by <paramref name="plcName"/>
    /// (all PLCs when null), exporting each interface's NodeSet XML under
    /// <paramref name="exportDirectory"/> (created if missing; the host has already validated it as
    /// an absolute, non-root, non-traversing local directory). Mirrors
    /// <see cref="TagTableReader.ReadInventory"/>: never skips a PLC or interface silently, only
    /// adds a message and keeps going.
    /// </summary>
    public static PlcOpcUaServerInterfaceInventoryInfo ReadInventory(
        ProjectBase project,
        string? plcName,
        string exportDirectory
    )
    {
        Directory.CreateDirectory(exportDirectory);

        var inventory = new PlcOpcUaServerInterfaceInventoryInfo();
        foreach (
            var discovered in PlcSoftwareLocator.FindEveryPlc(project, plcName, inventory.Messages)
        )
        {
            var plcInfo = new PlcOpcUaServerInterfacePlcInfo
            {
                PlcName = discovered.Software.Name,
                DeviceName = discovered.DeviceName,
            };

            try
            {
                ReadOne(discovered.Software, exportDirectory, plcInfo, inventory.Messages);
            }
            catch (EngineeringException ex)
            {
                inventory.Messages.Add(
                    $"The OPC UA server interfaces of PLC '{plcInfo.PlcName}' could not be read: {ex.Message}"
                );
            }

            inventory.Plcs.Add(plcInfo);
        }

        if (inventory.Plcs.Count == 0 && inventory.Messages.Count == 0)
        {
            var detail = plcName is not null ? $" named '{plcName}'" : string.Empty;
            throw new WorkerOperationException(
                WorkerFailureCategories.TargetNotFound,
                $"No PLC software{detail} was found in the project."
            );
        }

        inventory.IsComplete = inventory.Messages.Count == 0;
        return inventory;
    }

    private static void ReadOne(
        PlcSoftware plc,
        string exportDirectory,
        PlcOpcUaServerInterfacePlcInfo plcInfo,
        List<string> messages
    )
    {
        var provider = plc.GetService<OpcUaProvider>();
        if (provider is null)
        {
            // Most PLCs have no OPC UA server configured; this is the normal case, not an error.
            plcInfo.HasOpcUaProvider = false;
            return;
        }

        plcInfo.HasOpcUaProvider = true;
        var group = provider.CommunicationGroup.ServerInterfaceGroup;

        foreach (var reference in group.ReferenceNamespaces)
        {
            plcInfo.ReferenceNamespaces.Add(reference?.ToString() ?? string.Empty);
        }

        foreach (SimaticInterface simatic in group.SimaticInterfaces)
        {
            plcInfo.SimaticInterfaces.Add(
                Export(
                    simatic.Name,
                    enabled: null,
                    lastModified: null,
                    simatic.Export,
                    exportDirectory,
                    plc.Name,
                    messages
                )
            );
        }

        foreach (ServerInterface server in group.ServerInterfaces)
        {
            bool? enabled = null;
            DateTime? lastModified = null;
            try
            {
                enabled = server.Enabled;
            }
            catch (EngineeringException ex)
            {
                messages.Add(
                    $"The Enabled flag of OPC UA server interface '{server.Name}' of PLC '{plc.Name}' could not be read: {ex.Message}"
                );
            }

            try
            {
                lastModified = server.LastModified;
            }
            catch (EngineeringException ex)
            {
                messages.Add(
                    $"The LastModified timestamp of OPC UA server interface '{server.Name}' of PLC '{plc.Name}' could not be read: {ex.Message}"
                );
            }

            plcInfo.ServerInterfaces.Add(
                Export(
                    server.Name,
                    enabled,
                    lastModified,
                    server.Export,
                    exportDirectory,
                    plc.Name,
                    messages
                )
            );
        }
    }

    private static PlcOpcUaServerInterfaceExportInfo Export(
        string name,
        bool? enabled,
        DateTime? lastModified,
        Action<FileInfo> export,
        string exportDirectory,
        string plcName,
        List<string> messages
    )
    {
        var file = new FileInfo(Path.Combine(exportDirectory, SanitizeFileName(name) + ".xml"));
        try
        {
            if (file.Exists)
            {
                file.Delete();
            }

            export(file);
        }
        catch (EngineeringException ex)
        {
            messages.Add(
                $"OPC UA interface '{name}' of PLC '{plcName}' could not be exported: {ex.Message}"
            );
        }

        return new PlcOpcUaServerInterfaceExportInfo
        {
            Name = name,
            Enabled = enabled,
            LastModified = lastModified,
            FilePath = file.FullName,
        };
    }

    private static string SanitizeFileName(string name)
    {
        foreach (var invalid in Path.GetInvalidFileNameChars())
        {
            name = name.Replace(invalid, '_');
        }

        return name;
    }
}
