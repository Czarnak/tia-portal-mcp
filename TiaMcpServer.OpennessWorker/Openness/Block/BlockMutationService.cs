using Siemens.Engineering;
using Siemens.Engineering.SW;
using Siemens.Engineering.SW.Blocks;
using TiaMcpServer.Contracts.Block;
using TiaMcpServer.Contracts.Paths;
using TiaMcpServer.Contracts.Plc;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OpennessWorker.Openness.Plc;
using TiaMcpServer.OpennessWorker.Worker;

namespace TiaMcpServer.OpennessWorker.Openness.Block;

public static class BlockMutationService
{
    public static BlockMutationResultInfo CreateBlock(
        ProjectBase project,
        string blockPath,
        string blockType,
        string? language,
        string? obEventClass
    )
    {
        var preflight = BlockWritePreflight.PrepareCreate(blockPath, blockType, language);
        var address = preflight.Address;
        var found = PlcSoftwareLocator.FindUnique(project, address.PlcName);
        var plcSoftware = found.Software;
        var parent = ResolveParentFromAddress(plcSoftware, address);
        var group = parent.Group;

        var blockName = address.BlockName;
        var normalizedType = preflight.BlockType;
        var normalizedLang = preflight.Language;
        var obClass = normalizedType == "OB" ? ResolveObEventClass(obEventClass) : null;

        var obNumber = obClass is null ? (int?)null : PickObNumber(plcSoftware, obClass);

        return BlockCreationCoordinator.Execute(
            () =>
            {
                var block = ImportBlockFromXml(
                    group,
                    blockName,
                    normalizedType,
                    normalizedLang,
                    obClass?.Name,
                    obNumber
                );
                Capture(found, "Block", parent.CanonicalPath, block.Name);

                return new BlockMutationResultInfo
                {
                    Operation = "create_block",
                    ProjectPath = WindowsPath.FullNameOf(project.Path),
                    PlcName = address.PlcName ?? plcSoftware.Name,
                    BlockPath = blockPath,
                    BlockType = normalizedType,
                    Language = (normalizedType is "GLOBALDB" or "DB") ? null : normalizedLang,
                    Number = block.Number,
                    ObEventClass = obClass?.Name,
                };
            },
            () => VerifyCreatedBlockPostconditions(project, address, blockPath)
        );
    }

    private static BlockPostconditionEvidence VerifyCreatedBlockPostconditions(
        ProjectBase project,
        BlockAddress address,
        string blockPath
    )
    {
        // Presence is not re-read: the import returned the block it created. Only the compile is checked.
        try
        {
            var report = CompileChecker.Compile(project, address.PlcName, blockPath);
            if (
                report.TotalErrorCount != 0
                || string.Equals(report.OverallState, "Error", StringComparison.OrdinalIgnoreCase)
            )
            {
                return new BlockPostconditionEvidence(
                    compileSucceeded: false,
                    reExportSucceeded: true,
                    diagnosticMessage: "Compilation reported errors after block creation."
                );
            }
        }
        catch (Exception exception)
        {
            return new BlockPostconditionEvidence(
                compileSucceeded: false,
                reExportSucceeded: true,
                diagnosticMessage: "Compilation could not complete after block creation: "
                    + exception.Message
            );
        }

        return new BlockPostconditionEvidence(
            compileSucceeded: true,
            reExportSucceeded: true,
            diagnosticMessage: "Created block resolved and compiled successfully."
        );
    }

    public static BlockMutationResultInfo DeleteBlock(ProjectBase project, string blockPath)
    {
        var address = BlockAddress.Parse(blockPath);
        var found = PlcSoftwareLocator.FindUnique(project, address.PlcName);
        var plcSoftware = found.Software;
        // ResolveForExport throws target_not_found on a miss, so Block is set here.
        var target = BlockTargetResolver.ResolveForExport(plcSoftware, address, found.DeviceName);

        Capture(found, "Block", target.CanonicalGroupPath, target.Block!.Name);
        PlcWriteExecutionScope.MarkPossible();
        target.Block!.Delete();

        return new BlockMutationResultInfo
        {
            Operation = "delete_block",
            ProjectPath = WindowsPath.FullNameOf(project.Path),
            PlcName = address.PlcName ?? plcSoftware.Name,
            BlockPath = blockPath,
        };
    }

