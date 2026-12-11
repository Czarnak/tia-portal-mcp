using Siemens.Engineering;
using Siemens.Engineering.SW;
using Siemens.Engineering.SW.Blocks;
using Siemens.Engineering.SW.ExternalSources;
using Siemens.Engineering.SW.Units;
using TiaMcpServer.Contracts.Block;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OpennessWorker.Openness.Plc;
using TiaMcpServer.OpennessWorker.Worker;

namespace TiaMcpServer.OpennessWorker.Openness.Block;

/// <summary>
/// Resolves a <see cref="BlockAddress"/> to a live block group and (optionally) the block itself.
///
/// <para>
/// It carries the owning external source group out with the result. A PLC and each of its software
/// units own a separate <c>PlcExternalSourceSystemGroup</c>, and only the walk that found the block
/// knows which one it went through. Re-deriving that afterwards from the <see cref="PlcBlock"/>
/// alone cannot distinguish a unit-scoped block from a PLC-scoped one, and getting it wrong sends
/// the external-source round trip into the wrong software context — silently writing a stray new
/// block into the top-level PLC instead of updating the addressed one.
/// </para>
/// </summary>
internal static class BlockTargetResolver
{
    public static ResolvedBlockTarget ResolveForExport(ProjectBase project, BlockAddress address)
    {
        var owner = PlcSoftwareLocator.FindUnique(project, address.PlcName);
        return ResolveForExport(owner.Software, address, owner.DeviceName);
    }

    public static ResolvedBlockTarget ResolveForExport(
        PlcSoftware plcSoftware,
        BlockAddress address,
        string? deviceName = null
    )
    {
        if (address.IsDeterministic)
        {
            var owner = ResolveOwnerForDeterministicPath(plcSoftware, address);
            var path = ResolveBlockGroupPath(owner.RootBlockGroup, address.FolderPath);
            var block =
                path.Group.Blocks.Find(address.BlockName)
                ?? throw new WorkerOperationException(
                    WorkerFailureCategories.TargetNotFound,
                    $"Block '{address.BlockName}' was not found at '{address.ToDisplayPath()}'."
                );

            return new ResolvedBlockTarget(
                owner.ExternalSourceGroup,
                path.Group,
                block,
                address.BlockName,
                deviceName,
                PlcWriteExecutionScope.IsEnabled ? owner.PlcName : null,
                PlcWriteExecutionScope.IsEnabled
                    ? CanonicalGroupPath(owner.RootBlocksPath, path.ResolvedFolderNames)
                    : null,
                PlcWriteExecutionScope.IsEnabled ? path.ResolvedFolderNames : null,
                owner.SoftwareUnitName is not null
            );
        }

        var matches = FindLegacyMatches(plcSoftware, address.BlockName, deviceName);
        if (matches.Count == 0)
        {
            throw new WorkerOperationException(
                WorkerFailureCategories.TargetNotFound,
                $"Block '{address.BlockName}' not found."
            );
        }

        if (matches.Count > 1)
        {
            throw new WorkerOperationException(
                WorkerFailureCategories.TargetAmbiguous,
                $"Block '{address.BlockName}' is ambiguous. Use the deterministic Path from browse_project_tree, for example 'PLC/Blocks/.../Block' or 'PLC/Units/Unit/Blocks/.../Block'."
            );
        }

        return matches[0];
    }

    public static ResolvedBlockTarget ResolveForImport(ProjectBase project, BlockAddress address)
    {
        var resolvedPlc = PlcSoftwareLocator.FindUnique(project, address.PlcName);
        var plcSoftware = resolvedPlc.Software;

        if (address.IsDeterministic)
        {
            var owner = ResolveOwnerForDeterministicPath(plcSoftware, address);
            var path = ResolveBlockGroupPath(owner.RootBlockGroup, address.FolderPath);
            var existing = path.Group.Blocks.Find(address.BlockName);
            return new ResolvedBlockTarget(
                owner.ExternalSourceGroup,
                path.Group,
                existing,
                address.BlockName,
                resolvedPlc.DeviceName,
                PlcWriteExecutionScope.IsEnabled ? owner.PlcName : null,
                PlcWriteExecutionScope.IsEnabled
                    ? CanonicalGroupPath(owner.RootBlocksPath, path.ResolvedFolderNames)
                    : null,
                PlcWriteExecutionScope.IsEnabled ? path.ResolvedFolderNames : null,
                owner.SoftwareUnitName is not null
            );
        }

        // No root-group fallback: a name that matches nothing is not a place to import into.
        var matches = FindLegacyMatches(plcSoftware, address.BlockName, resolvedPlc.DeviceName);
        if (matches.Count > 1)
        {
            throw new WorkerOperationException(
                WorkerFailureCategories.TargetAmbiguous,
                $"Block '{address.BlockName}' is ambiguous. Use the deterministic Path from browse_project_tree, for example 'PLC/Blocks/.../Block' or 'PLC/Units/Unit/Blocks/.../Block'."
            );
        }

        return matches.Count == 1
            ? matches[0]
            : throw new WorkerOperationException(
                WorkerFailureCategories.TargetNotFound,
                $"Block '{address.BlockName}' was not found."
            );
    }

