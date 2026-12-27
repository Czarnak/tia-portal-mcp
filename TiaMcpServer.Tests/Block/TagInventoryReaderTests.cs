using System.Text.Json;
using Siemens.Engineering;
using Siemens.Engineering.HW;
using Siemens.Engineering.HW.Features;
using Siemens.Engineering.SW;
using Siemens.Engineering.SW.Tags;
using TiaMcpServer.Contracts.Json;
using TiaMcpServer.Contracts.Plc;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OpennessWorker.Openness.Plc;
using TiaMcpServer.OpennessWorker.Worker;
using Xunit;
using SiemensProject = Siemens.Engineering.Project;

namespace TiaMcpServer.Tests.Block;

public class TagInventoryReaderTests
{
    [Fact]
    public void OmittedPlcNameReadsEveryPlc()
    {
        var project = new SiemensProject();
        var rootPlc = AddPlc(project.Devices, "RootDevice", "RootPlc");
        var group = new DeviceUserGroup { Name = "Line 1" };
        var groupedPlc = AddPlc(group.Devices, "GroupedDevice", "GroupedPlc");
        project.DeviceGroups.Items.Add(group);
        AddTable(rootPlc, "RootTable");
        AddTable(groupedPlc, "GroupedTable");

        var inventory = TagTableReader.ReadInventory(project, null);

        Assert.True(inventory.IsComplete);
        Assert.Empty(inventory.Messages);
        Assert.Equal(new[] { "RootPlc", "GroupedPlc" }, inventory.Plcs.Select(p => p.PlcName));
        Assert.Equal(
            new[] { "RootDevice", "GroupedDevice" },
            inventory.Plcs.Select(p => p.DeviceName)
        );
        Assert.Equal("GroupedTable", Assert.Single(inventory.Plcs[1].Tables).Name);
    }

    [Theory]
    [InlineData("rootplc")]
    [InlineData("ROOTDEVICE")]
    public void PlcNameFiltersToMatchingPlcs(string plcName)
    {
        var project = new SiemensProject();
        AddPlc(project.Devices, "RootDevice", "RootPlc");
        AddPlc(project.Devices, "OtherDevice", "OtherPlc");

        var inventory = TagTableReader.ReadInventory(project, plcName);

        Assert.Equal("RootPlc", Assert.Single(inventory.Plcs).PlcName);
    }

    [Fact]
    public void TagsCarryExternalAccessFlags()
    {
        var project = new SiemensProject();
        var plc = AddPlc(project.Devices, "Device", "Plc");
        var table = AddTable(plc, "T");
        table.IsDefault = true;
        table.Tags.Items.Add(
            new PlcTag
            {
                Name = "Motor",
                DataTypeName = "Bool",
                LogicalAddress = "%Q0.1",
                ExternalAccessible = true,
                ExternalVisible = false,
                ExternalWritable = true,
            }
        );

        var info = Assert.Single(
            Assert.Single(TagTableReader.ReadInventory(project, null).Plcs).Tables
        );
        var tag = Assert.Single(info.Tags);

        Assert.True(info.IsDefault);
        Assert.Equal("%Q0.1", tag.LogicalAddress);
        Assert.True(tag.ExternalAccessible);
        Assert.False(tag.ExternalVisible);
        Assert.True(tag.ExternalWritable);
    }

    [Fact]
    public void CommentPreviewOnlyReadsAffectedMembersButKeepsBaseInventory()
    {
        var project = new SiemensProject();
        var plc = AddPlc(project.Devices, "Device", "Plc");
        var table = AddTable(plc, "T");
        var tag = table.Tags.Create("Start", "Bool", "%I0.0");
        tag.Comment.With("en-US", "Start");
        var other = table.UserConstants.Create("Other");
        other.Comment.Items.EnumerationFailure = new NonRecoverableException("unexpected read");
        var second = AddTable(AddPlc(project.Devices, "Device2", "PLC2"), "T");
        second.Tags.Create("Start", "Bool", "%I0.0").Comment.Items.EnumerationFailure =
            new NonRecoverableException("unrelated PLC");

        var inventory = TagTableReader.ReadInventory(
            project,
            null,
            commentTargets: [new("device", "t", "start")]
        );

        Assert.True(inventory.IsComplete);
        Assert.Equal(2, inventory.Plcs.Count);
        var actual = Assert.Single(inventory.Plcs[0].Tables);
        Assert.Equal("Start", Assert.Single(Assert.Single(actual.Tags).Comment!).Text);
        Assert.Null(Assert.Single(actual.UserConstants).Comment);
        Assert.Null(Assert.Single(Assert.Single(inventory.Plcs[1].Tables).Tags).Comment);
    }

