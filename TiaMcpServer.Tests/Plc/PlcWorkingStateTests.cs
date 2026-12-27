using TiaMcpServer.Contracts.Plc;
using TiaMcpServer.Contracts.Project;
using TiaMcpServer.Plc;
using TiaMcpServer.ProjectTree;
using Xunit;

namespace TiaMcpServer.Tests.Plc;

public class PlcWorkingStateTests
{
    private const string Device = "Station_1";
    private const string Plc = "PLC_1";

    [Fact]
    public void TypeTouchesMatchCaseAndBareNamesButDistinguishPlcAliasesAndUnits()
    {
        var state = PlcWorkingState.Create(Inventory(), inventoryComplete: true, tree: null);
        state.Apply(
            new()
            {
                OperationId = "create",
                Operation = "create_type",
                TypePath = "PLC_1/Units/UnitA/Types/Folder/T",
            }
        );
        string? LastTouched(string path)
        {
            var resolution = state.Resolve(
                new()
                {
                    OperationId = "delete",
                    Operation = "delete_type",
                    TypePath = path,
                }
            );
            Assert.Null(resolution.Error);
            return state.LastTouchedBy(resolution.Effect!.Target);
        }

        Assert.Equal("create", LastTouched("plc_1/Units/unita/Types/folder/t"));
        Assert.Equal("create", LastTouched("t"));
        Assert.Null(LastTouched("Station_1/Units/UnitA/Types/Folder/T"));
        Assert.Null(LastTouched("PLC_1/Units/UnitB/Types/Folder/T"));
    }

