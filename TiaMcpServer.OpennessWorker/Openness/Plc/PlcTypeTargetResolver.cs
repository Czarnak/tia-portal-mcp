using Siemens.Engineering;
using Siemens.Engineering.SW;
using Siemens.Engineering.SW.ExternalSources;
using Siemens.Engineering.SW.Types;
using Siemens.Engineering.SW.Units;
using TiaMcpServer.Contracts.Plc;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OpennessWorker.Worker;

namespace TiaMcpServer.OpennessWorker.Openness.Plc;

/// <summary>
/// Resolves a <see cref="PlcTypeAddress"/> to a live type group and (optionally) the type itself.
/// Deliberately a mirror of <see cref="BlockTargetResolver"/>: same deterministic walk, same fuzzy
/// fallback, same ambiguity refusal — resolved against type groups instead of block groups.
///
/// <para>
/// One thing it does that the block resolver does not: it carries the owning external source group
/// out with the result. A PLC and each of its software units own a separate
/// <c>PlcExternalSourceSystemGroup</c>, and only the walk that found the type knows which one it
/// went through. Re-deriving that afterwards from the <see cref="PlcType"/> alone cannot
/// distinguish a unit-scoped type from a PLC-scoped one, and getting it wrong sends the whole
/// external-source round trip into the wrong software context.
/// </para>
/// </summary>
internal static class PlcTypeTargetResolver
{
    public static ResolvedTypeTarget ResolveForExport(
        ProjectBase project,
        PlcTypeAddress address,
        bool includeCanonicalIdentity = false
    )
    {
        var resolvedPlc = PlcSoftwareLocator.FindUnique(project, address.PlcName);
        var plcSoftware = resolvedPlc.Software;
        var canonicalPlcName =
            includeCanonicalIdentity || PlcWriteExecutionScope.IsEnabled ? plcSoftware.Name : null;

        if (address.IsDeterministic)
        {
            var owner = ResolveDeterministicOwner(plcSoftware, address, canonicalPlcName);
            var path = ResolveTypeGroupPath(owner.RootTypeGroup, address.FolderPath);
            var type =
                path.Group.Types.Find(address.TypeName)
                ?? throw new WorkerOperationException(
                    WorkerFailureCategories.TargetNotFound,
                    $"PLC data type '{address.TypeName}' was not found at '{address.ToDisplayPath()}'."
                );

            return new ResolvedTypeTarget(
                owner.ExternalSourceGroup,
                path.Group,
                type,
                address.TypeName,
                resolvedPlc.DeviceName,
                canonicalPlcName,
                CanonicalGroupPath(owner.RootTypesPath, path.FolderNames),
                path.FolderNames,
                owner.IsSoftwareUnit,
                scopeTypeGroup: owner.RootTypeGroup
            );
        }

        var matches = FindLegacyMatches(
            plcSoftware,
            address.TypeName,
            resolvedPlc.DeviceName,
            canonicalPlcName
        );
        if (matches.Count == 0)
        {
            throw new WorkerOperationException(
                WorkerFailureCategories.TargetNotFound,
                $"PLC data type '{address.TypeName}' not found."
            );
        }

        if (matches.Count > 1)
        {
            throw new WorkerOperationException(
                WorkerFailureCategories.TargetAmbiguous,
                AmbiguousPathMessage(address.TypeName)
            );
        }

        return matches[0];
    }

    public static ResolvedTypeTarget ResolveForImport(
        ProjectBase project,
        PlcTypeAddress address,
        bool resolveExisting = true
    )
    {
        var resolvedPlc = PlcSoftwareLocator.FindUnique(project, address.PlcName);
        var plcSoftware = resolvedPlc.Software;
        var canonicalPlcName = PlcWriteExecutionScope.IsEnabled ? plcSoftware.Name : null;

        if (address.IsDeterministic)
        {
            var owner = ResolveDeterministicOwner(plcSoftware, address, canonicalPlcName);
            var path = ResolveTypeGroupPath(owner.RootTypeGroup, address.FolderPath);
            var existing = resolveExisting ? path.Group.Types.Find(address.TypeName) : null;

            return new ResolvedTypeTarget(
                owner.ExternalSourceGroup,
                path.Group,
                existing,
                address.TypeName,
                resolvedPlc.DeviceName,
                canonicalPlcName,
                CanonicalGroupPath(owner.RootTypesPath, path.FolderNames),
                path.FolderNames,
                owner.IsSoftwareUnit,
                scopeTypeGroup: owner.RootTypeGroup
            );
        }

        // No root-group fallback: a name that matches nothing is not a place to import into.
        var matches = FindLegacyMatches(
            plcSoftware,
            address.TypeName,
            resolvedPlc.DeviceName,
            canonicalPlcName
        );
        if (matches.Count > 1)
        {
            throw new WorkerOperationException(
                WorkerFailureCategories.TargetAmbiguous,
                AmbiguousPathMessage(address.TypeName)
            );
        }

        return matches.Count == 1
            ? matches[0]
            : throw new WorkerOperationException(
                WorkerFailureCategories.TargetNotFound,
                $"PLC data type '{address.TypeName}' was not found."
            );
    }

