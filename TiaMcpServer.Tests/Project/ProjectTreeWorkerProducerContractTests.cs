using System.Text.Json;
using Siemens.Engineering.HW;
using Siemens.Engineering.HW.Features;
using Siemens.Engineering.SW;
using Siemens.Engineering.SW.Blocks;
using Siemens.Engineering.SW.Tags;
using Siemens.Engineering.SW.Types;
using Siemens.Engineering.SW.Units;
using TiaMcpServer.Contracts.Network;
using TiaMcpServer.Contracts.Project;
using TiaMcpServer.OpennessWorker.Openness.Project;
using TiaMcpServer.ProjectTree;
using TiaMcpServer.Tests.TestSupport;
using TiaMcpServer.Worker;
using Xunit;

namespace TiaMcpServer.Tests.Project;

public class ProjectTreeWorkerProducerContractTests
{
    [Theory]
    [InlineData(null, false)]
    [InlineData(2, false)]
    [InlineData(1, false)]
    [InlineData(null, true)]
    [InlineData(1, true)]
    public void DefaultAndShallowSnapshots_RealWorkerSerializationPassesStrictDecoder(
        int? depth,
        bool selected
    )
    {
        var selector = selected ? Selector(("Device", "plc_1")) : null;
        var snapshot = new ProjectTreeSnapshotWalker().WalkSnapshot(
            ProjectWithLeaves(includeLeaves: false),
            selector,
            depth
        );

        var observation = Decode(snapshot, selector, depth);

        Assert.Equal("PLC_1", Assert.Single(observation.Roots).Name);
        if (depth == 1)
            Assert.Equal("1", observation.Roots[0].Details!["ChildrenOmitted"]);
        else
            Assert.Null(observation.Roots[0].Details);
        Assert.Equal(depth, observation.Depth);
        if (selected)
            Assert.Equal("PLC_1", Assert.Single(observation.CanonicalStartSelector!).Name);
        else
            Assert.Null(observation.CanonicalStartSelector);
    }

    [Theory]
    [InlineData("BlockFolder", "Program blocks", "FB", "Motor", false)]
    [InlineData("TagTableFolder", "PLC tags", "TagTable", "Signals", false)]
    [InlineData("TypeFolder", "PLC data types", "Type", "State", false)]
    [InlineData("BlockFolder", "Program blocks", "FB", "Motor", true)]
    [InlineData("TagTableFolder", "PLC tags", "TagTable", "Signals", true)]
    [InlineData("TypeFolder", "PLC data types", "Type", "State", true)]
    public void FullAndLeafSelectedSnapshots_AllLeafFamiliesPassStrictDecoder(
        string folderType,
        string folderName,
        string leafType,
        string leafName,
        bool selected
    )
    {
        var selector = selected
            ? Selector(
                ("Device", "PLC_1"),
                ("PlcSoftware", "PLC"),
                (folderType, folderName),
                (leafType, leafName)
            )
            : null;
        var snapshot = new ProjectTreeSnapshotWalker().WalkSnapshot(
            ProjectWithLeaves(),
            selector,
            depth: null
        );

        // Check the producer first so a missing children array is diagnosed independently
        // of the separate null-member serialization defect.
        var leaf = Descendants(snapshot.Roots).Single(node => node.NodeType == leafType);
        Assert.NotNull(leaf.Children);
        Assert.Empty(leaf.Children);
        var observation = Decode(snapshot, selector, depth: null);
        var decodedLeaf = Descendants(observation.Roots).Single(node => node.NodeType == leafType);
        Assert.Equal(leafName, decodedLeaf.Name);
        Assert.Empty(decodedLeaf.Children!);
        if (selected)
            Assert.Equal(leafName, Assert.Single(observation.Roots).Name);
    }