    [Fact]
    public void CommentInventoryPreservesPerCultureTextsOnTagsAndConstants()
    {
        var project = new SiemensProject();
        var plc = AddPlc(project.Devices, "Device", "Plc");
        var table = AddTable(plc, "T");
        var tag = new PlcTag { Name = "A" };
        var constant = new PlcUserConstant { Name = "K" };
        tag.Comment.With("pl-PL", "Prędkość").With("en-US", "");
        constant.Comment.With("en-US", " Limit\r\n");
        table.Tags.Items.Add(tag);
        table.UserConstants.Items.Add(constant);
        var other = new PlcTag { Name = "Excluded" };
        other.Comment.Items.EnumerationFailure = new NonRecoverableException("unexpected read");
        AddTable(plc, "Other").Tags.Items.Add(other);

        var inventory = TagTableReader.ReadInventory(
            project,
            null,
            tableName: "T",
            includeComments: true
        );

        Assert.True(inventory.IsComplete);
        var info = Assert.Single(Assert.Single(inventory.Plcs).Tables);
        Assert.Equal(
            new[] { new PlcComment("en-US", ""), new PlcComment("pl-PL", "Prędkość") },
            Assert.Single(info.Tags).Comment
        );
        Assert.Equal(
            new PlcComment("en-US", " Limit\r\n"),
            Assert.Single(Assert.Single(info.UserConstants).Comment!)
        );
    }

    [Fact]
    public void UnreadableCommentsKeepMembersAndAreSkippedByDefaultAndHardwareReads()
    {
        var project = new SiemensProject();
        var plc = AddPlc(project.Devices, "Device", "Plc");
        var table = AddTable(plc, "T");
        var tag = new PlcTag { Name = "A" };
        var constant = new PlcUserConstant { Name = "K" };
        tag.Comment.Items.EnumerationFailure = new EngineeringException("failed to enumerate");
        constant.Comment.With("en-US", "OK").With("de-DE", "").Items.Items[1].TextFailure =
            new EngineeringException("failed to read");
        table.Tags.Items.Add(tag);
        table.UserConstants.Items.Add(constant);

        var basic = TagTableReader.ReadInventory(project, null);
        Assert.True(basic.IsComplete);
        Assert.DoesNotContain("\"comment\"", WorkerJson.SerializePayload(basic));
        var messages = new List<string>();
        TagTableReader.ReadAll(plc, messages);
        Assert.Empty(messages);

        var inventory = TagTableReader.ReadInventory(project, null, includeComments: true);
        Assert.False(inventory.IsComplete);
        Assert.Equal(2, inventory.Messages.Count);
        Assert.Contains("tag 'A'", inventory.Messages[0]);
        Assert.Contains("user constant 'K'", inventory.Messages[1]);
        var info = Assert.Single(Assert.Single(inventory.Plcs).Tables);
        Assert.Null(Assert.Single(info.Tags).Comment);
        Assert.Null(Assert.Single(info.UserConstants).Comment);

        var loss = new NonRecoverableException("lost");
        tag.Comment.Items.EnumerationFailure = loss;
        Assert.Same(
            loss,
            Record.Exception(() =>
                TagTableReader.ReadInventory(project, null, includeComments: true)
            )
        );
    }

