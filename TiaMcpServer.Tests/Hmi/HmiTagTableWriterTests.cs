using Siemens.Engineering;
using Siemens.Engineering.HmiUnified;
using Siemens.Engineering.HmiUnified.HmiTags;
using TiaMcpServer.Contracts.Hmi;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OpennessWorker.Openness.Hmi;
using TiaMcpServer.OpennessWorker.Worker;
using Xunit;
using static TiaMcpServer.Tests.Hmi.HmiTestProjects;

namespace TiaMcpServer.Tests.Hmi;

[Collection(HmiSnapshotStoreCollection.Name)]
public class HmiTagTableWriterTests
{
    [Fact]
    public void Table_CreateInGroup_Rename_Delete()
    {
        var software = new HmiSoftware();
        var group = new HmiTagTableGroup { Name = "Group" };
        software.TagTableGroups.Items.Add(group);
        var request = new HmiWriteRequestInfo { TableName = "Table", GroupPath = "Group" };
        HmiTagTableWriter.Create(software, request);
        Assert.Single(group.TagTables.Items);
        Assert.Empty(software.TagTables.Items);
        request.GroupPath = null;
        request.NewName = "Renamed";
        HmiTagTableWriter.Update(software, request);
        Assert.Equal("Renamed", group.TagTables.Items.Single().Name);
        request.TableName = "Renamed";
        request.NewName = null;
        HmiTagTableWriter.Delete(software, request);
        Assert.Empty(group.TagTables.Items);
    }

    [Fact]
    public void DefaultTableDelete_ReportsOpennessMessage()
    {
        var software = new HmiSoftware();
        var table = software.TagTables.Create("Default");
        table.DeleteAction = () =>
            throw new EngineeringException("Hmi tag table could not be deleted");
        var error = Assert.Throws<WorkerOperationException>(() =>
            HmiTagTableWriter.Delete(software, new() { TableName = "Default" })
        );
        Assert.Equal(WorkerFailureCategories.WorkerOperationFailed, error.FailureCategory);
        Assert.Equal(
            "TIA Portal operation failed: Hmi tag table could not be deleted",
            error.Message
        );
        Assert.NotNull(error.EngineeringError);
        Assert.Equal("Delete", error.HmiWriteOutcome!.FailedProperty);
    }

    [Theory]
    [InlineData("hmi_create_tag_table")]
    [InlineData("hmi_update_tag_table")]
    [InlineData("hmi_delete_tag_table")]
    public void MissingWriteTargetDoesNotCrossTheMutationBoundary(string method)
    {
        var software = Unified("Runtime");
        var project = ProjectWith(DeviceWith("Panel", software));
        using var scope = HmiWriteExecutionScope.Begin();
        scope.EnableMethod(method);
        var error = Assert.Throws<WorkerOperationException>(() =>
            HmiWriteDispatch.Write(
                project,
                method,
                new()
                {
                    TableName = "Absent",
                    GroupPath = method == "hmi_create_tag_table" ? "Unknown" : null,
                    NewName = method == "hmi_update_tag_table" ? "Renamed" : null,
                }
            )
        );
        var response = scope.Complete(new() { FailureCategory = error.FailureCategory });

        Assert.Equal(WorkerFailureCategories.TargetNotFound, response.FailureCategory);
        Assert.Equal(HmiWriteExecutionInfo.None, response.HmiWriteExecution!.MutationState);
        Assert.Null(response.HmiWriteExecution.Target);
        Assert.Empty(software.TagTables.Items);
    }

    [Fact]
    public void DeleteProbesOnlyPriorTagsOfTheSelectedOwnerAndChecksCurrentMembership()
    {
        var software = Unified("Runtime");
        var table = software.TagTables.Create("Renamed");
        var project = ProjectWith(
            DeviceWith("Panel", software),
            DeviceWith("Sibling", Unified("Other"))
        );
        var lookedUp = new List<string>();
        table.Tags.EnumerationFailure = new EngineeringException(
            "Full tag inventory should not be read"
        );
        table.Tags.FindOverride = name =>
        {
            lookedUp.Add(name);
            return name switch
            {
                "Member" => new HmiTag { Name = name, TagTableName = "Renamed" },
                "Moved" => new HmiTag { Name = name, TagTableName = "Sibling table" },
                _ => null,
            };
        };
        using var scope = HmiWriteExecutionScope.Begin();
        scope.EnableMethod("hmi_delete_tag_table");
        var outcome = HmiWriteDispatch.Write(
            project,
            "hmi_delete_tag_table",
            new()
            {
                HmiName = "panel",
                TableName = "renamed",
                TagCandidates = new()
                {
                    new()
                    {
                        DeviceName = "Panel",
                        SoftwareName = "Runtime",
                        TagName = "Member",
                    },
                    new()
                    {
                        DeviceName = "Panel",
                        SoftwareName = "Runtime",
                        TagName = "Moved",
                    },
                    new()
                    {
                        DeviceName = "Panel",
                        SoftwareName = "Runtime",
                        TagName = "Missing",
                    },
                    new()
                    {
                        DeviceName = "Sibling",
                        SoftwareName = "Other",
                        TagName = "Unrelated",
                    },
                },
            }
        );
        var execution = scope.Complete(new() { Success = true }).HmiWriteExecution!;

        Assert.Equal(new[] { "Member", "Moved", "Missing" }, lookedUp);
        Assert.Equal(new[] { "Member" }, execution.AffectedTagNames);
        Assert.Equal("Panel", execution.Target!.DeviceName);
        Assert.Equal("Runtime", execution.Target.SoftwareName);
        Assert.Equal("Renamed", execution.Target.OriginalName);
        Assert.Equal(HmiWriteExecutionInfo.Possible, execution.MutationState);
        Assert.Equal(new[] { "Delete" }, outcome.AppliedProperties);
        Assert.Empty(software.TagTables.Items);
    }
}