    [Fact]
    public void BlockHeaders_PopulatedValuesCrossStrictBoundaryWithoutChangingIdentity()
    {
        var project = ProjectWithLeaves(
            userBlock: new FB
            {
                Name = "Motor",
                Number = 1,
                HeaderAuthor = " \tExample Controls Ltd. ",
                HeaderVersion = new Version(2, 3),
                HeaderFamily = "Motion",
                HeaderName = "Reusable motor control",
            },
            systemBlock: new FC
            {
                Name = "SystemCycle",
                Number = 2,
                HeaderAuthor = "Siemens",
                HeaderVersion = new Version(1, 0),
                HeaderFamily = "System",
                HeaderName = "System cycle header",
            }
        );
        var snapshot = new ProjectTreeSnapshotWalker().WalkSnapshot(
            project,
            startSelector: null,
            depth: null
        );

        var observation = Decode(snapshot, selector: null, depth: null);
        var userBlock = Descendants(observation.Roots).Single(node => node.Name == "Motor");
        var systemBlock = Descendants(observation.Roots).Single(node => node.Name == "SystemCycle");

        Assert.Equal("Motor", userBlock.Name);
        Assert.Equal(
            new[]
            {
                "Number",
                "ProgrammingLanguage",
                "HeaderAuthor",
                "HeaderVersion",
                "HeaderFamily",
                "HeaderName",
            },
            userBlock.Details!.Keys
        );
        Assert.Equal(" \tExample Controls Ltd. ", userBlock.Details["HeaderAuthor"]);
        Assert.Equal("2.3", userBlock.Details["HeaderVersion"]);
        Assert.Equal("Motion", userBlock.Details["HeaderFamily"]);
        Assert.Equal("Reusable motor control", userBlock.Details["HeaderName"]);
        Assert.False(userBlock.Details.ContainsKey("IsSystemBlock"));

        Assert.Equal("SystemCycle", systemBlock.Name);
        Assert.Equal(ProjectTreeNodeTypes.Fc, systemBlock.NodeType);
        Assert.Equal("Siemens", systemBlock.Details!["HeaderAuthor"]);
        Assert.Equal("1.0", systemBlock.Details["HeaderVersion"]);
        Assert.Equal("System", systemBlock.Details["HeaderFamily"]);
        Assert.Equal("System cycle header", systemBlock.Details["HeaderName"]);
        Assert.Equal("true", systemBlock.Details["IsSystemBlock"]);
    }

    [Fact]
    public void BlockHeaders_SoftwareUnitBlockRetainsContextAcrossStrictBoundary()
    {
        var unit = new PlcUnit { Name = "MotionUnit" };
        unit.BlockGroup.Name = "Program blocks";
        unit.TagTableGroup.Name = "PLC tags";
        unit.TypeGroup.Name = "PLC data types";
        unit.BlockGroup.Blocks.Items.Add(
            new FB
            {
                Name = "UnitMotor",
                Number = 3,
                HeaderAuthor = "Example Controls Ltd.",
                HeaderVersion = new Version(4, 5),
                HeaderFamily = "Motion",
                HeaderName = "Unit motor header",
            }
        );
        var snapshot = new ProjectTreeSnapshotWalker().WalkSnapshot(
            ProjectWithLeaves(softwareUnit: unit),
            startSelector: null,
            depth: null
        );

        var observation = Decode(snapshot, selector: null, depth: null);
        var decodedUnit = Descendants(observation.Roots).Single(node => node.Name == "MotionUnit");
        Assert.Equal(ProjectTreeNodeTypes.SoftwareUnit, decodedUnit.NodeType);
        var block = Descendants(decodedUnit.Children!).Single(node => node.Name == "UnitMotor");

        Assert.Equal(ProjectTreeNodeTypes.Fb, block.NodeType);
        Assert.Equal(
            new[]
            {
                "Number",
                "ProgrammingLanguage",
                "HeaderAuthor",
                "HeaderVersion",
                "HeaderFamily",
                "HeaderName",
                "SoftwareUnit",
            },
            block.Details!.Keys
        );
        Assert.Equal("3", block.Details["Number"]);
        Assert.Equal("SCL", block.Details["ProgrammingLanguage"]);
        Assert.Equal("Example Controls Ltd.", block.Details["HeaderAuthor"]);
        Assert.Equal("4.5", block.Details["HeaderVersion"]);
        Assert.Equal("Motion", block.Details["HeaderFamily"]);
        Assert.Equal("Unit motor header", block.Details["HeaderName"]);
        Assert.Equal("MotionUnit", block.Details["SoftwareUnit"]);
        Assert.False(block.Details.ContainsKey("IsSystemBlock"));
    }