    [Fact]
    public void UnreadableMembersAreReportedNotDropped()
    {
        var project = new SiemensProject();
        var plc = AddPlc(project.Devices, "Device", "Plc");
        plc.TagTableGroup.TagTables.Items.Add(
            new PlcTagTable { NameFailure = new EngineeringException("table boom") }
        );
        var table = AddTable(plc, "T");
        table.Tags.Items.Add(
            new PlcTag
            {
                Name = "Flaky",
                ExternalVisibleFailure = new EngineeringException("flag boom"),
                ExternalAccessible = true,
                ExternalWritable = true,
            }
        );
        table.UserConstants.Items.Add(
            new PlcUserConstant
            {
                Name = "Limit",
                ValueFailure = new EngineeringException("value boom"),
            }
        );

        var inventory = TagTableReader.ReadInventory(project, null);

        Assert.False(inventory.IsComplete);
        Assert.Equal(3, inventory.Messages.Count);
        Assert.Contains(inventory.Messages, m => m.Contains("table boom"));
        Assert.Contains(inventory.Messages, m => m.Contains("flag boom") && m.Contains("Flaky"));
        Assert.Contains(inventory.Messages, m => m.Contains("value boom") && m.Contains("Limit"));
        var read = Assert.Single(Assert.Single(inventory.Plcs).Tables);
        var tag = Assert.Single(read.Tags);
        Assert.Null(tag.ExternalVisible);
        Assert.True(tag.ExternalAccessible);
        Assert.Null(Assert.Single(read.UserConstants).Value);
    }

    [Fact]
    public void NoMatchingPlcFails()
    {
        var project = new SiemensProject();
        AddPlc(project.Devices, "Device", "Plc");

        var failure = Assert.Throws<WorkerOperationException>(() =>
            TagTableReader.ReadInventory(project, "Missing")
        );

        Assert.Equal(WorkerFailureCategories.TargetNotFound, failure.FailureCategory);
    }

    [Fact]
    public void TableNameNarrowsToThatTable()
    {
        var project = new SiemensProject();
        var plc = AddPlc(project.Devices, "Device", "Plc");
        AddTable(plc, "Motors").Tags.Items.Add(new PlcTag { Name = "M1" });
        AddTable(plc, "Valves").Tags.Items.Add(new PlcTag { Name = "V1" });

        var inventory = TagTableReader.ReadInventory(project, null, tableName: "VALVES");

        var table = Assert.Single(Assert.Single(inventory.Plcs).Tables);
        Assert.Equal("Valves", table.Name);
        Assert.True(inventory.IsComplete);
    }

    [Fact]
    public void FolderPathNarrowsToThatFolder()
    {
        var project = new SiemensProject();
        var plc = AddPlc(project.Devices, "Device", "Plc");
        AddTable(plc, "RootTable");
        var line = new PlcTagTableGroup { Name = "Line" };
        line.TagTables.Items.Add(new PlcTagTable { Name = "LineTable" });
        var nested = new PlcTagTableGroup { Name = "Cell" };
        nested.TagTables.Items.Add(new PlcTagTable { Name = "CellTable" });
        line.Groups.Items.Add(nested);
        plc.TagTableGroup.Groups.Items.Add(line);

        var inventory = TagTableReader.ReadInventory(project, null, folderPath: "/line/cell");

        var table = Assert.Single(Assert.Single(inventory.Plcs).Tables);
        Assert.Equal("CellTable", table.Name);
        Assert.Equal("/Line/Cell", table.FolderPath);
    }

    [Fact]
    public void NoMatchingTableOrFolderFailsTargetNotFound()
    {
        var project = new SiemensProject();
        AddTable(AddPlc(project.Devices, "Device", "Plc"), "T");

        var byTable = Assert.Throws<WorkerOperationException>(() =>
            TagTableReader.ReadInventory(project, null, tableName: "Missing")
        );
        var byFolder = Assert.Throws<WorkerOperationException>(() =>
            TagTableReader.ReadInventory(project, null, folderPath: "/Missing")
        );

        Assert.Equal(WorkerFailureCategories.TargetNotFound, byTable.FailureCategory);
        Assert.Contains("Missing", byTable.Message);
        Assert.Equal(WorkerFailureCategories.TargetNotFound, byFolder.FailureCategory);
    }