    internal static ResolvedBlockOwner ResolveOwnerForDeterministicPath(
        PlcSoftware plcSoftware,
        BlockAddress address
    )
    {
        if (!address.UsesSoftwareUnit)
        {
            return new ResolvedBlockOwner(
                "Plc",
                plcSoftware.Name,
                address.UnitName,
                $"{plcSoftware.Name}/Blocks",
                plcSoftware.BlockGroup,
                plcSoftware.ExternalSourceGroup
            );
        }

        PlcUnit unit = FindSoftwareUnit(plcSoftware, address.UnitName!);
        return new ResolvedBlockOwner(
            "SoftwareUnit",
            plcSoftware.Name,
            unit.Name,
            $"{plcSoftware.Name}/Units/{unit.Name}/Blocks",
            unit.BlockGroup,
            unit.ExternalSourceGroup
        );
    }

    private static PlcUnit FindSoftwareUnit(PlcSoftware plcSoftware, string unitName)
    {
        PlcUnitProvider? unitProvider = plcSoftware.GetService<PlcUnitProvider>();
        if (unitProvider is null)
        {
            throw new WorkerOperationException(
                WorkerFailureCategories.TargetNotFound,
                $"PLC software '{plcSoftware.Name}' does not expose software units."
            );
        }

        foreach (PlcUnit unit in unitProvider.UnitGroup.Units)
        {
            if (string.Equals(unit.Name, unitName, StringComparison.OrdinalIgnoreCase))
            {
                return unit;
            }
        }

        throw new WorkerOperationException(
            WorkerFailureCategories.TargetNotFound,
            $"Software Unit '{unitName}' not found in PLC software '{plcSoftware.Name}'."
        );
    }

    internal static PlcBlockGroup FindBlockGroup(
        PlcBlockGroup rootGroup,
        IReadOnlyList<string> folderPath
    ) => ResolveBlockGroupPath(rootGroup, folderPath).Group;

    internal static ResolvedBlockGroupPath ResolveBlockGroupPath(
        PlcBlockGroup rootGroup,
        IReadOnlyList<string> folderPath
    )
    {
        PlcBlockGroup current = rootGroup;
        var resolvedFolderNames = new List<string>(folderPath.Count);

        foreach (var folderName in folderPath)
        {
            PlcBlockGroup? next = null;
            foreach (PlcBlockGroup childGroup in current.Groups)
            {
                if (string.Equals(childGroup.Name, folderName, StringComparison.OrdinalIgnoreCase))
                {
                    next = childGroup;
                    break;
                }
            }

            current =
                next
                ?? throw new WorkerOperationException(
                    WorkerFailureCategories.TargetNotFound,
                    $"Block folder '{folderName}' not found."
                );
            resolvedFolderNames.Add(current.Name);
        }

        return new ResolvedBlockGroupPath(current, resolvedFolderNames.AsReadOnly());
    }

    private static List<ResolvedBlockTarget> FindLegacyMatches(
        PlcSoftware plcSoftware,
        string blockName,
        string? deviceName
    )
    {
        var matches = new List<ResolvedBlockTarget>();

        foreach (var owner in EnumerateOwners(plcSoftware))
        {
            CollectMatches(
                owner,
                owner.RootBlockGroup,
                blockName,
                matches,
                deviceName,
                new List<PlcBlockGroup>()
            );
        }

        return matches;
    }

    /// <summary>
    /// The PLC itself, then each of its software units — every scope that owns both a block tree
    /// and its own external source group.
    /// </summary>
    internal static IEnumerable<ResolvedBlockOwner> EnumerateOwners(PlcSoftware plcSoftware)
    {
        yield return new ResolvedBlockOwner(
            "Plc",
            plcSoftware.Name,
            softwareUnitName: null,
            $"{plcSoftware.Name}/Blocks",
            plcSoftware.BlockGroup,
            plcSoftware.ExternalSourceGroup
        );

        PlcUnitProvider? unitProvider = plcSoftware.GetService<PlcUnitProvider>();
        if (unitProvider is null)
        {
            yield break;
        }

        foreach (PlcUnit unit in unitProvider.UnitGroup.Units)
        {
            yield return new ResolvedBlockOwner(
                "SoftwareUnit",
                plcSoftware.Name,
                unit.Name,
                $"{plcSoftware.Name}/Units/{unit.Name}/Blocks",
                unit.BlockGroup,
                unit.ExternalSourceGroup
            );
        }
    }

