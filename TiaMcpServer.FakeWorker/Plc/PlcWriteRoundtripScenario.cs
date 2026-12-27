using System.Text.Json;
using TiaMcpServer.Contracts.Block;
using TiaMcpServer.Contracts.CrossReferences;
using TiaMcpServer.Contracts.Json;
using TiaMcpServer.Contracts.Network;
using TiaMcpServer.Contracts.Plc;
using TiaMcpServer.Contracts.Project;
using TiaMcpServer.Contracts.Shared;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OpennessWorker.Worker;

namespace TiaMcpServer.FakeWorker.Plc;

/// <summary>
/// Stateful <c>plc-write-roundtrip</c> fixture: a root PLC (software PLC_1 on device Station_1)
/// and a grouped PLC (software PLC_2 on device PLC_1, so "PLC_1" names both). Reads observe
/// earlier writes in the same FakeWorker process. Block exports of Empty_DB return empty text and
/// of Locked fail, to model unreadable content.
/// With <c>inventoryIncomplete</c> the inventory reports a PLC whose tag tables could not be read;
/// <c>incompleteAfterWrite</c> does the same once any write succeeded (late block, failed verification);
/// <c>exportLostAfterWrite</c> makes block exports fail once any write succeeded (the post-write hash re-export);
/// <c>driftAtImport</c> edits block content just before an import checks its hash (a TIA UI edit);
/// <c>driftAfterWrite</c> changes exports after an earlier mutation, exercising a dependent late replan;
/// <c>skippedBlock</c> makes the tree walker report an unreadable block under PLC_1's program blocks.
/// <c>failTagReadBack</c> leaves the update applied and reports an error for the final tag read.
/// <c>rejectExternalAccessible</c> rejects that flag after the name, data type and address were applied.
/// Creating the tag <c>RejectedByPortal</c>, or a block, block group or tag table whose name is taken, fails as Portal's own
/// rejection (<c>engineering_rejected</c> with Siemens evidence): the worker no longer pre-checks those names.
/// Creating a tag whose name the table already holds returns the live-captured Siemens document verbatim.
/// Source comments <c>// fixture: shared-compile-errors</c>, <c>// fixture: shared-compile-worker-failure</c>,
/// and <c>// fixture: shared-compile-malformed</c> select the corresponding later compile outcome on that PLC.
/// Type content containing <c>fixture: type-compile-failed</c> reports a failed whole-PLC compile
/// (an unrelated broken block, #261) while the type update itself completes.
/// </summary>
sealed class PlcWriteRoundtripScenario(
    Func<string, BlockImportOutcomeInfo> completedOutcome,
    bool inventoryIncomplete = false,
    bool incompleteAfterWrite = false,
    bool driftAtImport = false,
    bool skippedBlock = false,
    bool exportLostAfterWrite = false,
    bool driftAfterWrite = false,
    string? importFailure = null,
    bool invalidImportOutcome = false,
    bool normalizeReadBackConstant = false,
    bool transformReadBackOnCompile = false,
    bool failTagReadBack = false,
    bool rejectExternalAccessible = false,
    bool losePortalAtFinalRead = false
)
{
    private const string TagReadBackError =
        "InvalidOperationException: scripted tag read-back failure";

    private const string RejectedTagName = "RejectedByPortal";

    private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;

    private sealed class Group(string name, bool isSystem = false)
    {
        public string Name { get; } = name;
        public bool IsSystem { get; } = isSystem;
        public List<Group> Groups { get; } = new();
        public HashSet<string> Types { get; } = new(Names);
        public List<(string Name, string Type, string Language, int Number)> Blocks { get; } =
            new();
    }

    private sealed class Plc(string software, string device)
    {
        public string Software { get; } = software;
        public string Device { get; } = device;
        public List<TagTableInfo> Tables { get; } = new();
        public Group Root { get; } = new("Program blocks");
        public Group TypeRoot { get; } = new("PLC data types");
    }

    private readonly List<Plc> _plcs = Fixture();
    private readonly Dictionary<string, string> _content = new(Names);
    private bool _wrote;
    private PlcWriteExecutionInfo? _execution;

    private bool InventoryIncomplete => inventoryIncomplete || incompleteAfterWrite && _wrote;

    public string Handle(string line, string? fallbackProjectPath)
    {
        var request = JsonSerializer.Deserialize<WorkerRequest>(line, WorkerJson.Envelope)!;
        _execution = IsMutation(request.Method)
            ? new PlcWriteExecutionInfo { MutationState = PlcWriteMutationStates.None }
            : null;
        try
        {
            var response = Dispatch(request, fallbackProjectPath);
            _wrote |=
                request.Method
                    is not (
                        "list_tag_tables"
                        or "browse_project_tree_v3_snapshot"
                        or "get_block_content"
                        or "get_type_content"
                        or "read_cross_references"
                        or "read_hardware_config"
                        or "compile_check"
                    );
            return WithExecution(response);
        }
        catch (WorkerOperationException ex)
        {
            // An exception fixture carries its own attempted import outcome; otherwise a content
            // update reports a not-started preflight outcome, separate from the execution envelope.
            var outcome = ex.BlockImportOutcome
                ?? (
                    request.Method
                        is not ("update_block_logic" or "update_type_content" or "create_type")
                        ? null
                        : new BlockImportOutcomeInfo
                        {
                            ImportStage = "not_started",
                            ImportResultState = "unavailable",
                            TargetMutationCommitted = false,
                            CompileStage = "not_started",
                            FinalReadStage = "not_started",
                            ContentRelation = "unknown",
                            TemporarySourceState =
                                request.Format == SourceFormatNames.Source
                                    ? "not_created"
                                    : "not_applicable",
                        }
                );
            return JsonSerializer.Serialize(
                new WorkerResponse
                {
                    Success = false,
                    FailureCategory = ex.FailureCategory,
                    Error = ex.Message,
                    BlockImportOutcome = outcome,
                    EngineeringError = ex.EngineeringError,
                    PlcWriteExecution = _execution,
                },
                WorkerJson.Envelope
            );
        }
    }

    private static bool IsMutation(string method) =>
        method
            is "update_block_logic"
                or "update_type_content"
                or "create_type"
                or "delete_type"
                or "create_block"
                or "delete_block"
                or "create_block_group"
                or "delete_block_group"
                or "create_type_group"
                or "delete_type_group"
                or "create_tag_table"
                or "delete_tag_table"
                or "create_tag"
                or "update_tag"
                or "delete_tag"
                or "create_user_constant"
                or "update_user_constant"
                or "delete_user_constant";

    private string WithExecution(string document)
    {
        if (_execution is null)
            return document;
        var response = JsonSerializer.Deserialize<WorkerResponse>(document, WorkerJson.Envelope)!;
        response.PlcWriteExecution = _execution;
        return JsonSerializer.Serialize(response, WorkerJson.Envelope);
    }

    private void MutationBoundary() =>
        _execution = new PlcWriteExecutionInfo
        {
            Target = _execution?.Target,
            MutationState = PlcWriteMutationStates.Possible,
        };

    private void Target(
        Plc plc,
        string kind,
        string? name = null,
        string? blockPath = null,
        string? typePath = null,
        TagTableInfo? table = null
    ) =>
        _execution = new PlcWriteExecutionInfo
        {
            MutationState = _execution?.MutationState ?? PlcWriteMutationStates.None,
            Target = new PlcWriteExecutionTargetInfo
            {
                Kind = kind,
                DeviceName = plc.Device,
                PlcName = plc.Software,
                FolderPath = table?.FolderPath,
                TableName = table?.Name,
                Name = name,
                BlockPath = blockPath,
                TypePath = typePath,
            },
        };

    private string Dispatch(WorkerRequest request, string? fallbackProjectPath) =>
        request.Method switch
        {
            // Lets the write fixtures bind to the scenario like any other project.
            "read_hardware_config" => Ok(new HardwareConfigInfo()),
            "list_tag_tables" => Ok(
                new PlcTagInventoryInfo
                {
                    IsComplete = !InventoryIncomplete,
                    Messages = InventoryIncomplete
                        ? new()
                        {
                            "The tag tables of PLC 'Hidden_PLC' could not be read: access denied.",
                        }
                        : new(),
                    Plcs = _plcs
                        .Where(p => request.PlcName is null || Matches(p, request.PlcName))
                        .Select(p => new PlcTagInventoryPlcInfo
                        {
                            PlcName = p.Software,
                            DeviceName = p.Device,
                            Tables = p.Tables,
                        })
                        .ToList(),
                }
            ),
            "browse_project_tree_v3_snapshot" => Tree(request, fallbackProjectPath),
            "get_block_content" => Export(request),
            "get_type_content" => ExportType(request),
            "read_cross_references" => ReadTypeReferences(request),
            "update_block_logic" => UpdateBlock(request),
            "update_type_content" or "create_type" => ImportType(request),
            "delete_type" => DeleteType(request),
            "create_type_group" or "delete_type_group" => TypeGroupWrite(request),
            "compile_check" => Compile(request),
            "create_block" or "delete_block" or "create_block_group" or "delete_block_group" =>
                BlockWrite(request),
            _ => TagWrite(request),
        };

    private static List<Plc> Fixture()
    {
        var plc1 = new Plc("PLC_1", "Station_1");
        plc1.Tables.Add(
            new TagTableInfo
            {
                Name = "Default tag table",
                FolderPath = "/",
                IsDefault = true,
                Tags =
                {
                    new TagInfo
                    {
                        Name = "Start",
                        DataType = "Bool",
                        LogicalAddress = "%I0.0",
                        ExternalAccessible = true,
                        ExternalVisible = true,
                        ExternalWritable = true,
                    },
                },
                UserConstants =
                {
                    new UserConstantInfo
                    {
                        Name = "MaxSpeed",
                        DataType = "Int",
                        Value = "100",
                    },
                },
            }
        );
        plc1.Tables.Add(
            new TagTableInfo
            {
                Name = "Motors",
                FolderPath = "/Line",
                Tags =
                {
                    new TagInfo
                    {
                        Name = "Motor1",
                        DataType = "Bool",
                        LogicalAddress = "%Q0.0",
                    },
                },
                UserConstants =
                {
                    new UserConstantInfo
                    {
                        Name = "Unreadable",
                        DataType = "Int",
                        Value = null,
                    },
                },
            }
        );
        plc1.Root.Blocks.AddRange(
            new[]
            {
                ("Main", "OB", "LAD", 1),
                ("Empty_DB", "GlobalDB", "DB", 1),
                ("Locked", "FC", "LAD", 1),
            }
        );
        var motors = new Group("Motors");
        motors.Blocks.Add(("FB_Motor", "FB", "SCL", 1));
        var legacy = new Group("Legacy");
        legacy.Blocks.Add(("FC_Old", "FC", "LAD", 2));
        motors.Groups.Add(legacy);
        var system = new Group("System blocks", isSystem: true);
        system.Blocks.Add(("TCON", "FB", "STL", 65));
        plc1.Root.Groups.AddRange(new[] { motors, system });
        plc1.TypeRoot.Types.Add("UDT_Settings");
        var recipes = new Group("Recipes");
        recipes.Types.Add("UDT_RecipeRow");
        var archive = new Group("RecipesArchive");
        archive.Types.Add("UDT_RecipeRow");
        plc1.TypeRoot.Groups.AddRange(new[] { recipes, archive });

        var plc2 = new Plc("PLC_2", "PLC_1");
        plc2.Tables.Add(
            new TagTableInfo
            {
                Name = "Default tag table",
                FolderPath = "/",
                IsDefault = true,
                Tags =
                {
                    new TagInfo
                    {
                        Name = "Start",
                        DataType = "Bool",
                        LogicalAddress = "%I0.0",
                        ExternalAccessible = true,
                        ExternalVisible = true,
                        ExternalWritable = true,
                    },
                },
            }
        );
        plc2.Root.Blocks.Add(("Main", "OB", "LAD", 1));
        return new List<Plc> { plc1, plc2 };
    }

    private string Tree(WorkerRequest request, string? fallbackProjectPath)
    {
        var selector = request.StartSelector;
        if (selector is not { Count: 2 })
            Throw(
                WorkerFailureCategories.ValidationError,
                "expected a [Device, PlcSoftware] selector"
            );
        var plc = _plcs.SingleOrDefault(p =>
            Names.Equals(p.Device, selector![0].Name) && Names.Equals(p.Software, selector[1].Name)
        )
            ?? Throw<Plc>(
                WorkerFailureCategories.TargetNotFound,
                "The typed project-tree selector did not resolve to a target."
            );
        var tables = new ProjectTreeNode
        {
            Name = "PLC tags",
            NodeType = ProjectTreeNodeTypes.TagTableFolder,
            Children = new(),
        };
        foreach (var table in plc.Tables)
        {
            var folder = tables;
            foreach (
                var segment in table.FolderPath.Split('/', StringSplitOptions.RemoveEmptyEntries)
            )
            {
                var next = folder.Children!.FirstOrDefault(c =>
                    c.NodeType == ProjectTreeNodeTypes.TagTableFolder
                    && Names.Equals(c.Name, segment)
                );
                if (next is null)
                    folder.Children!.Add(
                        next = new ProjectTreeNode
                        {
                            Name = segment,
                            NodeType = ProjectTreeNodeTypes.TagTableFolder,
                            Children = new(),
                        }
                    );
                folder = next;
            }

            folder.Children!.Add(
                new ProjectTreeNode
                {
                    Name = table.Name,
                    NodeType = ProjectTreeNodeTypes.TagTable,
                    Children = new(),
                }
            );
        }

        var software = new ProjectTreeNode
        {
            Name = plc.Software,
            NodeType = ProjectTreeNodeTypes.PlcSoftware,
            Children = new()
            {
                GroupNode(plc.Root, ProjectTreeNodeTypes.BlockFolder),
                tables,
                TypeGroupNode(plc.TypeRoot),
            },
        };
        return JsonSerializer.Serialize(
            new WorkerResponse
            {
                Success = true,
                ResolvedProjectPath = request.ProjectPath ?? fallbackProjectPath,
                Payload = WorkerJson.SerializePayload(
                    new ProjectTreeBrowseResultInfo
                    {
                        StartSelector = new()
                        {
                            new() { NodeType = ProjectTreeNodeTypes.Device, Name = plc.Device },
                            new()
                            {
                                NodeType = ProjectTreeNodeTypes.PlcSoftware,
                                Name = plc.Software,
                            },
                        },
                        Depth = request.Depth,
                        Roots = new() { software },
                        Skipped =
                            skippedBlock && plc.Software == "PLC_1"
                                ? new()
                                {
                                    new()
                                    {
                                        ParentPath = new()
                                        {
                                            new()
                                            {
                                                NodeType = ProjectTreeNodeTypes.Device,
                                                Name = plc.Device,
                                            },
                                            new()
                                            {
                                                NodeType = ProjectTreeNodeTypes.PlcSoftware,
                                                Name = plc.Software,
                                            },
                                            new()
                                            {
                                                NodeType = ProjectTreeNodeTypes.BlockFolder,
                                                Name = plc.Root.Name,
                                            },
                                        },
                                        NodeType = ProjectTreeNodeTypes.Fc,
                                        Reason = "The block could not be read: access denied.",
                                    },
                                }
                                : new(),
                    }
                ),
            },
            WorkerJson.Envelope
        );
    }

    private static ProjectTreeNode GroupNode(Group group, string nodeType) =>
        new()
        {
            Name = group.Name,
            NodeType = nodeType,
            Children = group
                .Blocks.Select(b => new ProjectTreeNode
                {
                    Name = b.Name,
                    NodeType = b.Type,
                    Children = new(),
                    Details = group.IsSystem
                        ? new()
                        {
                            ["Number"] = b.Number.ToString(),
                            ["ProgrammingLanguage"] = b.Language,
                            ["IsSystemBlock"] = "true",
                        }
                        : new()
                        {
                            ["Number"] = b.Number.ToString(),
                            ["ProgrammingLanguage"] = b.Language,
                        },
                })
                .Concat(
                    group.Groups.Select(g =>
                        GroupNode(
                            g,
                            g.IsSystem
                                ? ProjectTreeNodeTypes.SystemBlockFolder
                                : ProjectTreeNodeTypes.BlockFolder
                        )
                    )
                )
                .ToList(),
        };

    private string Export(WorkerRequest request)
    {
        var (plc, _, block, path) = ResolveBlock(request.BlockPath!);
        if (exportLostAfterWrite && _wrote)
            Throw(
                WorkerFailureCategories.WorkerOperationFailed,
                "The block could not be exported after the write."
            );
        if (block == "Locked")
            Throw(
                WorkerFailureCategories.WorkerOperationFailed,
                "The block could not be exported: access denied."
            );
        if (block == "Empty_DB")
            return Ok(string.Empty);
        return Ok(Content(plc, path, request.Format ?? SourceFormatNames.Xml));
    }

    private string ExportType(WorkerRequest request)
    {
        var (plc, _, _, path) = ResolveType(request.TypePath!);
        return Ok(Content(plc, path, request.Format ?? SourceFormatNames.Source));
    }

    private string UpdateBlock(WorkerRequest request)
    {
        var format = request.Format ?? SourceFormatNames.Xml;
        if (request.DeferBlockCompilation && format != SourceFormatNames.Source)
            Throw(
                WorkerFailureCategories.ValidationError,
                "Block compilation can only be deferred for source imports."
            );
        var (plc, _, block, path) = ResolveBlock(request.BlockPath!);
        Target(plc, "Block", block, blockPath: path);
        if (driftAtImport)
            _content[Key(path, format)] = "<Block edited-in-tia-ui=\"true\"/>";
        RequireHash(request, format, Content(plc, path, format));
        MutationBoundary();
        // Item-local source fixtures preserve earlier committed imports in the same batch.
        if (
            request.Content!.Contains(
                "// fixture: shared-import-generation-failure",
                StringComparison.Ordinal
            )
        )
            throw PortalRejection(
                "The scripted source generation was rejected.",
                RejectedImportOutcome(format)
            );
        if (importFailure is not null)
        {
            if (importFailure == WorkerFailureCategories.EngineeringRejected)
                throw PortalRejection(
                    "The block import was rejected.",
                    RejectedImportOutcome(format)
                );
            throw new WorkerOperationException(
                importFailure,
                "The scripted block import failed.",
                blockImportOutcome: new BlockImportOutcomeInfo
                {
                    ImportStage = "unknown",
                    CompileStage = "unavailable",
                    FinalReadStage = "unavailable",
                    TemporarySourceState =
                        format == SourceFormatNames.Source ? "unknown" : "not_applicable",
                }
            );
        }
        _content[Key(path, format)] = normalizeReadBackConstant
            ? request.Content!.Replace(
                "<ConstantType>LReal</ConstantType>",
                "<ConstantType>Real</ConstantType>",
                StringComparison.Ordinal
            )
            : request.Content!;
        if (
            invalidImportOutcome
            || request.Content.Contains(
                "// fixture: shared-import-protocol-error",
                StringComparison.Ordinal
            )
        )
            return JsonSerializer.Serialize(
                new WorkerResponse { Success = true, Payload = "Import succeeded." },
                WorkerJson.Envelope
            );
        var outcome = completedOutcome(format);
        if (request.DeferBlockCompilation)
            outcome = outcome with
            {
                CompileStage = "deferred",
                CompileReport = null,
                CompileDetailsOmitted = false,
            };
        if (
            losePortalAtFinalRead
            || request.Content.Contains(
                "// fixture: shared-import-committed-failure",
                StringComparison.Ordinal
            )
        )
            return JsonSerializer.Serialize(
                new WorkerResponse
                {
                    Success = false,
                    FailureCategory = losePortalAtFinalRead
                        ? WorkerFailureCategories.PortalLost
                        : WorkerFailureCategories.WorkerOperationFailed,
                    Error = losePortalAtFinalRead
                        ? "The scripted Portal connection was lost during the final block read."
                        : "The scripted final read failed after the source import committed.",
                    BlockImportOutcome = outcome with
                    {
                        FinalReadStage = "unavailable",
                        TargetPresent = null,
                        ContentRelation = "unknown",
                    },
                },
                WorkerJson.Envelope
            );
        return JsonSerializer.Serialize(
            new WorkerResponse
            {
                Success = true,
                Payload = "Import succeeded.",
                BlockImportOutcome = outcome,
            },
            WorkerJson.Envelope
        );
    }

    private string Compile(WorkerRequest request)
    {
        if (request.BlockPath is not null)
            Throw(
                WorkerFailureCategories.ValidationError,
                "Shared compilation requires a null blockPath."
            );
        var plcs = _plcs
            .Where(p => request.PlcName is null || Matches(p, request.PlcName))
            .ToArray();
        if (transformReadBackOnCompile)
        {
            foreach (
                var key in _content
                    .Keys.Where(key =>
                        plcs.Any(plc =>
                            key.StartsWith(
                                $"source:{plc.Software}/",
                                StringComparison.OrdinalIgnoreCase
                            )
                        )
                    )
                    .ToArray()
            )
                _content[key] = _content[key]
                    .Replace(
                        "READBACK_BEFORE_COMPILE",
                        "READBACK_AFTER_COMPILE",
                        StringComparison.Ordinal
                    );
        }
        var content = plcs.SelectMany(p =>
                _content.Where(entry =>
                    entry.Key.StartsWith(
                        $"source:{p.Software}/",
                        StringComparison.OrdinalIgnoreCase
                    )
                )
            )
            .Select(entry => entry.Value)
            .ToArray();
        if (
            content.Any(value =>
                value.Contains(
                    "// fixture: shared-compile-worker-failure",
                    StringComparison.Ordinal
                )
            )
        )
            Throw(
                WorkerFailureCategories.WorkerOperationFailed,
                "The scripted shared compile failed."
            );
        if (
            content.Any(value =>
                value.Contains("// fixture: shared-compile-malformed", StringComparison.Ordinal)
            )
        )
            return Ok("{\"untrustedCompilePayload\":\"not a compile report\"}");

        var report = new CompileCheckReport
        {
            Scope = "plc",
            BlockPath = null,
            Plcs = plcs.Select(plc =>
                {
                    var errors = _content.Any(entry =>
                        entry.Key.StartsWith(
                            $"source:{plc.Software}/",
                            StringComparison.OrdinalIgnoreCase
                        )
                        && entry.Value.Contains(
                            "// fixture: shared-compile-errors",
                            StringComparison.Ordinal
                        )
                    )
                        ? 1
                        : 0;
                    return new PlcCompileInfo
                    {
                        PlcName = plc.Software,
                        DeviceName = plc.Device,
                        State = errors == 0 ? "Success" : "Error",
                        ErrorCount = errors,
                        Messages =
                            errors == 0
                                ? new()
                                : new()
                                {
                                    new()
                                    {
                                        Severity = "Error",
                                        Description = "The scripted source has a compile error.",
                                        Path = "Blocks",
                                    },
                                },
                    };
                })
                .ToList(),
        };
        report.TotalErrorCount = report.Plcs.Sum(plc => plc.ErrorCount);
        report.OverallState = report.TotalErrorCount == 0 ? "Success" : "Error";
        return Ok(report);
    }

    private string ImportType(WorkerRequest request)
    {
        var format = request.Format ?? SourceFormatNames.Source;
        var create = request.Method == "create_type";
        var (plc, group, type, path) = ResolveType(request.TypePath!, create);
        Target(plc, "Type", type, typePath: path);
        if (!create)
            RequireHash(request, format, Content(plc, path, format));
        if (create && format == SourceFormatNames.Source && group.Types.Contains(type))
            Throw(
                WorkerFailureCategories.ValidationError,
                $"PLC data type '{type}' already exists."
            );
        MutationBoundary();
        if (create && !group.Types.Add(type))
            throw PortalRejection(
                $"PLC data type '{type}' already exists.",
                RejectedImportOutcome(format)
            );
        _content[Key(path, format)] = request.Content!;
        return JsonSerializer.Serialize(
            new WorkerResponse
            {
                Success = true,
                Payload = WorkerJson.SerializePayload(
                    new PlcTypeImportResultInfo
                    {
                        Operation = request.Method,
                        TypePath = request.TypePath!,
                        TypeName = type,
                        Format = format,
                        ProjectNodeRemoved = true,
                        GeneratedObjectCount = 1,
                    }
                ),
                BlockImportOutcome = Block.BlockScenarios.CompletedTypeOutcome(
                    format,
                    request.Content!.Contains(
                        "fixture: type-compile-failed",
                        StringComparison.Ordinal
                    )
                        ? "failed"
                        : "succeeded"
                ),
            },
            WorkerJson.Envelope
        );
    }

    private string DeleteType(WorkerRequest request)
    {
        var (plc, group, type, path) = ResolveType(request.TypePath!);
        Target(plc, "Type", type, typePath: path);
        MutationBoundary();
        if (Names.Equals(type, "UDT_InWork"))
            throw PortalRejection("The type is linked to an InWork library version.");
        group.Types.Remove(type);
        RemoveTypeContent(path);
        return Ok(
            new PlcTypeMutationResultInfo
            {
                Success = true,
                Operation = request.Method,
                PlcName = plc.Software,
                TypePath = request.TypePath!,
                TypeName = type,
            }
        );
    }

    private string TypeGroupWrite(WorkerRequest request)
    {
        var address = PlcTypeAddress.Parse(request.TypePath!);
        var plc = FindPlc(address.PlcName);
        if (address.UsesSoftwareUnit)
            Throw(WorkerFailureCategories.TargetNotFound, "The fixture has no software units.");
        var (group, parentPath) = WalkTypes(plc, address.FolderPath);
        if (request.Method == "create_type_group")
        {
            MutationBoundary();
            if (group.Groups.Any(g => Names.Equals(g.Name, address.TypeName)))
                throw PortalRejection("The type group already exists.");
            group.Groups.Add(new Group(address.TypeName));
            Target(
                plc,
                "TypeGroup",
                address.TypeName,
                typePath: TypeChildPath(parentPath, address.TypeName)
            );
        }
        else
        {
            var doomed = group.Groups.FirstOrDefault(g => Names.Equals(g.Name, address.TypeName))
                ?? Throw<Group>(
                    WorkerFailureCategories.TargetNotFound,
                    $"Type group '{address.TypeName}' was not found."
                );
            var path = TypeChildPath(parentPath, doomed.Name);
            Target(plc, "TypeGroup", doomed.Name, typePath: path);
            MutationBoundary();
            RemoveGroupTypeContent(doomed, path);
            group.Groups.Remove(doomed);
        }

        return Ok(
            new PlcTypeMutationResultInfo
            {
                Success = true,
                Operation = request.Method,
                PlcName = plc.Software,
                TypePath = request.TypePath!,
                TypeName = address.TypeName,
            }
        );
    }

    private static ProjectTreeNode TypeGroupNode(Group group) =>
        new()
        {
            Name = group.Name,
            NodeType = ProjectTreeNodeTypes.TypeFolder,
            Children = group
                .Types.Select(type => new ProjectTreeNode
                {
                    Name = type,
                    NodeType = ProjectTreeNodeTypes.Type,
                    Children = new(),
                })
                .Concat(group.Groups.Select(TypeGroupNode))
                .ToList(),
        };

    private void RemoveGroupTypeContent(Group group, string path)
    {
        foreach (var type in group.Types)
            RemoveTypeContent(TypeChildPath(path, type));
        foreach (var child in group.Groups)
            RemoveGroupTypeContent(child, TypeChildPath(path, child.Name));
    }

    private void RemoveTypeContent(string path)
    {
        _content.Remove(Key(path, SourceFormatNames.Source));
        _content.Remove(Key(path, SourceFormatNames.Xml));
    }

    private static string TypeChildPath(string parent, string name) =>
        $"{parent}/{PlcTypeAddress.EscapeSegment(name)}";

    private static (Group Group, string Path) WalkTypes(Plc plc, IEnumerable<string> folders)
    {
        var current = plc.TypeRoot;
        var path = PlcTypeAddress.RootPath(plc.Software);
        foreach (var folder in folders)
        {
            current = current.Groups.FirstOrDefault(g => Names.Equals(g.Name, folder))
                ?? Throw<Group>(
                    WorkerFailureCategories.TargetNotFound,
                    $"Type folder '{folder}' not found."
                );
            path = TypeChildPath(path, current.Name);
        }
        return (current, path);
    }

    private string ReadTypeReferences(WorkerRequest request)
    {
        if (request.CrossReferenceSelector is not { PlcType: { } selector } target)
            return Throw<string>(
                WorkerFailureCategories.InvalidSelector,
                "Expected a PLC type selector."
            );
        var (plc, _, type, path) = ResolveType(selector.TypePath);
        CrossReferenceTargetInfo[] references =
            Names.Equals(type, "UDT_Settings")
                ?
                [
                    TypeUser("FB_Motor", "FB", $"{plc.Software}/Blocks/Motors/FB_Motor", "UsedBy"),
                    TypeUser(
                        "DB_Settings",
                        "DB",
                        $"{plc.Software}/Blocks/DB_Settings",
                        "TypeInstance"
                    ),
                    TypeUser(
                        "UDT_Recipe",
                        "Type",
                        $"{PlcTypeAddress.RootPath(plc.Software)}/UDT_Recipe",
                        "TypeInstance"
                    ),
                ]
            : Names.Equals(
                path,
                $"{PlcTypeAddress.RootPath(plc.Software)}/RecipesArchive/UDT_RecipeRow"
            )
                ?
                [
                    TypeUser(
                        "FB_RecipeArchive",
                        "FB",
                        $"{plc.Software}/Blocks/FB_RecipeArchive",
                        "UsedBy"
                    ),
                ]
            : [];
        return Ok(
            new CrossReferenceReport
            {
                Target = target,
                Filter = request.CrossReferenceFilter ?? CrossReferenceFilterNames.Default,
                IsComplete = true,
                OwnerQueryCount = 1,
                SuccessfulOwnerQueryCount = 1,
                TotalSourceCount = 1,
                TotalReferenceCount = references.Length,
                TotalLocationCount = references.Length,
                Sources =
                [
                    new()
                    {
                        Name = type,
                        TypeName = "Type",
                        Path = path,
                        Device = plc.Device,
                        References = references.ToList(),
                    },
                ],
            }
        );
    }

    private static CrossReferenceTargetInfo TypeUser(
        string name,
        string type,
        string path,
        string referenceType
    ) =>
        new()
        {
            Name = name,
            TypeName = type,
            Path = path,
            Locations = [new() { Access = "Declaration", ReferenceType = referenceType }],
        };

    private string BlockWrite(WorkerRequest request)
    {
        var address = BlockAddress.Parse(request.BlockPath!);
        var plc = FindPlc(address.PlcName);
        var group = address.IsDeterministic ? Walk(plc.Root, address.FolderPath) : plc.Root;
        string path;
        int? number = null;
        ObEventClass? obClass = null;
        switch (request.Method)
        {
            case "create_block":
                (number, obClass) = PickNumber(plc, request);
                MutationBoundary();
                if (group.Blocks.Any(b => Names.Equals(b.Name, address.BlockName)))
                    throw PortalRejection("The block already exists.");
                group.Blocks.Add(
                    (
                        address.BlockName,
                        request.BlockType!,
                        request.BlockType == "GlobalDB" ? "DB" : request.Language ?? "LAD",
                        number.Value
                    )
                );
                var createdBlock = group.Blocks[^1];
                path = BlocksPath(plc, address.FolderPath, createdBlock.Name);
                Target(plc, "Block", createdBlock.Name, blockPath: path);
                break;
            case "delete_block":
                var (_, owner, block, blockPath) = ResolveBlock(request.BlockPath!);
                Target(plc, "Block", block, blockPath: blockPath);
                MutationBoundary();
                owner.Blocks.RemoveAll(b => b.Name == block);
                path = blockPath;
                break;
            case "create_block_group":
                MutationBoundary();
                if (group.Groups.Any(g => Names.Equals(g.Name, address.BlockName)))
                    throw PortalRejection("The block group already exists.");
                var createdGroup = new Group(address.BlockName);
                group.Groups.Add(createdGroup);
                path = BlocksPath(plc, address.FolderPath, createdGroup.Name);
                Target(plc, "BlockGroup", createdGroup.Name, blockPath: path);
                break;
            default:
                var doomed = group.Groups.FirstOrDefault(g =>
                    Names.Equals(g.Name, address.BlockName)
                )
                    ?? Throw<Group>(
                        WorkerFailureCategories.TargetNotFound,
                        $"Block group '{address.BlockName}' was not found."
                    );
                path = BlocksPath(plc, address.FolderPath, doomed.Name);
                Target(plc, "BlockGroup", doomed.Name, blockPath: path);
                MutationBoundary();
                group.Groups.Remove(doomed);
                break;
        }

        return Ok(
            new BlockMutationResultInfo
            {
                Operation = request.Method,
                ProjectPath = request.ProjectPath,
                PlcName = plc.Software,
                BlockPath = path,
                BlockType = request.BlockType,
                Language = request.Language,
                Number = number,
                ObEventClass = obClass?.Name,
            }
        );
    }

    /// <summary>Mirrors the worker: the OB number rule over every OB of the PLC; other types take their lowest free number.</summary>
    private static (int Number, ObEventClass? Class) PickNumber(Plc plc, WorkerRequest request)
    {
        var sameType = AllBlocks(plc.Root)
            .Where(b => Names.Equals(b.Type, request.BlockType))
            .Select(b => b.Number)
            .ToHashSet();
        if (!Names.Equals(request.BlockType, "OB"))
            return (Enumerable.Range(1, ObNumberRules.Max).First(n => !sameType.Contains(n)), null);
        if (!ObEventClasses.TryGet(request.OBEventClass ?? ObEventClasses.Default, out var cls))
            Throw(
                WorkerFailureCategories.ValidationError,
                $"Unknown obEventClass '{request.OBEventClass}'."
            );
        var number = ObNumberRules.Pick(cls, sameType)
            ?? Throw<int>(
                cls.IsSingleton
                    ? WorkerFailureCategories.StateChanged
                    : WorkerFailureCategories.ValidationError,
                $"No OB number is free for event class '{cls.Name}'."
            );
        return (number, cls);
    }

    private static IEnumerable<(string Name, string Type, string Language, int Number)> AllBlocks(
        Group group
    ) => group.Blocks.Concat(group.Groups.SelectMany(AllBlocks));

    // A native rejection thrown inside the Siemens import call: the worker cannot tell whether
    // the target changed, and its read-back still sees the target.
    private static BlockImportOutcomeInfo RejectedImportOutcome(string? format) =>
        new()
        {
            ImportStage = "unknown",
            ImportResultState = "unavailable",
            TargetMutationCommitted = null,
            CompileStage = "unavailable",
            FinalReadStage = "succeeded",
            TargetPresent = true,
            ContentRelation = "unknown",
            TemporarySourceState =
                format == SourceFormatNames.Source ? "removed" : "not_applicable",
        };

    private static WorkerOperationException PortalRejection(
        string message,
        BlockImportOutcomeInfo? blockImportOutcome = null
    ) =>
        new(
            WorkerFailureCategories.EngineeringRejected,
            "TIA Portal rejected the operation: " + message,
            blockImportOutcome: blockImportOutcome,
            engineeringError: new EngineeringErrorInfo
            {
                Type = "EngineeringTargetInvocationException",
                Message = message,
                Inner =
                {
                    new EngineeringInnerErrorInfo
                    {
                        Type = "InvalidOperationException",
                        Message = "scripted cause",
                    },
                },
            }
        );

    /// <summary>Portal's create_tag collision as captured live (TIA Portal V21, English UI, 2026-10-26).</summary>
    internal const string LiveTagCollisionMessage =
        "Error when calling method 'Create' of type 'Siemens.Engineering.SW.Tags.PlcTagComposition'."
        + "\r\n\r\nAn attempt was made to create an object that already exists.";

    private static WorkerOperationException LiveTagCollision() =>
        new(
            WorkerFailureCategories.EngineeringRejected,
            "TIA Portal rejected the operation: " + LiveTagCollisionMessage,
            engineeringError: new EngineeringErrorInfo
            {
                Type = "EngineeringTargetInvocationException",
                Message = LiveTagCollisionMessage,
            }
        );

    private string TagWrite(WorkerRequest request)
    {
        var plc = FindPlc(request.PlcName);
        var folder =
            "/"
            + string.Join(
                "/",
                (request.FolderPath ?? "/").Split('/', StringSplitOptions.RemoveEmptyEntries)
            );
        var table = plc.Tables.FirstOrDefault(t =>
            Names.Equals(t.FolderPath, folder) && Names.Equals(t.Name, request.TableName)
        );
        string? memberName = null;
        PlcTagStateInfo? tagBefore = null;
        PlcTagStateInfo? tagObserved = null;
        string? tagReadBackError = null;
        switch (request.Method)
        {
            case "create_tag_table":
                MutationBoundary();
                if (plc.Tables.Any(t => Names.Equals(t.Name, request.TableName)))
                    throw PortalRejection("The tag table name is taken.");
                plc.Tables.Add(
                    table = new TagTableInfo { Name = request.TableName!, FolderPath = folder }
                );
                Target(plc, "TagTable", table: table);
                break;
            case "delete_tag_table":
                var deletedTable = Require(table, "tag table");
                Target(plc, "TagTable", table: deletedTable);
                MutationBoundary();
                plc.Tables.Remove(deletedTable);
                break;
            case "create_tag":
                Require(table, "tag table");
                MutationBoundary();
                if (request.Name == RejectedTagName)
                    throw PortalRejection("scripted rejection");
                if (table!.Tags.Any(t => Names.Equals(t.Name, request.Name)))
                    throw LiveTagCollision();
                var createdTag = new TagInfo
                {
                    Name = request.Name!,
                    DataType = request.DataType!,
                    LogicalAddress = request.LogicalAddress ?? string.Empty,
                    ExternalAccessible = true,
                    ExternalVisible = true,
                    ExternalWritable = true,
                };
                table.Tags.Add(createdTag);
                memberName = createdTag.Name;
                Target(plc, "Tag", memberName, table: table);
                break;
            case "update_tag":
                var tag = Require(
                    Require(table, "tag table")
                        .Tags.FirstOrDefault(t => Names.Equals(t.Name, request.Name)),
                    "tag"
                );
                Target(plc, "Tag", tag.Name, table: table);
                tagBefore = TagState(tag);
                MutationBoundary();
                tag.Name = request.NewName ?? tag.Name;
                tag.DataType = request.DataType ?? tag.DataType;
                tag.LogicalAddress = request.LogicalAddress ?? tag.LogicalAddress;
                if (rejectExternalAccessible && request.ExternalAccessible is not null)
                {
                    Target(plc, "Tag", tag.Name, table: table);
                    _execution!.TagUpdate = new() { Before = tagBefore, Observed = TagState(tag) };
                    throw PortalRejection("scripted external-access rejection");
                }
                tag.ExternalAccessible = request.ExternalAccessible ?? tag.ExternalAccessible;
                tag.ExternalVisible = request.ExternalVisible ?? tag.ExternalVisible;
                tag.ExternalWritable = request.ExternalWritable ?? tag.ExternalWritable;
                if (request.ExternalWritable is true)
                    tag.ExternalAccessible = true;
                if (failTagReadBack)
                    tagReadBackError = TagReadBackError;
                else
                    tagObserved = TagState(tag);
                memberName = tag.Name;
                Target(plc, "Tag", memberName, table: table);
                break;
            case "delete_tag":
                var deletedTag = Require(
                    Require(table, "tag table")
                        .Tags.FirstOrDefault(t => Names.Equals(t.Name, request.Name)),
                    "tag"
                );
                memberName = deletedTag.Name;
                Target(plc, "Tag", memberName, table: table);
                MutationBoundary();
                table!.Tags.Remove(deletedTag);
                break;
            case "create_user_constant":
                Require(table, "tag table");
                MutationBoundary();
                var createdConstant = new UserConstantInfo
                {
                    Name = request.Name!,
                    DataType = request.DataType!,
                    Value = request.Value,
                };
                table!.UserConstants.Add(createdConstant);
                memberName = createdConstant.Name;
                Target(plc, "UserConstant", memberName, table: table);
                break;
            case "update_user_constant":
                var constant = Require(
                    Require(table, "tag table")
                        .UserConstants.FirstOrDefault(c => Names.Equals(c.Name, request.Name)),
                    "user constant"
                );
                memberName = constant.Name;
                Target(plc, "UserConstant", memberName, table: table);
                MutationBoundary();
                constant.DataType = request.DataType ?? constant.DataType;
                constant.Value = request.Value ?? constant.Value;
                break;
            case "delete_user_constant":
                var deletedConstant = Require(
                    Require(table, "tag table")
                        .UserConstants.FirstOrDefault(c => Names.Equals(c.Name, request.Name)),
                    "user constant"
                );
                memberName = deletedConstant.Name;
                Target(plc, "UserConstant", memberName, table: table);
                MutationBoundary();
                table!.UserConstants.Remove(deletedConstant);
                break;
            default:
                Throw(
                    WorkerFailureCategories.ValidationError,
                    $"unexpected plc-write-roundtrip method '{request.Method}'"
                );
                break;
        }

        var isConstant = request.Method.Contains("user_constant", StringComparison.Ordinal);
        var actualTable = Require(table, "tag table");
        return Ok(
            new TagMutationResultInfo
            {
                Operation = request.Method,
                ProjectPath = request.ProjectPath,
                PlcName = plc.Software,
                TableName = actualTable.Name,
                FolderPath = actualTable.FolderPath,
                TagName = request.Method.EndsWith("_tag", StringComparison.Ordinal)
                    ? memberName
                    : null,
                UserConstantName = isConstant ? memberName : null,
                Before = tagBefore,
                Observed = tagObserved,
                ReadBackError = tagReadBackError,
            }
        );
    }

    private static PlcTagStateInfo TagState(TagInfo tag) =>
        new()
        {
            Name = tag.Name,
            DataTypeName = tag.DataType,
            LogicalAddress = tag.LogicalAddress,
            ExternalAccessible = tag.ExternalAccessible,
            ExternalVisible = tag.ExternalVisible,
            ExternalWritable = tag.ExternalWritable,
        };

    private (Plc Plc, Group Group, string Block, string Path) ResolveBlock(string blockPath)
    {
        var address = BlockAddress.Parse(blockPath);
        var plc = FindPlc(address.PlcName);
        if (address.IsDeterministic)
        {
            var group = Walk(plc.Root, address.FolderPath);
            var block = group
                .Blocks.FirstOrDefault(b => Names.Equals(b.Name, address.BlockName))
                .Name
                ?? Throw<string>(
                    WorkerFailureCategories.TargetNotFound,
                    $"Block '{address.BlockName}' was not found."
                );
            return (plc, group, block, BlocksPath(plc, address.FolderPath, block));
        }

        var matches = UserBlocks(plc.Root, new List<string>())
            .Where(m => Names.Equals(m.Block, address.BlockName))
            .ToList();
        if (matches.Count != 1)
            Throw(
                matches.Count == 0
                    ? WorkerFailureCategories.TargetNotFound
                    : WorkerFailureCategories.TargetAmbiguous,
                $"Block '{address.BlockName}' was not resolved uniquely."
            );
        return (
            plc,
            matches[0].Group,
            matches[0].Block,
            BlocksPath(plc, matches[0].Folders, matches[0].Block)
        );
    }

    private static IEnumerable<(Group Group, List<string> Folders, string Block)> UserBlocks(
        Group group,
        List<string> folders
    ) =>
        group
            .Blocks.Select(b => (group, folders, b.Name))
            .Concat(
                group
                    .Groups.Where(g => !g.IsSystem)
                    .SelectMany(g => UserBlocks(g, folders.Append(g.Name).ToList()))
            );

    private (Plc Plc, Group Group, string Type, string Path) ResolveType(
        string typePath,
        bool create = false
    )
    {
        var address = PlcTypeAddress.Parse(typePath);
        if (create && !address.IsDeterministic)
            Throw(
                WorkerFailureCategories.ValidationError,
                "Type creation requires a deterministic path."
            );
        var plc = FindPlc(address.PlcName);
        if (address.UsesSoftwareUnit)
            Throw(WorkerFailureCategories.TargetNotFound, "The fixture has no software units.");
        var (group, groupPath) = WalkTypes(plc, address.FolderPath);
        if (create)
            return (plc, group, address.TypeName, TypeChildPath(groupPath, address.TypeName));

        IEnumerable<(Group Group, string Path)> groups = address.IsDeterministic
            ? [(group, groupPath)]
            : TypeGroups(group, groupPath);
        var matches = (
            from candidate in groups
            from type in candidate.Group.Types
            where Names.Equals(type, address.TypeName)
            select (plc, candidate.Group, type, TypeChildPath(candidate.Path, type))
        ).ToArray();
        return matches.Length switch
        {
            1 => matches[0],
            0 => Throw<(Plc, Group, string, string)>(
                WorkerFailureCategories.TargetNotFound,
                $"PLC data type '{address.TypeName}' was not found."
            ),
            _ => Throw<(Plc, Group, string, string)>(
                WorkerFailureCategories.TargetAmbiguous,
                $"PLC data type '{address.TypeName}' is ambiguous."
            ),
        };
    }

    private static IEnumerable<(Group Group, string Path)> TypeGroups(Group group, string path) =>
        new[] { (group, path) }.Concat(
            group.Groups.SelectMany(child => TypeGroups(child, TypeChildPath(path, child.Name)))
        );

    private Plc FindPlc(string? name)
    {
        var matches = _plcs.Where(p => name is null || Matches(p, name)).ToList();
        return matches.Count switch
        {
            1 => matches[0],
            0 => Throw<Plc>(WorkerFailureCategories.TargetNotFound, $"PLC '{name}' was not found."),
            _ => Throw<Plc>(WorkerFailureCategories.TargetAmbiguous, $"PLC '{name}' is ambiguous."),
        };
    }

    private static Group Walk(Group root, IEnumerable<string> folders)
    {
        var current = root;
        foreach (var folder in folders)
            current = current.Groups.FirstOrDefault(g =>
                !g.IsSystem && Names.Equals(g.Name, folder)
            )
                ?? Throw<Group>(
                    WorkerFailureCategories.TargetNotFound,
                    $"Block folder '{folder}' not found."
                );
        return current;
    }

    private string Content(Plc plc, string path, string format)
    {
        var content = _content.TryGetValue(Key(path, format), out var stored)
            ? stored
            : $"<Content of=\"{path}\" format=\"{format}\"/>";
        return driftAfterWrite && _wrote
            ? content + "\n<!-- changed after the prior mutation -->"
            : content;
    }

    private static void RequireHash(WorkerRequest request, string format, string current)
    {
        if (
            !string.Equals(
                request.ExpectedContentHash,
                ContentHashRules.Compute(format, current),
                StringComparison.Ordinal
            )
        )
            Throw(WorkerFailureCategories.StateChanged, "The content changed since it was read.");
    }

    private static T Require<T>(T? value, string what)
        where T : class =>
        value ?? Throw<T>(WorkerFailureCategories.TargetNotFound, $"The {what} was not found.");

    private static bool Matches(Plc plc, string name) =>
        Names.Equals(plc.Software, name) || Names.Equals(plc.Device, name);

    private static string BlocksPath(Plc plc, IEnumerable<string> folders, string name) =>
        string.Join("/", new[] { plc.Software, "Blocks" }.Concat(folders).Append(name));

    private static string Key(string path, string format) => $"{format}:{path}";

    private static string Ok(string payload) =>
        JsonSerializer.Serialize(
            new WorkerResponse { Success = true, Payload = payload },
            WorkerJson.Envelope
        );

    private static string Ok<T>(T payload) => Ok(WorkerJson.SerializePayload(payload));

    private static void Throw(string category, string message) =>
        throw new WorkerOperationException(category, message);

    private static T Throw<T>(string category, string message) =>
        throw new WorkerOperationException(category, message);
}