    [Theory]
    [InlineData("table")]
    [InlineData("group")]
    [InlineData("plc")]
    public void NarrowedReadOfAnUnreadableTreeIsIncompleteInsteadOfTargetNotFound(string unreadable)
    {
        var project = new SiemensProject();
        var plc = AddPlc(project.Devices, "Device", "Plc");
        AddTable(plc, "T");
        var failure = new EngineeringException("hidden boom");
        switch (unreadable)
        {
            case "table":
                plc.TagTableGroup.TagTables.Items.Add(new PlcTagTable { NameFailure = failure });
                break;
            case "group":
                plc.TagTableGroup.Groups.Items.Add(new PlcTagTableGroup { NameFailure = failure });
                break;
            default:
                project.Devices.Items[0].DeviceItems.Items[0].ServiceFailure = failure;
                break;
        }

        // The requested table may be the unreadable part, so its absence is not proven.
        var inventory = TagTableReader.ReadInventory(project, null, tableName: "Missing");

        Assert.False(inventory.IsComplete);
        Assert.Contains("hidden boom", Assert.Single(inventory.Messages));
        Assert.All(inventory.Plcs, p => Assert.Empty(p.Tables));
        Assert.Equal(unreadable == "plc" ? 0 : 1, inventory.Plcs.Count);
    }

    [Theory]
    [InlineData("tagTableGroup")]
    [InlineData("tableEnumeration")]
    [InlineData("table")]
    [InlineData("flag")]
    [InlineData("constantValue")]
    public void PortalLossPropagates(string stage)
    {
        var loss = new NonRecoverableException("Portal lost");
        var project = new SiemensProject();
        var plc = AddPlc(project.Devices, "Device", "Plc");
        var table = AddTable(plc, "T");
        switch (stage)
        {
            case "tagTableGroup":
                plc.TagTableGroupFailure = loss;
                break;
            case "tableEnumeration":
                plc.TagTableGroup.TagTables.EnumerationFailure = loss;
                break;
            case "table":
                table.NameFailure = loss;
                break;
            case "flag":
                table.Tags.Items.Add(new PlcTag { Name = "A", ExternalVisibleFailure = loss });
                break;
            default:
                table.UserConstants.Items.Add(
                    new PlcUserConstant { Name = "C", ValueFailure = loss }
                );
                break;
        }

        var thrown = Record.Exception(() => TagTableReader.ReadInventory(project, null));

        Assert.Same(loss, thrown);
    }

    [Fact]
    public void MessagesAreCappedAtFiftyPlusSummary()
    {
        var project = new SiemensProject();
        var table = AddTable(AddPlc(project.Devices, "Device", "Plc"), "T");
        for (var i = 0; i < 60; i++)
        {
            table.UserConstants.Items.Add(
                new PlcUserConstant
                {
                    Name = $"C{i}",
                    ValueFailure = new EngineeringException("boom"),
                }
            );
        }

        var inventory = TagTableReader.ReadInventory(project, null);

        Assert.False(inventory.IsComplete);
        Assert.Equal(51, inventory.Messages.Count);
        Assert.Contains("C49", inventory.Messages[49]);
        Assert.StartsWith("... and 10 more", inventory.Messages[50]);
    }

    [Fact]
    public void InventoryRootWritesExplicitNulls()
    {
        var project = new SiemensProject();
        var plc = AddPlc(project.Devices, "Device", "Plc");
        AddTable(plc, "T")
            .Tags.Items.Add(
                new PlcTag { Name = "A", ExternalWritableFailure = new NotSupportedException() }
            );

        var json = WorkerJson.SerializePayload(TagTableReader.ReadInventory(project, null));

        using var document = JsonDocument.Parse(json);
        var tag = document
            .RootElement.GetProperty("plcs")[0]
            .GetProperty("tables")[0]
            .GetProperty("tags")[0];
        Assert.Equal(JsonValueKind.Null, tag.GetProperty("externalWritable").ValueKind);
        // Comments were not requested, so the inventory does not claim "no comment" with a null.
        Assert.False(tag.TryGetProperty("comment", out _));
        Assert.Equal(JsonValueKind.True, document.RootElement.GetProperty("isComplete").ValueKind);
    }

