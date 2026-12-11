using Siemens.Engineering;
using Siemens.Engineering.SW;
using Siemens.Engineering.SW.OpcUa;
using TiaMcpServer.Contracts.Paths;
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
    /// (all PLCs when null), exporting each interface's NodeSet XML under a fresh, GUID-named
    /// subfolder of <paramref name="exportDirectory"/> (the host has already validated it as an
    /// absolute, non-root, non-traversing local directory) — one subfolder per PLC, and within it
    /// one subfolder per interface kind, so two PLCs or kinds with the same interface name never
    /// collide. Nothing is ever deleted or overwritten: an export whose target file already exists
    /// is refused with a message. The subfolder is created after PLC discovery, so a call that
    /// fails <c>target_not_found</c> creates nothing.
    /// Mirrors
    /// <see cref="TagTableReader.ReadInventory"/>: never skips a PLC or interface silently, only
    /// adds a message and keeps going.
    /// </summary>
    public static PlcOpcUaServerInterfaceInventoryInfo ReadInventory(
        ProjectBase project,
        string? plcName,
        string exportDirectory
    )
    {
        var inventory = new PlcOpcUaServerInterfaceInventoryInfo();
        var discoveredPlcs = PlcSoftwareLocator
            .FindEveryPlc(project, plcName, inventory.Messages)
            .ToList();
        if (discoveredPlcs.Count == 0 && inventory.Messages.Count == 0)
        {
            var detail = plcName is not null ? $" named '{plcName}'" : string.Empty;
            throw new WorkerOperationException(
                WorkerFailureCategories.TargetNotFound,
                $"No PLC software{detail} was found in the project."
            );
        }

        // Created after discovery, so a target_not_found call leaves no folder behind.
        var callDirectory = WindowsPath.Combine(exportDirectory, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(callDirectory);
        inventory.ExportDirectory = callDirectory;

        foreach (var discovered in discoveredPlcs)
        {
            var plcInfo = new PlcOpcUaServerInterfacePlcInfo
            {
                PlcName = discovered.Software.Name,
                DeviceName = discovered.DeviceName,
            };

            try
            {
                ReadOne(discovered.Software, callDirectory, plcInfo, inventory.Messages);
            }
            catch (EngineeringException ex)
            {
                inventory.Messages.Add(
                    $"The OPC UA server interfaces of PLC '{plcInfo.PlcName}' could not be read: {ex.Message}"
                );
            }

            inventory.Plcs.Add(plcInfo);
        }

        inventory.IsComplete = inventory.Messages.Count == 0;
        return inventory;
    }

    private static void ReadOne(
        PlcSoftware plc,
        string callDirectory,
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
        var plcDirectory = WindowsPath.Combine(callDirectory, SanitizeFileName(plc.Name));

        foreach (var reference in group.ReferenceNamespaces)
        {
            plcInfo.ReferenceNamespaces.Add(reference?.Name ?? string.Empty);
        }

        var simaticDirectory = WindowsPath.Combine(plcDirectory, "simatic");
        foreach (SimaticInterface simatic in group.SimaticInterfaces)
        {
            var name = simatic.Name;
            plcInfo.SimaticInterfaces.Add(
                Export(
                    name,
                    ReadOptional(() => simatic.Enabled, "Enabled flag", name, plc.Name, messages),
                    ReadOptional(
                        () => simatic.LastModified,
                        "LastModified timestamp",
                        name,
                        plc.Name,
                        messages
                    ),
                    simatic.Export,
                    simaticDirectory,
                    plc.Name,
                    messages
                )
            );
        }

        var serverDirectory = WindowsPath.Combine(plcDirectory, "server");
        foreach (ServerInterface server in group.ServerInterfaces)
        {
            var name = server.Name;
            plcInfo.ServerInterfaces.Add(
                Export(
                    name,
                    ReadOptional(() => server.Enabled, "Enabled flag", name, plc.Name, messages),
                    ReadOptional(
                        () => server.LastModified,
                        "LastModified timestamp",
                        name,
                        plc.Name,
                        messages
                    ),
                    server.Export,
                    serverDirectory,
                    plc.Name,
                    messages
                )
            );
        }
    }

    /// <summary>
    /// Reads one interface property; a refused read becomes null plus a message, never a lost
    /// interface.
    /// </summary>
    private static T? ReadOptional<T>(
        Func<T> read,
        string property,
        string interfaceName,
        string plcName,
        List<string> messages
    )
        where T : struct
    {
        try
        {
            return read();
        }
        catch (EngineeringException ex)
        {
            messages.Add(
                $"The {property} of OPC UA interface '{interfaceName}' of PLC '{plcName}' could not be read: {ex.Message}"
            );
            return null;
        }
    }

    private static PlcOpcUaServerInterfaceExportInfo Export(
        string name,
        bool? enabled,
        DateTime? lastModified,
        Action<FileInfo> export,
        string kindDirectory,
        string plcName,
        List<string> messages
    )
    {
        string? filePath = null;
        try
        {
            var file = new FileInfo(
                WindowsPath.Combine(kindDirectory, SanitizeFileName(name) + ".xml")
            );
            Directory.CreateDirectory(kindDirectory);
            if (file.Exists)
            {
                // Two interface names sanitized to the same file name (or differing only in case);
                // the earlier export stays untouched and this one is refused.
                messages.Add(
                    $"OPC UA interface '{name}' of PLC '{plcName}' was not exported: '{WindowsPath.RequiredFullNameOf(file)}' already exists, and existing files are never overwritten."
                );
            }
            else
            {
                export(file);
                filePath = WindowsPath.RequiredFullNameOf(file);
            }
        }
        catch (EngineeringException ex)
        {
            messages.Add(
                $"OPC UA interface '{name}' of PLC '{plcName}' could not be exported: {ex.Message}"
            );
        }
        catch (IOException ex)
        {
            messages.Add(
                $"OPC UA interface '{name}' of PLC '{plcName}' could not be exported: {ex.Message}"
            );
        }
        catch (UnauthorizedAccessException ex)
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
            FilePath = filePath,
        };
    }

    /// <summary>
    /// Windows-safe file name: invalid characters replaced, trailing dots and spaces trimmed, an
    /// empty result replaced by <c>_</c>, and a reserved device name (<c>CON</c>, <c>NUL</c>,
    /// <c>COM1</c>, ...) prefixed with <c>_</c> — all of which Windows itself rejects or silently
    /// strips. Distinct names can map to the same result; <see cref="Export"/> refuses rather than
    /// overwrites the second one.
    /// </summary>
    private static string SanitizeFileName(string name)
    {
        foreach (var invalid in WindowsPath.GetInvalidFileNameChars())
        {
            name = name.Replace(invalid, '_');
        }

        name = name.TrimEnd('.', ' ');
        if (name.Length == 0)
        {
            name = "_";
        }

        var stem = name;
        var dot = name.IndexOf('.');
        if (dot >= 0)
        {
            stem = name.Substring(0, dot);
        }

        return ReservedDeviceNames.Contains(stem.ToUpperInvariant()) ? "_" + name : name;
    }

    private static readonly HashSet<string> ReservedDeviceNames = new(StringComparer.Ordinal)
    {
        "CON",
        "PRN",
        "AUX",
        "NUL",
        "COM1",
        "COM2",
        "COM3",
        "COM4",
        "COM5",
        "COM6",
        "COM7",
        "COM8",
        "COM9",
        "LPT1",
        "LPT2",
        "LPT3",
        "LPT4",
        "LPT5",
        "LPT6",
        "LPT7",
        "LPT8",
        "LPT9",
    };
}