    [Fact]
    public void BlockHeaders_NullEmptyAndWhitespaceValuesAreOmitted()
    {
        var project = ProjectWithLeaves(
            userBlock: new FB
            {
                Name = "Motor",
                Number = 1,
                HeaderAuthor = null,
                HeaderVersion = null,
                HeaderFamily = string.Empty,
                HeaderName = " \t ",
            }
        );
        var snapshot = new ProjectTreeSnapshotWalker().WalkSnapshot(
            project,
            startSelector: null,
            depth: null
        );

        var observation = Decode(snapshot, selector: null, depth: null);
        var block = Descendants(observation.Roots).Single(node => node.Name == "Motor");

        Assert.Equal("1", block.Details!["Number"]);
        Assert.Equal("SCL", block.Details["ProgrammingLanguage"]);
        Assert.DoesNotContain("HeaderAuthor", block.Details.Keys);
        Assert.DoesNotContain("HeaderVersion", block.Details.Keys);
        Assert.DoesNotContain("HeaderFamily", block.Details.Keys);
        Assert.DoesNotContain("HeaderName", block.Details.Keys);
    }

    [Fact]
    public void ChangeDetails_AreNotReadUnlessRequested()
    {
        // Getters that would throw a non-Openness exception prove the default walk never reads them.
        var unexpected = new InvalidOperationException("change state read without opt-in");
        var project = ProjectWithLeaves(
            userBlock: new FB
            {
                Name = "Motor",
                Number = 1,
                ModifiedDateFailure = unexpected,
                IsConsistentFailure = unexpected,
                IsKnowHowProtectedFailure = unexpected,
            },
            type: new PlcType
            {
                Name = "State",
                ModifiedDateFailure = unexpected,
                InterfaceModifiedDateFailure = unexpected,
                IsConsistentFailure = unexpected,
                IsKnowHowProtectedFailure = unexpected,
            }
        );
        var snapshot = new ProjectTreeSnapshotWalker().WalkSnapshot(
            project,
            startSelector: null,
            depth: null
        );

        var observation = Decode(snapshot, selector: null, depth: null);
        var block = Descendants(observation.Roots).Single(node => node.Name == "Motor");
        var type = Descendants(observation.Roots).Single(node => node.Name == "State");
        Assert.Equal(new[] { "Number", "ProgrammingLanguage" }, block.Details!.Keys);
        Assert.Null(type.Details);
    }

    [Fact]
    public void ChangeDetails_BlockAndTypeValuesCrossStrictBoundary()
    {
        var project = ProjectWithLeaves(
            userBlock: new FB
            {
                Name = "Motor",
                Number = 1,
                ModifiedDate = new DateTime(2026, 12, 17, 8, 15, 30, DateTimeKind.Utc).AddTicks(
                    1234567
                ),
                IsConsistent = false,
                IsKnowHowProtected = true,
            },
            type: new PlcType
            {
                Name = "State",
                ModifiedDate = new DateTime(2026, 12, 16, 9, 0, 0, DateTimeKind.Utc),
                InterfaceModifiedDate = new DateTime(2026, 12, 15, 10, 30, 0, DateTimeKind.Utc),
                IsConsistent = true,
                IsKnowHowProtected = false,
            }
        );
        var snapshot = new ProjectTreeSnapshotWalker().WalkSnapshot(
            project,
            startSelector: null,
            depth: null,
            includeChangeState: true
        );

        var observation = Decode(snapshot, selector: null, depth: null);
        var block = Descendants(observation.Roots).Single(node => node.Name == "Motor");
        var type = Descendants(observation.Roots).Single(node => node.Name == "State");

        Assert.Equal("2026-12-17T08:15:30.1234567Z", block.Details!["ModifiedDate"]);
        Assert.Equal("false", block.Details["IsConsistent"]);
        Assert.Equal("true", block.Details["IsKnowHowProtected"]);
        Assert.Equal(ProjectTreeNodeTypes.Type, type.NodeType);
        Assert.Equal(
            new[] { "ModifiedDate", "InterfaceModifiedDate", "IsConsistent", "IsKnowHowProtected" },
            type.Details!.Keys
        );
        Assert.Equal("2026-12-16T09:00:00.0000000Z", type.Details["ModifiedDate"]);
        Assert.Equal("2026-12-15T10:30:00.0000000Z", type.Details["InterfaceModifiedDate"]);
        Assert.Equal("true", type.Details["IsConsistent"]);
        Assert.Equal("false", type.Details["IsKnowHowProtected"]);
    }