    [Fact]
    public void EngineeringNotSupportedFlagIsNullWithoutMessage()
    {
        var project = new SiemensProject();
        AddTable(AddPlc(project.Devices, "Device", "Plc"), "T")
            .Tags.Items.Add(
                new PlcTag
                {
                    Name = "A",
                    ExternalWritableFailure = new EngineeringNotSupportedException("not supported"),
                }
            );

        var inventory = TagTableReader.ReadInventory(project, null);

        Assert.True(inventory.IsComplete);
        Assert.Empty(inventory.Messages);
        Assert.Null(
            Assert.Single(Assert.Single(Assert.Single(inventory.Plcs).Tables).Tags).ExternalWritable
        );
    }

    [Fact]
    public void UnreadableTagTableGroupOnOnePlcDoesNotAbortTheOthers()
    {
        var project = new SiemensProject();
        var broken = AddPlc(project.Devices, "BrokenDevice", "BrokenPlc");
        broken.TagTableGroupFailure = new EngineeringException("group boom");
        AddTable(AddPlc(project.Devices, "GoodDevice", "GoodPlc"), "GoodTable");

        var inventory = TagTableReader.ReadInventory(project, null);

        Assert.False(inventory.IsComplete);
        Assert.Contains(inventory.Messages, m =>
            m.Contains("BrokenPlc") && m.Contains("group boom")
        );
        Assert.Equal(new[] { "BrokenPlc", "GoodPlc" }, inventory.Plcs.Select(p => p.PlcName));
        Assert.Empty(inventory.Plcs[0].Tables);
        Assert.Equal("GoodTable", Assert.Single(inventory.Plcs[1].Tables).Name);
    }

    [Fact]
    public void ReadAll_ReportsUnreadableItemsWithoutReadingAccessFlags()
    {
        var plc = AddPlc(new SiemensProject().Devices, "Device", "Plc");
        plc.TagTableGroup.TagTables.Items.Add(
            new PlcTagTable { NameFailure = new EngineeringException("table boom") }
        );
        var table = AddTable(plc, "T");
        table.Tags.Items.Add(
            new PlcTag
            {
                Name = "Input_1",
                LogicalAddress = "%I0.0",
                ExternalVisibleFailure = new EngineeringException("flag boom"),
            }
        );
        for (var i = 0; i < 60; i++)
        {
            table.UserConstants.Items.Add(
                new PlcUserConstant
                {
                    Name = $"C{i}",
                    ValueFailure = new EngineeringException("boom"),
                }
            );
        }

        var messages = new List<string> { "existing" };
        var tables = TagTableReader.ReadAll(plc, messages);

        var tag = Assert.Single(Assert.Single(tables).Tags);
        Assert.Equal("%I0.0", tag.LogicalAddress);
        Assert.Null(tag.ExternalVisible);
        Assert.DoesNotContain(messages, m => m.Contains("flag boom"));
        Assert.Equal("existing", messages[0]);
        Assert.Contains("table boom", messages[1]);
        Assert.Equal(1 + 51, messages.Count);
        Assert.StartsWith("... and 11 more", messages[^1]);
    }

    private static PlcSoftware AddPlc(
        Composition<Device> devices,
        string deviceName,
        string softwareName
    )
    {
        var plc = new PlcSoftware { Name = softwareName };
        var device = new Device { Name = deviceName };
        device.DeviceItems.Items.Add(
            new DeviceItem
            {
                Name = "CPU",
                Container = new SoftwareContainer { Software = plc },
            }
        );
        devices.Items.Add(device);
        return plc;
    }

    private static PlcTagTable AddTable(PlcSoftware plc, string name)
    {
        var table = new PlcTagTable { Name = name };
        plc.TagTableGroup.TagTables.Items.Add(table);
        return table;
    }
}