    private static PlcTagInventoryPlcInfo Inventory() =>
        new()
        {
            PlcName = Plc,
            DeviceName = Device,
            Tables =
            {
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
                },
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
                },
            },
        };

    private static ProjectTreeNode Node(
        string type,
        string name,
        params ProjectTreeNode[] children
    ) =>
        new()
        {
            NodeType = type,
            Name = name,
            Children = children.ToList(),
        };

    private static ProjectTreeNode Block(
        string type,
        string name,
        string language,
        int number = 1,
        bool system = false
    ) =>
        new()
        {
            NodeType = type,
            Name = name,
            Children = new(),
            Details = system
                ? new()
                {
                    ["Number"] = number.ToString(),
                    ["ProgrammingLanguage"] = language,
                    ["IsSystemBlock"] = "true",
                }
                : new() { ["Number"] = number.ToString(), ["ProgrammingLanguage"] = language },
        };

    private static ProjectTreeObservation Tree(params ProjectTreeSkippedNodeInfo[] skipped) =>
        new(
            @"C:\Projects\Fake.ap21",
            new[]
            {
                Seg(ProjectTreeNodeTypes.Device, Device),
                Seg(ProjectTreeNodeTypes.PlcSoftware, Plc),
            },
            null,
            new[]
            {
                Node(
                    ProjectTreeNodeTypes.PlcSoftware,
                    Plc,
                    Node(
                        ProjectTreeNodeTypes.BlockFolder,
                        "Program blocks",
                        Block(ProjectTreeNodeTypes.Ob, "Main", "LAD"),
                        Block(ProjectTreeNodeTypes.Ob, "OB_ProgErr", "SCL", 121),
                        Node(
                            ProjectTreeNodeTypes.BlockFolder,
                            "Motors",
                            Block(ProjectTreeNodeTypes.Fb, "FB_Motor", "SCL"),
                            Node(
                                ProjectTreeNodeTypes.BlockFolder,
                                "Legacy",
                                Block(ProjectTreeNodeTypes.Fc, "FC_Old", "LAD")
                            )
                        ),
                        Node(
                            ProjectTreeNodeTypes.SystemBlockFolder,
                            "System blocks",
                            Block(ProjectTreeNodeTypes.Fb, "TCON", "STL", 65, system: true),
                            Block(ProjectTreeNodeTypes.Ob, "SysTimeErr", "SCL", 80, system: true)
                        )
                    ),
                    Node(
                        ProjectTreeNodeTypes.SoftwareUnit,
                        "Unit_A",
                        Node(
                            ProjectTreeNodeTypes.BlockFolder,
                            "Program blocks",
                            Block(ProjectTreeNodeTypes.Ob, "UnitDiag", "SCL", 82)
                        )
                    ),
                    Node(
                        ProjectTreeNodeTypes.TagTableFolder,
                        "PLC tags",
                        Node(
                            ProjectTreeNodeTypes.TagTableFolder,
                            "Line",
                            Node(ProjectTreeNodeTypes.TagTable, "Motors")
                        ),
                        Node(ProjectTreeNodeTypes.TagTable, "Default tag table")
                    ),
                    Node(
                        ProjectTreeNodeTypes.TypeFolder,
                        "PLC data types",
                        Node(ProjectTreeNodeTypes.Type, "UDT_Root"),
                        Node(
                            ProjectTreeNodeTypes.TypeFolder,
                            "Recipes",
                            Node(ProjectTreeNodeTypes.Type, "UDT_Recipe"),
                            Node(
                                ProjectTreeNodeTypes.TypeFolder,
                                "Old",
                                Node(ProjectTreeNodeTypes.Type, "UDT_Old")
                            )
                        ),
                        Node(ProjectTreeNodeTypes.TypeFolder, "Empty")
                    )
                ),
            },
            skipped,
            Array.Empty<string>()
        );

    private static ProjectTreeSelectorSegment Seg(string type, string name) =>
        new() { NodeType = type, Name = name };

    private static PlcWorkingState State(
        bool complete = true,
        params ProjectTreeSkippedNodeInfo[] skipped
    ) => PlcWorkingState.Create(Inventory(), complete, Tree(skipped));

    private static PlcOperationRequest Tag(
        string id,
        string operation,
        string name,
        string table = "Default tag table",
        string? folder = null
    ) =>
        new()
        {
            OperationId = id,
            Operation = operation,
            Name = name,
            TableName = table,
            FolderPath = folder,
            DataType = operation is "create_tag" or "create_user_constant" ? "Bool" : null,
            Value = operation == "create_user_constant" ? "1" : null,
        };

    private static PlcOperationRequest Types(string id, string operation, string path) =>
        new()
        {
            OperationId = id,
            Operation = operation,
            TypePath = path,
        };

    private static PlcOperationRequest Blocks(
        string id,
        string operation,
        string path,
        string? blockType = null
    ) =>
        new()
        {
            OperationId = id,
            Operation = operation,
            BlockPath = path,
            BlockType = blockType,
        };

    /// <summary>Runs the planner's overlay loop: resolve, record the dependency, apply.</summary>
    private static List<(PlcResolution Resolution, string? DependsOn)> Run(
        PlcWorkingState state,
        params PlcOperationRequest[] items
    )
    {
        var results = new List<(PlcResolution, string?)>();
        foreach (var item in items)
        {
            var resolution = state.Resolve(item);
            Assert.Null(resolution.Error);
            results.Add((resolution, state.LastTouchedBy(resolution.Effect!.Target)));
            state.Apply(item);
        }

        return results;
    }

    private static IEnumerable<string> GuardIds(PlcResolution resolution) =>
        resolution.Guards.Select(guard => guard.Id);

    private static PlcOperationRequest Ob(
        string id,
        string path,
        string? obEventClass = null,
        string blockType = "OB"
    ) =>
        new()
        {
            OperationId = id,
            Operation = "create_block",
            BlockPath = path,
            BlockType = blockType,
            ObEventClass = obEventClass,
        };

    private static string? Planned(PlcResolution resolution, string field) =>
        resolution.Effect!.Changes.SingleOrDefault(change => change.Field == field)?.Requested;

    [Fact]
    public void ObCreatePlansNumberInEffect()
    {
        var resolution = State().Resolve(Ob("ob", "PLC_1/Cycle2"));

        Assert.Null(resolution.Error);
        Assert.Empty(resolution.Guards);
        Assert.Contains(new PlcFieldChange("number", null, "123"), resolution.Effect!.Changes);
    }

    [Fact]
    public void ObCreateDefaultsObEventClassInEffect()
    {
        Assert.Equal(
            "ProgramCycle",
            Planned(State().Resolve(Ob("ob", "PLC_1/Cycle2")), "obEventClass")
        );
        Assert.Equal(
            "Startup",
            Planned(State().Resolve(Ob("ob", "PLC_1/Boot", "Startup")), "obEventClass")
        );
    }

    [Fact]
    public void OccupiedSingletonStillDescribesItsNativeBaseNumber()
    {
        var resolution = State().Resolve(Ob("ob", "PLC_1/ProgErr2", "ProgrammingError"));

        // Informational only: Portal accepts the duplicate; a whole-PLC compile reports multiplicity.
        var guard = Assert.Single(resolution.Guards);
        Assert.Equal(PlcGuardDefinitions.ObSingletonNumberHeld, guard.Id);
        Assert.Contains("ProgrammingError", guard.Message);
        Assert.Contains("121", guard.Message);
        Assert.Contains("PLC_1/Blocks/OB_ProgErr", guard.Message);
        Assert.Contains("compile_check", guard.Message);
        Assert.Equal("121", Planned(resolution, "number"));
    }

    [Fact]
    public void TwoSingletonsInOnePreviewUseTheNativeBaseNumber()
    {
        var results = Run(
            State(),
            Ob("first", "PLC_1/RackErr1", "RackOrStationFailure"),
            Ob("second", "PLC_1/RackErr2", "RackOrStationFailure")
        );

        Assert.Empty(results[0].Resolution.Guards);
        Assert.Equal("86", Planned(results[0].Resolution, "number"));
        var guard = Assert.Single(results[1].Resolution.Guards);
        Assert.Equal(PlcGuardDefinitions.ObSingletonNumberHeld, guard.Id);
        Assert.Contains("PLC_1/Blocks/RackErr1", guard.Message);
        Assert.Equal("86", Planned(results[1].Resolution, "number"));
    }

    [Fact]
    public void SystemGroupObDoesNotVetoSingletonCreation()
    {
        var resolution = State().Resolve(Ob("ob", "PLC_1/TimeErr", "TimeErrorInterrupt"));
        var guard = Assert.Single(resolution.Guards);
        Assert.Equal(PlcGuardDefinitions.ObSingletonNumberHeld, guard.Id);
        Assert.Contains("SysTimeErr", guard.Message);
        Assert.Contains("System blocks", guard.Message);
        Assert.Equal("80", Planned(resolution, "number"));
    }

    [Fact]
    public void TwoCyclicCreatesGetDistinctNumbers()
    {
        var results = Run(
            State(),
            Ob("a", "PLC_1/Cyc1", "CyclicInterrupt"),
            Ob("b", "PLC_1/Cyc2", "CyclicInterrupt")
        );

        Assert.Equal("30", Planned(results[0].Resolution, "number"));
        Assert.Equal("123", Planned(results[1].Resolution, "number"));
    }

    [Fact]
    public void UnitObDoesNotVetoSingletonCreation()
    {
        var resolution = State().Resolve(Ob("ob", "PLC_1/Diag", "DiagnosticErrorInterrupt"));
        var guard = Assert.Single(resolution.Guards);
        Assert.Equal(PlcGuardDefinitions.ObSingletonNumberHeld, guard.Id);
        Assert.Contains("PLC_1/Units/Unit_A/Blocks/UnitDiag", guard.Message);
        Assert.Equal("82", Planned(resolution, "number"));
    }

    [Fact]
    public void LowerCaseObTypePlansNumbersWithoutSemanticVeto()
    {
        var state = State();

        // Lower-case type is still an OB: the occupied singleton is described, never vetoed.
        Assert.Equal(
            new[] { PlcGuardDefinitions.ObSingletonNumberHeld },
            GuardIds(state.Resolve(Ob("a", "PLC_1/ProgErr2", "ProgrammingError", "ob")))
        );
        var results = Run(
            state,
            Ob("b", "PLC_1/Cycle2", blockType: "ob"),
            Ob("c", "PLC_1/Cycle3", blockType: "Ob")
        );
        Assert.Equal("123", Planned(results[0].Resolution, "number"));
        Assert.Equal("124", Planned(results[1].Resolution, "number"));
    }

    [Fact]
    public void DeletedObFreesItsNumberForLaterItems()
    {
        var results = Run(
            State(),
            Blocks("d", "delete_block", "PLC_1/OB_ProgErr"),
            Ob("c", "PLC_1/ProgErr2", "ProgrammingError")
        );

        Assert.Empty(GuardIds(results[1].Resolution));
        Assert.Equal("121", Planned(results[1].Resolution, "number"));
    }

    [Fact]
    public void FbCreateHasNoNumberChange()
    {
        var effect = State().Resolve(Blocks("fb", "create_block", "PLC_1/FB_New", "FB")).Effect!;

        Assert.DoesNotContain(effect.Changes, change => change.Field is "number" or "obEventClass");
    }

    [Fact]
    public void CreateTableThenTagDependsOnTable()
    {
        var results = Run(
            State(),
            new PlcOperationRequest
            {
                OperationId = "t1",
                Operation = "create_tag_table",
                TableName = "New",
            },
            Tag("t2", "create_tag", "Fresh", "New")
        );

        Assert.Null(results[0].DependsOn);
        Assert.Equal("t1", results[1].DependsOn);
        Assert.Empty(results[1].Resolution.Guards);
    }

    [Fact]
    public void CreateThenUpdateTagDependsOnCreate()
    {
        var update = Tag("u", "update_tag", "Fresh");
        update.DataType = "Int";
        var results = Run(State(), Tag("c", "create_tag", "Fresh"), update);

        Assert.Equal("c", results[1].DependsOn);
        Assert.Contains(results[1].Resolution.Effect!.Changes, change =>
            change is { Field: "dataType", Current: "Bool", Requested: "Int" }
        );
    }

    [Fact]
    public void RenameThenUseNewNameDependsOnRename()
    {
        var state = State();
        var use = Tag("use", "update_tag", "Go");
        use.DataType = "Int";
        Assert.Equal("target_not_found", state.Resolve(use).Error?.Category);

        var rename = Tag("r1", "update_tag", "Start");
        rename.NewName = "Go";
        var results = Run(state, rename, use);

        Assert.Equal("r1", results[1].DependsOn);
        Assert.Contains(results[0].Resolution.Effect!.Changes, change =>
            change is { Field: "name", Current: "Start", Requested: "Go" }
        );
    }

    [Fact]
    public void DeleteThenRecreateDependsOnDelete()
    {
        var results = Run(
            State(),
            Tag("d", "delete_tag", "Start"),
            Tag("c", "create_tag", "Start")
        );

        Assert.Equal("d", results[1].DependsOn);
        Assert.Empty(results[1].Resolution.Guards);
    }

    [Fact]
    public void TwoCreatesOfSameNameBothResolveWithoutGuards()
    {
        var results = Run(
            State(),
            Tag("a", "create_tag", "Twin"),
            Tag("b", "create_user_constant", "twin", "Motors", "/Line")
        );

        Assert.Empty(results[0].Resolution.Guards);
        Assert.Empty(results[1].Resolution.Guards);
    }

    [Fact]
    public void NamesPortalWouldRejectResolveWithoutCollisionGuards()
    {
        var state = State();
        var rename = Tag("r", "update_tag", "Start");
        rename.NewName = "FB_MOTOR";

        foreach (
            var item in new[]
            {
                Tag("tag-vs-block", "create_tag", "main"),
                Tag("tag-vs-system-block", "create_tag", "tcon"),
                Tag("constant-vs-tag", "create_user_constant", "start"),
                rename,
                new PlcOperationRequest
                {
                    OperationId = "table",
                    Operation = "create_tag_table",
                    TableName = "motors",
                },
                Blocks("block-vs-tag", "create_block", "PLC_1/start", "FC"),
                Blocks("block-vs-constant", "create_block", "PLC_1/Blocks/Motors/MAXSPEED", "FC"),
                Blocks("block-exists", "create_block", "PLC_1/Blocks/Main", "OB"),
                Blocks("group-vs-group", "create_block_group", "PLC_1/Blocks/motors"),
                Blocks("group-vs-block", "create_block_group", "PLC_1/Main"),
            }
        )
        {
            var resolution = state.Resolve(item);
            Assert.Null(resolution.Error);
            Assert.Empty(resolution.Guards);
        }
    }

    [Fact]
    public void CreateBlockGroupPlansPlacementInParent()
    {
        var fresh = State().Resolve(Blocks("c", "create_block_group", "PLC_1/Blocks/Motors/Fresh"));

        Assert.Empty(fresh.Guards);
        Assert.Equal("PLC_1/Blocks/Motors", fresh.Effect!.Placement);
    }

    [Fact]
    public void DeleteBlockFiresDeletesBlockWithPathTypeAndLanguage()
    {
        var resolution = State().Resolve(Blocks("d", "delete_block", "PLC_1/FB_Motor"));

        var guard = Assert.Single(resolution.Guards);
        Assert.Equal(PlcGuardDefinitions.DeletesBlock, guard.Id);
        Assert.Contains("PLC_1/Blocks/Motors/FB_Motor", guard.Message);
        Assert.Contains("FB", guard.Message);
        Assert.Contains("SCL", guard.Message);
        Assert.Equal("PLC_1/Blocks/Motors/FB_Motor", resolution.Effect!.Target.BlockPath);
        Assert.Equal(
            ("FB", "SCL"),
            (resolution.Effect.Removes!.BlockType, resolution.Effect.Removes.Language)
        );
    }

    [Fact]
    public void DeleteDefaultTableOnlyInformsAboutContents()
    {
        var resolution = State()
            .Resolve(
                new PlcOperationRequest
                {
                    OperationId = "d",
                    Operation = "delete_tag_table",
                    TableName = "Default tag table",
                }
            );

        Assert.Equal(new[] { PlcGuardDefinitions.DeletesTableContents }, GuardIds(resolution));
    }

    [Fact]
    public void UpdateOfUnreadableFlagResolvesWithoutGuard()
    {
        var unreadable = Tag("u", "update_tag", "Motor1", "Motors", "/Line");
        unreadable.ExternalWritable = true;

        Assert.Empty(State().Resolve(unreadable).Guards);
    }

    [Fact]
    public void AddressOverlapIsInfoOnly()
    {
        var item = Tag("a", "create_tag", "Fresh");
        item.LogicalAddress = "%i0.0";

        var guard = Assert.Single(State().Resolve(item).Guards);
        Assert.Equal(PlcGuardDefinitions.AddressOverlap, guard.Id);
        Assert.Equal(
            "info",
            PlcGuardDefinitions.Definitions.Single(d => d.Id == guard.Id).Severity
        );
    }

    [Fact]
    public void DeleteGroupListsDescendants()
    {
        var resolution = State().Resolve(Blocks("d", "delete_block_group", "PLC_1/Blocks/Motors"));

        var removes = resolution.Effect!.Removes!;
        Assert.Equal(
            new[] { "PLC_1/Blocks/Motors/FB_Motor", "PLC_1/Blocks/Motors/Legacy/FC_Old" },
            removes.Blocks
        );
        Assert.Equal(new[] { "PLC_1/Blocks/Motors/Legacy" }, removes.Groups);
        Assert.Contains(PlcGuardDefinitions.DeletesGroupContents, GuardIds(resolution));
        // The full list is in effect.removes; the guard message carries counts only.
        var message = resolution
            .Guards.Single(g => g.Id == PlcGuardDefinitions.DeletesGroupContents)
            .Message;
        Assert.Contains("removes 2 blocks and 1 groups", message);
        Assert.DoesNotContain("FB_Motor", message);
    }

    [Theory]
    [InlineData("PLC_1/Types/Recipes")]
    [InlineData("PLC_1/Recipes")]
    public void DeleteTypeGroupListsDescendantTypesAndGroups(string path)
    {
        var resolution = State().Resolve(Types("d", "delete_type_group", path));

        var effect = resolution.Effect!;
        Assert.Equal(
            (PlcNameRules.TypeGroup, "Recipes", "PLC_1/Types/Recipes"),
            (effect.Target.Kind, effect.Target.Name, effect.Target.TypePath)
        );
        Assert.Equal(
            new[] { "PLC_1/Types/Recipes/UDT_Recipe", "PLC_1/Types/Recipes/Old/UDT_Old" },
            effect.Removes!.Types
        );
        Assert.Equal(new[] { "PLC_1/Types/Recipes/Old" }, effect.Removes.Groups);
        Assert.Empty(effect.Removes.Blocks);
        var guard = Assert.Single(resolution.Guards);
        Assert.Equal(PlcGuardDefinitions.DeletesGroupContents, guard.Id);
        Assert.Contains("removes 2 types and 1 groups", guard.Message);
        Assert.Empty(State().Resolve(Types("e", "delete_type_group", "PLC_1/Empty")).Guards);
    }

    [Theory]
    [InlineData("PLC_1/Types/Nope")]
    [InlineData("PLC_1/Nope")]
    [InlineData("PLC_1/Types/Nope/Sub")]
    [InlineData("PLC_1/Units/Unit_A/Types/Recipes")]
    [InlineData("PLC_1/Units/Unit_B/Types/Recipes")]
    public void DeleteMissingTypeGroupIsTargetNotFound(string path) =>
        Assert.Equal(
            "target_not_found",
            State().Resolve(Types("d", "delete_type_group", path)).Error?.Category
        );

    [Fact]
    public void LaterItemsUseTypeGroupsCreatedEarlierInTheCall()
    {
        const string groupPath = "PLC_1/Types/Recipes/New";
        const string typePath = groupPath + "/UDT_New";
        var state = State();
        PlcOperationRequest CreateType(string id, string path) =>
            new()
            {
                OperationId = id,
                Operation = "create_type",
                TypePath = path,
                Content = "TYPE",
            };
        var deleteType = Types("delete-type", "delete_type", typePath);
        var results = Run(
            state,
            Types("group", "create_type_group", groupPath),
            CreateType("type", typePath),
            Types("delete", "delete_type_group", groupPath)
        );

        var created = results[0].Resolution.Effect!;
        Assert.Equal(
            (PlcNameRules.TypeGroup, groupPath, "PLC_1/Types/Recipes"),
            (created.Target.Kind, created.Target.TypePath, created.Placement)
        );
        Assert.Equal("group", results[1].DependsOn);
        Assert.Equal("group", results[2].DependsOn);
        Assert.Equal(new[] { typePath }, results[2].Resolution.Effect!.Removes!.Types);
        Assert.Equal("target_not_found", state.Resolve(deleteType).Error?.Category);

        state.Apply(Types("recreate-group", "create_type_group", groupPath));
        Assert.Equal("target_not_found", state.Resolve(deleteType).Error?.Category);

        Run(state, CreateType("recreate-type", "Station_1/Types/Recipes/New/UDT_New"));
        Assert.True(state.CreatedInCall(typePath));
        var update = Types("update", "update_type_content", "PLC_1/UDT_New");
        Assert.Equal("validation_error", state.Resolve(update).Error?.Category);
        Assert.Equal("recreate-type", Assert.Single(Run(state, deleteType)).DependsOn);
    }

    [Fact]
    public void RecreatedTypeGroupDoesNotInheritSkippedDescendants()
    {
        const string groupPath = "PLC_1/Types/Recipes";
        var state = State(
            true,
            new ProjectTreeSkippedNodeInfo
            {
                ParentPath =
                [
                    Seg(ProjectTreeNodeTypes.Device, Device),
                    Seg(ProjectTreeNodeTypes.PlcSoftware, Plc),
                    Seg(ProjectTreeNodeTypes.TypeFolder, "PLC data types"),
                    Seg(ProjectTreeNodeTypes.TypeFolder, "Recipes"),
                ],
                NodeType = ProjectTreeNodeTypes.Type,
                Reason = "access denied",
            }
        );

        var deletion = Types("drop", "delete_type_group", groupPath);
        Assert.Contains(PlcGuardDefinitions.StateUnverifiable, GuardIds(state.Resolve(deletion)));
        state.Apply(deletion);
        var unreadableType = Types("unreadable", "delete_type", "UDT_Unreadable");
        Assert.Equal("target_not_found", state.Resolve(unreadableType).Error?.Category);
        state.Apply(Types("recreate", "create_type_group", groupPath));

        var child = Types("child", "create_type_group", groupPath + "/Child");
        var resolution = state.Resolve(child);
        Assert.Null(resolution.Error);
        Assert.Empty(resolution.Guards);
        Assert.Equal("recreate", state.LastTouchedBy(resolution.Effect!.Target));
        var removedType = Types("remove", "delete_type", groupPath + "/UDT_Recipe");
        Assert.Equal("target_not_found", state.Resolve(removedType).Error?.Category);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RemovedTypeGroup_LegacyNameDistinguishesAbsenceFromIncompleteEvidence(
        bool skipTypeAtRoot
    )
    {
        var state = skipTypeAtRoot
            ? State(
                true,
                new ProjectTreeSkippedNodeInfo
                {
                    ParentPath =
                    [
                        Seg(ProjectTreeNodeTypes.Device, Device),
                        Seg(ProjectTreeNodeTypes.PlcSoftware, Plc),
                        Seg(ProjectTreeNodeTypes.TypeFolder, "PLC data types"),
                    ],
                    NodeType = ProjectTreeNodeTypes.Type,
                    Reason = "access denied",
                }
            )
            : State();
        state.Apply(Types("drop", "delete_type_group", "PLC_1/Types/Recipes"));

        var resolution = state.Resolve(Types("remove", "delete_type", "UDT_Recipe"));

        if (skipTypeAtRoot)
        {
            Assert.Null(resolution.Error);
            Assert.Contains(PlcGuardDefinitions.StateUnverifiable, GuardIds(resolution));
        }
        else
        {
            Assert.Equal("target_not_found", resolution.Error?.Category);
        }
    }

    [Fact]
    public void EscapedTypeTreePathsPreserveSegmentsAndTheVerifiedDeviceQualifier()
    {
        var inventory = Inventory();
        inventory.PlcName = "P/L";
        inventory.DeviceName = "D/1";
        var tree = Tree();
        tree.Roots[0].Name = inventory.PlcName;
        tree.Roots[0]
            .Children!.Add(
                Node(
                    ProjectTreeNodeTypes.SoftwareUnit,
                    "U/1",
                    Node(
                        ProjectTreeNodeTypes.TypeFolder,
                        "PLC data types",
                        Node(
                            ProjectTreeNodeTypes.TypeFolder,
                            "G/H",
                            Node(ProjectTreeNodeTypes.Type, "A/B"),
                            Node(
                                ProjectTreeNodeTypes.TypeFolder,
                                "G%2FH",
                                Node(ProjectTreeNodeTypes.Type, "A%2FB")
                            )
                        )
                    )
                )
            );
        var state = PlcWorkingState.Create(inventory, true, tree);
        const string group = "P%2FL/Units/U%2F1/Types/G%2FH";
        var preview = state.Resolve(Types("delete", "delete_type_group", group)).Effect!;
        Assert.Equal(group, preview.Target.TypePath);
        Assert.Equal("G/H", preview.Target.Name);
        Assert.Equal(new[] { group + "/G%252FH" }, preview.Removes!.Groups);
        Assert.Equal(new[] { group + "/A%2FB", group + "/G%252FH/A%252FB" }, preview.Removes.Types);

        state.Apply(Types("drop", "delete_type_group", "P%2FL/Types/Recipes"));
        var legacy = state.Resolve(Types("remove", "delete_type", "D%2F1/A%2fB"));
        Assert.Equal("D%2F1/Units/U%2F1/Types/G%2FH/A%2FB", legacy.Effect!.Target.TypePath);
    }

    [Fact]
    public void TypeInAFolderNamedLikeAnEscapeKeepsItsIdentityAfterAGroupDelete()
    {
        var tree = Tree();
        tree.Roots[0]
            .Children!.Single(node => node.Name == "PLC data types")
            .Children!.Add(
                Node(
                    ProjectTreeNodeTypes.TypeFolder,
                    "A%2FB",
                    Node(ProjectTreeNodeTypes.Type, "UDT_Percent")
                )
            );
        var state = PlcWorkingState.Create(Inventory(), true, tree);
        state.Apply(Types("drop", "delete_type_group", "PLC_1/Types/Recipes"));

        var resolution = state.Resolve(Types("remove", "delete_type", "UDT_Percent"));

        Assert.Null(resolution.Error);
        // The preview reads usage evidence through this path, so it must parse back to the folder.
        var address = PlcTypeAddress.Parse(resolution.Effect!.Target.TypePath!);
        Assert.Equal(new[] { "A%2FB" }, address.FolderPath);
        Assert.Equal("UDT_Percent", address.TypeName);
    }

    [Fact]
    public void TypeDeletesEarlierInTheCallLeaveLaterTypeGroupDeletes()
    {
        PlcOperationRequest Create(string id, string path) =>
            new()
            {
                OperationId = id,
                Operation = "create_type",
                TypePath = path,
                Content = "TYPE",
            };

        var results = Run(
            State(),
            Create("root-twin", "PLC_1/UDT_Twin"),
            Create("group-twin", "PLC_1/Types/Recipes/UDT_Twin"),
            // Ambiguous by name: the worker picks the type, so both stay listed.
            Types("ambiguous", "delete_type", "PLC_1/UDT_Twin"),
            Types("unique", "delete_type", "PLC_1/UDT_Old"),
            Types("exact", "delete_type", "PLC_1/Types/Recipes/UDT_Recipe"),
            Types("group", "delete_type_group", "PLC_1/Types/Recipes")
        );

        Assert.Equal(
            new[] { "PLC_1/Types/Recipes/UDT_Twin" },
            results[^1].Resolution.Effect!.Removes!.Types
        );
        Assert.Equal(
            new[] { "PLC_1/Types/Recipes/Old" },
            results[^1].Resolution.Effect!.Removes!.Groups
        );
    }

    [Fact]
    public void TypeGroupCreatesWithoutATreeStillOrderLaterTypes()
    {
        var results = Run(
            PlcWorkingState.Create(Inventory(), true, null),
            Types("group", "create_type_group", "PLC_1/Types/New"),
            new PlcOperationRequest
            {
                OperationId = "type",
                Operation = "create_type",
                TypePath = "PLC_1/Types/New/UDT_New",
                Content = "TYPE",
            }
        );

        Assert.Equal("group", results[1].DependsOn);
    }

    [Theory]
    [InlineData("delete_type_group", true)]
    [InlineData("create_type_group", false)]
    [InlineData("delete_type", false)]
    public void OnlyTypeGroupDeletesNeedTheTree(string operation, bool expected) =>
        Assert.Equal(
            expected,
            PlcWorkingState.NeedsTree(Types("t", operation, "PLC_1/Types/Recipes"))
        );

    [Fact]
    public void MalformedTypePathHasNoEarlierTouch()
    {
        var state = State();
        state.Apply(Types("group", "create_type_group", "PLC_1/Types/New"));

        Assert.Null(
            state.LastTouchedBy(
                new PlcTargetIdentity("Type", Plc, Device, null, null, "", null, "")
            )
        );
    }

    [Fact]
    public void SkippedTypeTreeNodesFireUnverifiable()
    {
        ProjectTreeSkippedNodeInfo Skipped(params string[] folders) =>
            new()
            {
                ParentPath = new[]
                {
                    Seg(ProjectTreeNodeTypes.Device, Device),
                    Seg(ProjectTreeNodeTypes.PlcSoftware, Plc),
                    Seg(ProjectTreeNodeTypes.TypeFolder, "PLC data types"),
                }
                    .Concat(folders.Select(f => Seg(ProjectTreeNodeTypes.TypeFolder, f)))
                    .ToList(),
                NodeType = ProjectTreeNodeTypes.TypeFolder,
                Reason = "access denied",
            };
        var state = State(true, Skipped(), Skipped("Recipes"));

        // Recipes holds a skipped node; Hidden may be the skipped node under the root.
        foreach (var path in new[] { "PLC_1/Types/Recipes", "PLC_1/Types/Hidden" })
        {
            var resolution = state.Resolve(Types("d", "delete_type_group", path));
            Assert.Null(resolution.Error);
            Assert.Contains(PlcGuardDefinitions.StateUnverifiable, GuardIds(resolution));
            Assert.Equal(path, resolution.Effect!.Target.TypePath);
        }
    }

    [Fact]
    public void DeleteTableCountsMembers()
    {
        var resolution = State()
            .Resolve(
                new PlcOperationRequest
                {
                    OperationId = "d",
                    Operation = "delete_tag_table",
                    TableName = "Motors",
                    FolderPath = "/Line",
                }
            );

        Assert.Equal(
            (1, 1),
            (resolution.Effect!.Removes!.TagCount, resolution.Effect.Removes.UserConstantCount)
        );
        var guard = Assert.Single(resolution.Guards);
        Assert.Equal(PlcGuardDefinitions.DeletesTableContents, guard.Id);
    }

    [Fact]
    public void IncompleteInventoryFiresUnverifiable()
    {
        var resolution = State(complete: false).Resolve(Tag("a", "delete_tag", "Start"));

        Assert.Null(resolution.Error);
        Assert.Contains(PlcGuardDefinitions.StateUnverifiable, GuardIds(resolution));
    }

    [Fact]
    public void SkippedNodeUnderTargetFiresUnverifiable()
    {
        var skipped = new ProjectTreeSkippedNodeInfo
        {
            ParentPath = new()
            {
                Seg(ProjectTreeNodeTypes.Device, Device),
                Seg(ProjectTreeNodeTypes.PlcSoftware, Plc),
                Seg(ProjectTreeNodeTypes.BlockFolder, "Program blocks"),
                Seg(ProjectTreeNodeTypes.BlockFolder, "Motors"),
            },
            NodeType = ProjectTreeNodeTypes.Block,
            Reason = "access denied",
        };
        var state = State(true, skipped);

        var resolution = state.Resolve(Blocks("d", "delete_block_group", "PLC_1/Blocks/Motors"));

        Assert.Null(resolution.Error);
        Assert.Contains(PlcGuardDefinitions.StateUnverifiable, GuardIds(resolution));
        Assert.DoesNotContain(
            PlcGuardDefinitions.StateUnverifiable,
            GuardIds(state.Resolve(Blocks("g", "create_block_group", "PLC_1/Blocks/Other")))
        );
    }

    [Fact]
    public void IncompleteInventoryMissingTableIsGuardNotError()
    {
        var state = State(complete: false);
        var item = Tag("c", "create_tag", "Fresh", "Hidden", "/Line");

        var resolution = state.Resolve(item);

        Assert.Null(resolution.Error);
        Assert.Contains(PlcGuardDefinitions.StateUnverifiable, GuardIds(resolution));
        Assert.Equal(
            ("Tag", "/Line", "Hidden", "Fresh"),
            (
                resolution.Effect!.Target.Kind,
                resolution.Effect.Target.FolderPath,
                resolution.Effect.Target.TableName,
                resolution.Effect.Target.Name
            )
        );
        state.Apply(item);
        Assert.Null(
            state
                .Resolve(
                    new PlcOperationRequest
                    {
                        OperationId = "t",
                        Operation = "delete_tag_table",
                        TableName = "Gone",
                    }
                )
                .Error
        );
    }

    [Fact]
    public void SkippedGroupAboveMissingBlockIsGuardNotError()
    {
        var skipped = new ProjectTreeSkippedNodeInfo
        {
            ParentPath = new()
            {
                Seg(ProjectTreeNodeTypes.Device, Device),
                Seg(ProjectTreeNodeTypes.PlcSoftware, Plc),
                Seg(ProjectTreeNodeTypes.BlockFolder, "Program blocks"),
            },
            NodeType = ProjectTreeNodeTypes.BlockFolder,
            Reason = "access denied",
        };
        var state = State(true, skipped);

        foreach (
            var item in new[]
            {
                Blocks("hidden-group", "delete_block", "PLC_1/Blocks/Hidden/X"),
                Blocks("hidden-block", "delete_block", "PLC_1/Blocks/Motors/Nope"),
                Blocks("unique", "delete_block", "PLC_1/Nope"),
                Blocks("group", "delete_block_group", "PLC_1/Blocks/Hidden"),
            }
        )
        {
            var resolution = state.Resolve(item);
            Assert.Null(resolution.Error);
            Assert.Contains(PlcGuardDefinitions.StateUnverifiable, GuardIds(resolution));
            Assert.Equal(item.BlockPath, resolution.Effect!.Target.BlockPath);
            state.Apply(item);
        }
    }

    [Fact]
    public void CompleteEvidenceMissingTargetIsTargetNotFound()
    {
        var state = State();

        Assert.Equal(
            "target_not_found",
            state.Resolve(Tag("t", "delete_tag", "Nope")).Error?.Category
        );
        Assert.Equal(
            "target_not_found",
            state.Resolve(Tag("c", "create_tag", "Fresh", "Hidden")).Error?.Category
        );
        Assert.Equal(
            "target_not_found",
            state.Resolve(Blocks("b", "delete_block", "PLC_1/Blocks/Hidden/X")).Error?.Category
        );
        Assert.Equal(
            "target_not_found",
            state.Resolve(Blocks("u", "delete_block", "PLC_1/Nope")).Error?.Category
        );
    }

    [Fact]
    public void TreelessStatePlansCreatesAndContentFromTheRequestedPath()
    {
        var state = PlcWorkingState.Create(Inventory(), true, tree: null);
        var update = Blocks("u", "update_block_logic", "PLC_1/Blocks/Motors/FB_Motor");

        var results = Run(
            state,
            Blocks("fc", "create_block", "PLC_1/Units/Unit_A/Blocks/Sub/FC_New", "FC"),
            Blocks("group", "create_block_group", "PLC_1/Blocks/Motors/New"),
            Blocks("in-group", "create_block", "PLC_1/Blocks/Motors/New/FC_In", "FC"),
            update
        );

        Assert.Equal(
            ("PLC_1/Units/Unit_A/Blocks/Sub/FC_New", "PLC_1/Units/Unit_A/Blocks/Sub"),
            (
                results[0].Resolution.Effect!.Target.BlockPath,
                results[0].Resolution.Effect!.Placement
            )
        );
        Assert.Equal("PLC_1/Blocks/Motors", results[1].Resolution.Effect!.Placement);
        Assert.Equal("group", results[2].DependsOn);
        Assert.Equal(
            "PLC_1/Blocks/Motors/FB_Motor",
            results[3].Resolution.Effect!.Target.BlockPath
        );
        Assert.Throws<InvalidOperationException>(() =>
            state.Resolve(Blocks("d", "delete_block", "PLC_1/Main"))
        );
    }

    [Fact]
    public void CommentOnlyPreviewDoesNotDependOnTheOldConstantValue()
    {
        var update = Tag("u", "update_user_constant", "Unreadable", "Motors", "/Line");
        update.Comment = [new("en-US", "Speed limit")];
        var resolution = State().Resolve(update);
        Assert.DoesNotContain(PlcGuardDefinitions.StateUnverifiable, GuardIds(resolution));
        Assert.Equal("comment[en-US]", Assert.Single(resolution.Effect!.Changes).Field);
    }

    [Fact]
    public void NullConstantValueFiresUnverifiable()
    {
        var update = Tag("u", "update_user_constant", "Unreadable", "Motors", "/Line");
        update.Value = "5";

        var resolution = State().Resolve(update);

        Assert.Contains(PlcGuardDefinitions.StateUnverifiable, GuardIds(resolution));
        // A delete needs no value: only the update's effect reports the value it replaces.
        Assert.DoesNotContain(
            PlcGuardDefinitions.StateUnverifiable,
            GuardIds(
                State().Resolve(Tag("d", "delete_user_constant", "Unreadable", "Motors", "/Line"))
            )
        );
    }

    [Fact]
    public void EffectShowsCurrentToRequested()
    {
        var update = Tag("u", "update_tag", "Start");
        update.DataType = "Int";
        update.LogicalAddress = "%I1.0";

        var effect = State().Resolve(update).Effect!;

        Assert.Equal("update_tag", effect.Operation);
        Assert.Equal(
            ("Tag", "PLC_1", "Station_1", "/", "Default tag table", "Start"),
            (
                effect.Target.Kind,
                effect.Target.PlcName,
                effect.Target.DeviceName,
                effect.Target.FolderPath,
                effect.Target.TableName,
                effect.Target.Name
            )
        );
        Assert.Equal(
            new[]
            {
                new PlcFieldChange("dataType", "Bool", "Int"),
                new PlcFieldChange("logicalAddress", "%I0.0", "%I1.0"),
            },
            effect.Changes
        );
        Assert.Null(effect.DependsOn);
    }
}