    private static void CollectMatches(
        ResolvedBlockOwner owner,
        PlcBlockGroup group,
        string blockName,
        List<ResolvedBlockTarget> matches,
        string? deviceName,
        List<PlcBlockGroup> ancestors
    )
    {
        var block = group.Blocks.Find(blockName);
        if (block is not null)
        {
            var groupNames = PlcWriteExecutionScope.IsEnabled
                ? ancestors.Select(ancestor => ancestor.Name).ToArray()
                : null;
            matches.Add(
                new ResolvedBlockTarget(
                    owner.ExternalSourceGroup,
                    group,
                    block,
                    blockName,
                    deviceName,
                    PlcWriteExecutionScope.IsEnabled ? owner.PlcName : null,
                    groupNames is null
                        ? null
                        : CanonicalGroupPath(owner.RootBlocksPath, groupNames),
                    groupNames,
                    owner.SoftwareUnitName is not null
                )
            );
        }

        foreach (PlcBlockGroup childGroup in group.Groups)
        {
            ancestors.Add(childGroup);
            CollectMatches(owner, childGroup, blockName, matches, deviceName, ancestors);
            ancestors.RemoveAt(ancestors.Count - 1);
        }
    }

    private static string CanonicalGroupPath(string rootPath, IEnumerable<string> folderNames) =>
        string.Join("/", new[] { rootPath }.Concat(folderNames));
}

internal sealed class ResolvedBlockGroupPath
{
    public ResolvedBlockGroupPath(PlcBlockGroup group, IReadOnlyList<string> resolvedFolderNames)
    {
        Group = group;
        ResolvedFolderNames = resolvedFolderNames;
    }

    public PlcBlockGroup Group { get; }

    public IReadOnlyList<string> ResolvedFolderNames { get; }
}

internal sealed class ResolvedBlockOwner
{
    public ResolvedBlockOwner(
        string scopeKind,
        string plcName,
        string? softwareUnitName,
        string rootBlocksPath,
        PlcBlockGroup rootBlockGroup,
        PlcExternalSourceSystemGroup externalSourceGroup
    )
    {
        ScopeKind = scopeKind;
        PlcName = plcName;
        SoftwareUnitName = softwareUnitName;
        RootBlocksPath = rootBlocksPath;
        RootBlockGroup = rootBlockGroup;
        ExternalSourceGroup = externalSourceGroup;
    }

    public string ScopeKind { get; }

    public string PlcName { get; }

    public string? SoftwareUnitName { get; }

    public string RootBlocksPath { get; }

    public PlcBlockGroup RootBlockGroup { get; }

    public PlcExternalSourceSystemGroup ExternalSourceGroup { get; }
}

internal sealed class ResolvedBlockTarget
{
    public ResolvedBlockTarget(
        PlcExternalSourceSystemGroup externalSourceGroup,
        PlcBlockGroup group,
        PlcBlock? block,
        string documentName,
        string? deviceName = null,
        string? plcName = null,
        string? canonicalGroupPath = null,
        IReadOnlyList<string>? groupNames = null,
        bool isSoftwareUnit = false
    )
    {
        ExternalSourceGroup = externalSourceGroup;
        Group = group;
        Block = block;
        GroupNames = groupNames;
        IsSoftwareUnit = isSoftwareUnit;
        DocumentName = documentName;
        DeviceName = deviceName;
        PlcName = plcName;
        CanonicalGroupPath = canonicalGroupPath;
    }

    /// <summary>
    /// The external source group of the software scope the block actually lives in — the PLC's for
    /// a PLC-scoped block, the unit's own for a unit-scoped one. Both GenerateSource (export) and
    /// CreateFromFile (import) must run against this one, or the round trip silently targets the
    /// wrong software context.
    /// </summary>
    public PlcExternalSourceSystemGroup ExternalSourceGroup { get; }

    public PlcBlockGroup Group { get; }

    public PlcBlock? Block { get; }

    public string DocumentName { get; }

    public string? DeviceName { get; }

    public string? PlcName { get; }

    public string? CanonicalGroupPath { get; }

    /// <summary>User-group names below the root block group, as resolved; null outside a PLC write execution.</summary>
    public IReadOnlyList<string>? GroupNames { get; }

    /// <summary>True when the block lives in a software unit rather than the PLC itself.</summary>
    public bool IsSoftwareUnit { get; }

    /// <summary>
    /// GenerateBlocksFromSource targets a PlcBlockUserGroup; the root PlcBlockSystemGroup is not
    /// one, so a block sitting directly under "Program blocks" resolves to null here and takes the
    /// group-less overload.
    /// </summary>
    public PlcBlockUserGroup? UserGroup => Group as PlcBlockUserGroup;
}