    public static BlockMutationResultInfo CreateBlockGroup(ProjectBase project, string blockPath)
    {
        var address = BlockAddress.Parse(blockPath);
        var found = PlcSoftwareLocator.FindUnique(project, address.PlcName);
        var plcSoftware = found.Software;
        var parent = ResolveParentFromAddress(plcSoftware, address);
        var parentGroup = parent.Group;

        PlcWriteExecutionScope.MarkPossible();
        var created = parentGroup.Groups.Create(address.BlockName);
        Capture(found, "BlockGroup", parent.CanonicalPath, created.Name);

        return new BlockMutationResultInfo
        {
            Operation = "create_block_group",
            ProjectPath = WindowsPath.FullNameOf(project.Path),
            PlcName = address.PlcName ?? plcSoftware.Name,
            BlockPath = blockPath,
        };
    }

    public static BlockMutationResultInfo DeleteBlockGroup(ProjectBase project, string blockPath)
    {
        var address = BlockAddress.Parse(blockPath);
        var found = PlcSoftwareLocator.FindUnique(project, address.PlcName);
        var plcSoftware = found.Software;

        // The group to delete is FolderPath + BlockName
        var allSegments = new List<string>(address.FolderPath) { address.BlockName };
        var rootGroup = ResolveRootGroup(plcSoftware, address, out var canonicalRoot);
        var resolvedNames = PlcWriteExecutionScope.IsEnabled ? new List<string>() : null;
        var group =
            FindUserGroupByPath(rootGroup, allSegments, resolvedNames)
            ?? throw new WorkerOperationException(
                WorkerFailureCategories.TargetNotFound,
                $"Block group '{address.BlockName}' was not found at '{address.ToDisplayPath()}'."
            );

        if (resolvedNames is not null)
        {
            Capture(found, "BlockGroup", canonicalRoot, string.Join("/", resolvedNames));
        }
        PlcWriteExecutionScope.MarkPossible();
        group.Delete();

        return new BlockMutationResultInfo
        {
            Operation = "delete_block_group",
            ProjectPath = WindowsPath.FullNameOf(project.Path),
            PlcName = address.PlcName ?? plcSoftware.Name,
            BlockPath = blockPath,
        };
    }

    // Resolves the parent group that a new block/group would be created inside. A deterministic path
    // names it; the two-segment 'PLC/Name' means the PLC root group; a bare name is not accepted.
    internal static PlcBlockGroup ResolveGroupFromAddress(
        PlcSoftware plcSoftware,
        BlockAddress address
    )
    {
        var owner = ResolveRootGroup(plcSoftware, address);
        return address.IsDeterministic
            ? BlockTargetResolver.FindBlockGroup(owner, address.FolderPath)
            : owner;
    }

    private static (PlcBlockGroup Group, string CanonicalPath) ResolveParentFromAddress(
        PlcSoftware plcSoftware,
        BlockAddress address
    )
    {
        var root = ResolveRootGroup(plcSoftware, address, out var canonicalRoot);
        if (!address.IsDeterministic)
            return (root, canonicalRoot);
        var resolved = BlockTargetResolver.ResolveBlockGroupPath(root, address.FolderPath);
        return (
            resolved.Group,
            resolved.ResolvedFolderNames.Count == 0
                ? canonicalRoot
                : canonicalRoot + "/" + string.Join("/", resolved.ResolvedFolderNames)
        );
    }

    private static PlcBlockGroup ResolveRootGroup(PlcSoftware plcSoftware, BlockAddress address) =>
        ResolveRootGroup(plcSoftware, address, out _);

    private static PlcBlockGroup ResolveRootGroup(
        PlcSoftware plcSoftware,
        BlockAddress address,
        out string canonicalRoot
    )
    {
        if (address.IsDeterministic)
        {
            var owner = BlockTargetResolver.ResolveOwnerForDeterministicPath(plcSoftware, address);
            canonicalRoot = owner.RootBlocksPath;
            return owner.RootBlockGroup;
        }

        if (address.PlcName is null)
        {
            throw new WorkerOperationException(
                WorkerFailureCategories.ValidationError,
                "The block path must name the PLC: use 'PLC/Name' for the PLC root group or "
                    + "'PLC/Blocks/.../Name' for a folder."
            );
        }

        canonicalRoot = PlcWriteExecutionScope.IsEnabled
            ? plcSoftware.Name + "/Blocks"
            : string.Empty;
        return plcSoftware.BlockGroup;
    }