    [Fact]
    public void ChangeDetails_UnspecifiedKindIsEmittedWithoutZoneOrShift()
    {
        var project = ProjectWithLeaves(
            userBlock: new FB
            {
                Name = "Motor",
                Number = 1,
                ModifiedDate = new DateTime(2026, 12, 17, 8, 15, 30, DateTimeKind.Unspecified),
            }
        );
        var snapshot = new ProjectTreeSnapshotWalker().WalkSnapshot(
            project,
            startSelector: null,
            depth: null,
            includeChangeState: true
        );

        var block = Descendants(snapshot.Roots).Single(node => node.Name == "Motor");

        Assert.Equal("2026-12-17T08:15:30.0000000", block.Details!["ModifiedDate"]);
    }

    [Fact]
    public void ChangeDetails_LocalKindIsConvertedToUtc()
    {
        // The expected text is derived from the same instant so the test holds in any time zone.
        var local = new DateTime(2026, 7, 1, 12, 0, 0, DateTimeKind.Local);
        var project = ProjectWithLeaves(
            userBlock: new FB
            {
                Name = "Motor",
                Number = 1,
                ModifiedDate = local,
            }
        );
        var snapshot = new ProjectTreeSnapshotWalker().WalkSnapshot(
            project,
            startSelector: null,
            depth: null,
            includeChangeState: true
        );

        var block = Descendants(snapshot.Roots).Single(node => node.Name == "Motor");

        Assert.Equal(
            local
                .ToUniversalTime()
                .ToString("o", System.Globalization.CultureInfo.InvariantCulture),
            block.Details!["ModifiedDate"]
        );
        Assert.EndsWith("Z", block.Details["ModifiedDate"], StringComparison.Ordinal);
    }

    [Fact]
    public void ChangeDetails_UnreadableValueOmitsOnlyThatKeyWithoutSkippingTheNode()
    {
        var project = ProjectWithLeaves(
            userBlock: new FB
            {
                Name = "Motor",
                Number = 1,
                ModifiedDateFailure = new Siemens.Engineering.EngineeringException(
                    "modified date hidden"
                ),
            },
            type: new PlcType
            {
                Name = "State",
                InterfaceModifiedDateFailure =
                    new Siemens.Engineering.EngineeringNotSupportedException("not supported"),
                IsKnowHowProtectedFailure = new Siemens.Engineering.EngineeringException(
                    "protection hidden"
                ),
            }
        );
        var snapshot = new ProjectTreeSnapshotWalker().WalkSnapshot(
            project,
            startSelector: null,
            depth: null,
            includeChangeState: true
        );

        // A missing change value must not mark the PLC state unverifiable for write planning.
        Assert.Empty(snapshot.Skipped);
        var observation = Decode(snapshot, selector: null, depth: null);
        var block = Descendants(observation.Roots).Single(node => node.Name == "Motor");
        var type = Descendants(observation.Roots).Single(node => node.Name == "State");
        Assert.DoesNotContain("ModifiedDate", block.Details!.Keys);
        Assert.Equal("true", block.Details["IsConsistent"]);
        Assert.Equal("false", block.Details["IsKnowHowProtected"]);
        Assert.Equal(new[] { "ModifiedDate", "IsConsistent" }, type.Details!.Keys);
    }

    [Fact]
    public void ChangeDetails_SystemBlockKeepsMembershipMarkerAfterChangeState()
    {
        var project = ProjectWithLeaves(systemBlock: new FC { Name = "SystemCycle", Number = 2 });
        var snapshot = new ProjectTreeSnapshotWalker().WalkSnapshot(
            project,
            startSelector: null,
            depth: null,
            includeChangeState: true
        );

        var observation = Decode(snapshot, selector: null, depth: null);
        var block = Descendants(observation.Roots).Single(node => node.Name == "SystemCycle");

        Assert.Equal(
            new[]
            {
                "Number",
                "ProgrammingLanguage",
                "ModifiedDate",
                "IsConsistent",
                "IsKnowHowProtected",
                "IsSystemBlock",
            },
            block.Details!.Keys
        );
    }