    private static string AmbiguousPathMessage(string typeName)
    {
        return $"PLC data type '{typeName}' is ambiguous. Use the deterministic Path from browse_project_tree, for example 'PLC/Types/.../Type' or 'PLC/Units/Unit/Types/.../Type'.";
    }

    private static TypeOwner ResolveDeterministicOwner(
        PlcSoftware plcSoftware,
        PlcTypeAddress address,
        string? canonicalPlcName
    )
    {
        if (!address.UsesSoftwareUnit)
        {
            return new TypeOwner(
                plcSoftware.TypeGroup,
                plcSoftware.ExternalSourceGroup,
                canonicalPlcName is null ? null : canonicalPlcName + "/Types",
                isSoftwareUnit: false
            );
        }

        PlcUnit unit = FindSoftwareUnit(plcSoftware, address.UnitName!);
        return new TypeOwner(
            unit.TypeGroup,
            unit.ExternalSourceGroup,
            canonicalPlcName is null ? null : canonicalPlcName + "/Units/" + unit.Name + "/Types",
            isSoftwareUnit: true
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

    internal static PlcTypeGroup FindTypeGroup(
        PlcTypeGroup rootGroup,
        IReadOnlyList<string> folderPath
    ) => ResolveTypeGroupPath(rootGroup, folderPath).Group;

    private static (PlcTypeGroup Group, IReadOnlyList<string> FolderNames) ResolveTypeGroupPath(
        PlcTypeGroup rootGroup,
        IReadOnlyList<string> folderPath
    )
    {
        PlcTypeGroup current = rootGroup;
        var folderNames = new List<string>(folderPath.Count);

        foreach (var folderName in folderPath)
        {
            PlcTypeGroup? next = null;
            foreach (PlcTypeUserGroup childGroup in current.Groups)
            {
                var actualName = childGroup.Name;
                if (string.Equals(actualName, folderName, StringComparison.OrdinalIgnoreCase))
                {
                    next = childGroup;
                    folderNames.Add(actualName);
                    break;
                }
            }

            current =
                next
                ?? throw new WorkerOperationException(
                    WorkerFailureCategories.TargetNotFound,
                    $"Type folder '{folderName}' not found."
                );
        }

        return (current, folderNames.AsReadOnly());
    }

    private static List<ResolvedTypeTarget> FindLegacyMatches(
        PlcSoftware plcSoftware,
        string typeName,
        string? deviceName,
        string? canonicalPlcName
    )
    {
        var matches = new List<ResolvedTypeTarget>();

        foreach (var owner in EnumerateOwners(plcSoftware, canonicalPlcName))
        {
            CollectMatches(
                owner,
                owner.RootTypeGroup,
                typeName,
                matches,
                deviceName,
                canonicalPlcName,
                new List<PlcTypeGroup>()
            );
        }

        return matches;
    }

    /// <summary>
    /// The PLC itself, then each of its software units — every scope that owns both a type tree and
    /// its own external source group.
    /// </summary>
    private static IEnumerable<TypeOwner> EnumerateOwners(
        PlcSoftware plcSoftware,
        string? canonicalPlcName
    )
    {
        yield return new TypeOwner(
            plcSoftware.TypeGroup,
            plcSoftware.ExternalSourceGroup,
            canonicalPlcName is null ? null : canonicalPlcName + "/Types",
            isSoftwareUnit: false
        );

        PlcUnitProvider? unitProvider = plcSoftware.GetService<PlcUnitProvider>();
        if (unitProvider is null)
        {
            yield break;
        }

        foreach (PlcUnit unit in unitProvider.UnitGroup.Units)
        {
            yield return new TypeOwner(
                unit.TypeGroup,
                unit.ExternalSourceGroup,
                canonicalPlcName is null
                    ? null
                    : canonicalPlcName + "/Units/" + unit.Name + "/Types",
                isSoftwareUnit: true
            );
        }
    }

    private static void CollectMatches(
        TypeOwner owner,
        PlcTypeGroup group,
        string typeName,
        List<ResolvedTypeTarget> matches,
        string? deviceName,
        string? canonicalPlcName,
        List<PlcTypeGroup> ancestors
    )
    {
        var type = group.Types.Find(typeName);
        if (type is not null)
        {
            var groupNames = owner.RootTypesPath is null
                ? null
                : ancestors.Select(ancestor => ancestor.Name).ToArray();
            matches.Add(
                new ResolvedTypeTarget(
                    owner.ExternalSourceGroup,
                    group,
                    type,
                    typeName,
                    deviceName,
                    canonicalPlcName,
                    groupNames is null ? null : CanonicalGroupPath(owner.RootTypesPath, groupNames),
                    groupNames,
                    owner.IsSoftwareUnit,
                    scopeTypeGroup: owner.RootTypeGroup
                )
            );
        }

        foreach (PlcTypeUserGroup childGroup in group.Groups)
        {
            ancestors.Add(childGroup);
            CollectMatches(
                owner,
                childGroup,
                typeName,
                matches,
                deviceName,
                canonicalPlcName,
                ancestors
            );
            ancestors.RemoveAt(ancestors.Count - 1);
        }
    }

    private static string? CanonicalGroupPath(string? rootPath, IEnumerable<string> folderNames) =>
        rootPath is null ? null : string.Join("/", new[] { rootPath }.Concat(folderNames));

    /// <summary>A software scope that owns a type tree: either the PLC itself or one software unit.</summary>
    private readonly struct TypeOwner
    {
        public TypeOwner(
            PlcTypeGroup rootTypeGroup,
            PlcExternalSourceSystemGroup externalSourceGroup,
            string? rootTypesPath,
            bool isSoftwareUnit
        )
        {
            RootTypeGroup = rootTypeGroup;
            ExternalSourceGroup = externalSourceGroup;
            RootTypesPath = rootTypesPath;
            IsSoftwareUnit = isSoftwareUnit;
        }

        public PlcTypeGroup RootTypeGroup { get; }

        public PlcExternalSourceSystemGroup ExternalSourceGroup { get; }

        public string? RootTypesPath { get; }

        public bool IsSoftwareUnit { get; }
    }
}

internal sealed class ResolvedTypeTarget
{
    public ResolvedTypeTarget(
        PlcExternalSourceSystemGroup externalSourceGroup,
        PlcTypeGroup group,
        PlcType? type,
        string documentName,
        string? deviceName = null,
        string? plcName = null,
        string? canonicalGroupPath = null,
        IReadOnlyList<string>? groupNames = null,
        bool isSoftwareUnit = false,
        PlcTypeGroup? scopeTypeGroup = null
    )
    {
        ExternalSourceGroup = externalSourceGroup;
        Group = group;
        ScopeTypeGroup = scopeTypeGroup ?? group;
        Type = type;
        GroupNames = groupNames;
        IsSoftwareUnit = isSoftwareUnit;
        DocumentName = documentName;
        DeviceName = deviceName;
        PlcName = plcName;
        CanonicalGroupPath = canonicalGroupPath;
    }

    /// <summary>
    /// The external source group of the software scope the type actually lives in — the PLC's for a
    /// PLC-scoped type, the unit's own for a unit-scoped one. Both GenerateSource (export) and
    /// CreateFromFile (import) must run against this one, or the round trip silently targets the
    /// wrong software context.
    /// </summary>
    public PlcExternalSourceSystemGroup ExternalSourceGroup { get; }

    public PlcTypeGroup Group { get; }

    public PlcTypeGroup ScopeTypeGroup { get; }

    public PlcType? Type { get; }

    public string DocumentName { get; }

    public string? DeviceName { get; }

    public string? PlcName { get; }

    public string? CanonicalGroupPath { get; }

    /// <summary>User-group names below the root type group, as resolved; null when no PLC name was recorded.</summary>
    public IReadOnlyList<string>? GroupNames { get; }

    /// <summary>True when the type lives in a software unit rather than the PLC itself.</summary>
    public bool IsSoftwareUnit { get; }

    /// <summary>
    /// GenerateBlocksFromSource targets a PlcTypeUserGroup; the root PlcTypeSystemGroup is not one.
    /// Callers must keep the root case distinguishable so they can use a group-less overload when
    /// required.
    /// </summary>
    public PlcTypeUserGroup? UserGroup => Group as PlcTypeUserGroup;

    public void CaptureExecutionTarget(string targetName)
    {
        if (!PlcWriteExecutionScope.IsEnabled)
            return;
        PlcWriteExecutionScope.SetTarget(
            new PlcWriteExecutionTargetInfo
            {
                Kind = "Type",
                DeviceName = DeviceName ?? string.Empty,
                PlcName = PlcName ?? string.Empty,
                Name = targetName,
                TypePath = CanonicalGroupPath is null
                    ? null
                    : CanonicalGroupPath + "/" + targetName,
            }
        );
    }
}