    // Same traversal as FindGroupByPath but typed as PlcBlockUserGroup so Delete() is available.
    private static PlcBlockUserGroup? FindUserGroupByPath(
        PlcBlockGroup root,
        IEnumerable<string> path,
        List<string>? resolvedNames = null
    )
    {
        PlcBlockGroup current = root;
        PlcBlockUserGroup? result = null;
        foreach (var segment in path)
        {
            PlcBlockUserGroup? next = null;
            foreach (PlcBlockUserGroup child in current.Groups)
            {
                var actualName = child.Name;
                if (string.Equals(actualName, segment, StringComparison.OrdinalIgnoreCase))
                {
                    next = child;
                    resolvedNames?.Add(actualName);
                    break;
                }
            }

            if (next is null)
            {
                return null;
            }

            result = next;
            current = next;
        }

        return result;
    }

    private static ObEventClass ResolveObEventClass(string? name)
    {
        if (ObEventClasses.TryGet(name ?? ObEventClasses.Default, out var cls))
        {
            return cls;
        }

        throw new WorkerOperationException(
            WorkerFailureCategories.ValidationError,
            $"Unknown obEventClass '{name}'. Valid values: {ObEventClasses.NamesForMessage()}."
        );
    }

    // Re-applies the number rule against the project as it is now, not as it was planned.
    private static int PickObNumber(PlcSoftware plcSoftware, ObEventClass cls)
    {
        // Its fixed native number requires no unrelated number inventory or semantic veto.
        if (cls.IsSingleton)
            return cls.BaseNumber;
        var used = ObNumberScanner.Collect(plcSoftware);
        if (ObNumberRules.Pick(cls, used) is { } number)
        {
            return number;
        }

        throw new WorkerOperationException(
            WorkerFailureCategories.ValidationError,
            $"No OB number from {ObNumberRules.FirstFree} to {ObNumberRules.Max} is free in PLC '{plcSoftware.Name}'."
        );
    }

    private static PlcBlock ImportBlockFromXml(
        PlcBlockGroup group,
        string blockName,
        string blockType,
        string language,
        string? obEventClass,
        int? obNumber
    )
    {
        var xml = BlockSourceGenerator.Generate(
            blockName,
            blockType,
            language,
            obEventClass,
            obNumber
        );
        BlockSourceValidator.Validate(blockType, language, xml);
        var tempFile = Path.Combine(Path.GetTempPath(), $"tia-mcp-create-{Guid.NewGuid():N}.xml");

        try
        {
            File.WriteAllText(tempFile, xml, System.Text.Encoding.UTF8);
            PlcWriteExecutionScope.MarkPossible();
            foreach (
                PlcBlock block in group.Blocks.Import(new FileInfo(tempFile), ImportOptions.None)
            )
            {
                return block;
            }

            throw new WorkerOperationException(
                WorkerFailureCategories.WorkerOperationFailed,
                $"Importing block '{blockName}' returned no block."
            );
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    private static void Capture(
        PlcSoftwareLocator.DiscoveredPlcSoftware owner,
        string kind,
        string? canonicalParent,
        string actualName
    )
    {
        if (!PlcWriteExecutionScope.IsEnabled)
            return;
        if (string.IsNullOrEmpty(canonicalParent))
            throw new InvalidOperationException(
                "The selected PLC target has no canonical parent identity."
            );
        var path = canonicalParent + "/" + actualName;
        PlcWriteExecutionScope.SetTarget(
            new PlcWriteExecutionTargetInfo
            {
                Kind = kind,
                DeviceName = owner.DeviceName,
                PlcName = owner.Software.Name,
                Name = actualName.Substring(actualName.LastIndexOf('/') + 1),
                BlockPath = path,
            }
        );
    }
}