    [Fact]
    public void ChangeDetails_TypeWithUnreadableNameIsStillSkipped()
    {
        var project = ProjectWithLeaves(
            type: new PlcType
            {
                Name = "Hidden",
                NameFailure = new Siemens.Engineering.EngineeringException("type hidden"),
            }
        );
        var snapshot = new ProjectTreeSnapshotWalker().WalkSnapshot(
            project,
            startSelector: null,
            depth: null,
            includeChangeState: true
        );

        var skipped = Assert.Single(snapshot.Skipped);
        Assert.Equal(ProjectTreeNodeTypes.Type, skipped.NodeType);
        Assert.Equal("type hidden", skipped.Reason);
        Assert.DoesNotContain(Descendants(snapshot.Roots), node =>
            node.NodeType == ProjectTreeNodeTypes.Type
        );
    }

    [Fact]
    public void ChangeDetails_NonEngineeringFailureIsNotSwallowed()
    {
        var project = ProjectWithLeaves(
            userBlock: new FB
            {
                Name = "Motor",
                Number = 1,
                IsConsistentFailure = new InvalidOperationException("unexpected"),
            }
        );

        Assert.Throws<InvalidOperationException>(() =>
            new ProjectTreeSnapshotWalker().WalkSnapshot(
                project,
                startSelector: null,
                depth: null,
                includeChangeState: true
            )
        );
    }

    [Fact]
    public void PayloadContracts_WriteNullMembers()
    {
        Assert.Equal(
            """{"name":"unchanged","optional":null}""",
            WorkerSerializationHarness
                .Serialize(new { Name = "unchanged", Optional = (string?)null })
                .Payload
        );

        Assert.Equal(
            """{"success":true,"operation":"save_project","projectPath":null,"project":null}""",
            WorkerSerializationHarness
                .Serialize(new ProjectLifecycleResultInfo { Operation = "save_project" })
                .Payload
        );

        Assert.Equal(
            """[{"typeName":"CPU","articleNumber":null,"version":null,"typeIdentifier":"OrderNumber:X","typeIdentifierNormalized":null,"catalogPath":null,"description":null}]""",
            WorkerSerializationHarness
                .Serialize(
                    new List<CatalogEntryInfo>
                    {
                        new() { TypeName = "CPU", TypeIdentifier = "OrderNumber:X" },
                    }
                )
                .Payload
        );
    }

    [Fact]
    public void NetworkObjectList_StillPreservesRequiredNullCursor()
    {
        var response = WorkerSerializationHarness.Serialize(new NetworkObjectListInfo());
        using var json = JsonDocument.Parse(response.Payload!);
        Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("nextCursor").ValueKind);
    }

    [Fact]
    public void Walker_ReportsSkippedBlocksGroupsAndTables()
    {
        var project = ProjectWithLeaves(includeLeaves: false);
        var plc = PlcOf(project);
        plc.BlockGroup.Blocks.Items.Add(
            new FB
            {
                Name = "Bad",
                NameFailure = new Siemens.Engineering.EngineeringException("block hidden"),
            }
        );
        plc.BlockGroup.Groups.Items.Add(
            new PlcBlockUserGroup
            {
                Name = "BadGroup",
                NameFailure = new Siemens.Engineering.EngineeringException("group hidden"),
            }
        );
        plc.TagTableGroup.TagTables.Items.Add(
            new PlcTagTable
            {
                Name = "BadTable",
                NameFailure = new Siemens.Engineering.EngineeringException("table hidden"),
            }
        );
        plc.BlockGroup.Blocks.Items.Add(new FB { Name = "Good", Number = 1 });

        var snapshot = new ProjectTreeSnapshotWalker().WalkSnapshot(
            project,
            startSelector: null,
            depth: null
        );

        Assert.Equal(3, snapshot.Skipped.Count);
        var block = Assert.Single(snapshot.Skipped, s => s.NodeType == ProjectTreeNodeTypes.Block);
        Assert.Equal("block hidden", block.Reason);
        Assert.Equal(
            new[] { "Device:PLC_1", "PlcSoftware:PLC", "BlockFolder:Program blocks" },
            block.ParentPath.Select(p => p.NodeType + ":" + p.Name).ToArray()
        );
        var group = Assert.Single(snapshot.Skipped, s =>
            s.NodeType == ProjectTreeNodeTypes.BlockFolder
        );
        Assert.Equal(
            "BlockFolder:Program blocks",
            group.ParentPath[^1].NodeType + ":" + group.ParentPath[^1].Name
        );
        var table = Assert.Single(snapshot.Skipped, s =>
            s.NodeType == ProjectTreeNodeTypes.TagTable
        );
        Assert.Equal(
            "TagTableFolder:PLC tags",
            table.ParentPath[^1].NodeType + ":" + table.ParentPath[^1].Name
        );
        Assert.Contains(Descendants(snapshot.Roots), n => n.Name == "Good");
        Assert.DoesNotContain(Descendants(snapshot.Roots), n =>
            n.Name == "Bad" || n.Name == "BadTable"
        );

        // The strict host decoder carries the same evidence.
        var observation = Decode(snapshot, selector: null, depth: null);
        Assert.Equal(3, observation.Skipped.Count);
    }

    [Fact]
    public void Walker_ReportsNothingSkippedForAReadableProject()
    {
        var snapshot = new ProjectTreeSnapshotWalker().WalkSnapshot(
            ProjectWithLeaves(),
            startSelector: null,
            depth: null
        );
        Assert.Empty(snapshot.Skipped);
        Assert.Empty(Decode(snapshot, selector: null, depth: null).Skipped);
    }

    private static PlcSoftware PlcOf(Siemens.Engineering.Project project) =>
        (PlcSoftware)
            (
                (SoftwareContainer)(object)project.Devices.Items[0].DeviceItems.Items[0].Container!
            ).Software!;

    private static ProjectTreeObservation Decode(
        ProjectTreeSelectionResult snapshot,
        IReadOnlyList<ProjectTreeSelectorSegment>? selector,
        int? depth
    )
    {
        var response = WorkerSerializationHarness.Serialize(
            new ProjectTreeBrowseResultInfo
            {
                StartSelector = snapshot.CanonicalStartSelector?.ToList(),
                Depth = depth,
                Roots = snapshot.Roots.ToList(),
                Skipped = snapshot.Skipped.ToList(),
            }
        );
        Assert.True(response.Success);
        var worker = WorkerCallResult.Ok(response.Payload!) with
        {
            ResolvedProjectPath = @"C:\Projects\Plant.ap21",
        };
        return ProjectTreeWorkerPayloadContract.Decode(worker, selector, depth);
    }

    private static Siemens.Engineering.Project ProjectWithLeaves(
        bool includeLeaves = true,
        PlcBlock? userBlock = null,
        PlcBlock? systemBlock = null,
        PlcUnit? softwareUnit = null,
        PlcType? type = null
    )
    {
        var project = new Siemens.Engineering.Project();
        var device = new Device { Name = "PLC_1" };
        var plc = new PlcSoftware { Name = "PLC" };
        plc.BlockGroup.Name = "Program blocks";
        plc.TagTableGroup.Name = "PLC tags";
        plc.TypeGroup.Name = "PLC data types";
        if (includeLeaves)
        {
            plc.BlockGroup.Blocks.Items.Add(userBlock ?? new FB { Name = "Motor", Number = 1 });
            plc.TagTableGroup.TagTables.Items.Add(new PlcTagTable { Name = "Signals" });
            plc.TypeGroup.Types.Items.Add(type ?? new PlcType { Name = "State" });
        }

        if (systemBlock is not null)
        {
            var systemGroup = new PlcSystemBlockGroup { Name = "System blocks" };
            systemGroup.Blocks.Items.Add(systemBlock);
            plc.BlockGroup.SystemBlockGroups.Items.Add(systemGroup);
        }
        if (softwareUnit is not null)
        {
            plc.UnitProvider = new PlcUnitProvider();
            plc.UnitProvider.UnitGroup.Units.Items.Add(softwareUnit);
        }
        device.DeviceItems.Items.Add(
            new DeviceItem { Container = new SoftwareContainer { Software = plc } }
        );
        project.Devices.Items.Add(device);
        return project;
    }

    private static List<ProjectTreeSelectorSegment> Selector(
        params (string Type, string Name)[] segments
    ) =>
        segments
            .Select(segment => new ProjectTreeSelectorSegment
            {
                NodeType = segment.Type,
                Name = segment.Name,
            })
            .ToList();

    private static IEnumerable<ProjectTreeNode> Descendants(IEnumerable<ProjectTreeNode> roots)
    {
        foreach (var node in roots)
        {
            yield return node;
            foreach (var child in Descendants(node.Children ?? Enumerable.Empty<ProjectTreeNode>()))
                yield return child;
        }
    }
}
