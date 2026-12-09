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
public class HmiTagWriterTests
{
    private static HmiWriteRequestInfo Request() =>
        new()
        {
            HmiName = "Runtime",
            TagName = "T",
            TableName = "Table",
        };

    [Fact]
    public void CreateTag_SetsInSpecOrder()
    {
        var software = new HmiSoftware();
        var request = Request();
        request.Connection = "Link";
        request.PlcTag = "DB.Member";
        request.AcquisitionCycle = "T1s";
        request.Comment = new() { new("en-US", "Comment") };
        request.DisplayName = new() { new("en-US", "Display") };
        var result = HmiTagWriter.Create(software, request);
        Assert.Equal(
            new[]
            {
                "Create",
                "Connection",
                "PlcTag",
                "AcquisitionCycle",
                "Comment",
                "DisplayName",
            },
            result.AppliedProperties
        );
        Assert.Equal(
            new[] { "Connection", "PlcTag", "AcquisitionCycle" },
            software.Tags.Find("T")!.Writes
        );
        Assert.Equal("Comment", software.Tags.Find("T")!.Comment.Items.Single().Text);
        Assert.Equal("Display", software.Tags.Find("T")!.DisplayName.Items.Single().Text);
    }

    [Fact]
    public void CreateTag_InternalSetsDataType()
    {
        var software = new HmiSoftware();
        var request = Request();
        request.DataType = "Bool";
        var result = HmiTagWriter.Create(software, request);
        Assert.Equal(new[] { "Create", "DataType" }, result.AppliedProperties);
        Assert.Equal("Bool", software.Tags.Find("T")!.DataType);
        Assert.DoesNotContain("Connection", software.Tags.Find("T")!.Writes);
    }

    [Fact]
    public void UpdateTag_RenamesFirst()
    {
        var software = new HmiSoftware();
        var tag = software.Tags.Create("T", "Table");
        tag.SetFailures["Connection"] = new EngineeringException("Rejected");
        var request = Request();
        request.NewName = "Renamed";
        request.Connection = "Link";
        var error = Assert.Throws<WorkerOperationException>(() =>
            HmiTagWriter.Update(software, request)
        );
        Assert.Equal("Renamed", tag.Name);
        Assert.Equal(new[] { "Name" }, error.HmiWriteOutcome!.AppliedProperties);
        Assert.Equal("Connection", error.HmiWriteOutcome.FailedProperty);
    }

    [Theory]
    [InlineData("deleted")]
    [InlineData("notNeeded")]
    [InlineData("failed")]
    [InlineData("identity")]
    public void CreateTag_PlcTagRejected_CleansOnlyCreatedObject(string cleanup)
    {
        var software = new HmiSoftware();
        var replacement = new HmiTag { Name = "T" };
        var deletedReplacement = false;
        replacement.DeleteAction = () => deletedReplacement = true;
        software.Tags.Created = tag =>
        {
            tag.SetFailures["PlcTag"] = new EngineeringException("PLC tag rejected");
            if (cleanup == "notNeeded")
                software.Tags.FindOverride = _ => null;
            if (cleanup == "failed")
                tag.DeleteAction = () => throw new EngineeringException("Cleanup rejected");
            if (cleanup == "identity")
                software.Tags.FindOverride = _ => replacement;
        };
        var request = Request();
        request.Connection = "Link";
        request.PlcTag = "Missing";
        var error = Assert.Throws<WorkerOperationException>(() =>
            HmiTagWriter.Create(software, request)
        );
        Assert.Equal(WorkerFailureCategories.WorkerOperationFailed, error.FailureCategory);
        Assert.Equal("PlcTag", error.HmiWriteOutcome!.FailedProperty);
        Assert.Equal(cleanup == "identity" ? "failed" : cleanup, error.HmiWriteOutcome.Cleanup);
        Assert.Equal(new[] { "Create", "Connection" }, error.HmiWriteOutcome.AppliedProperties);
        Assert.False(deletedReplacement);
        if (cleanup == "deleted")
            Assert.Empty(software.Tags.Items);
        if (cleanup is "failed" or "identity")
            Assert.NotNull(error.HmiWriteOutcome.CleanupMessage);
    }

    [Fact]
    public void CreateTag_TargetInvocationRejection_IsEngineeringRejectedWithEvidence()
    {
        var software = new HmiSoftware();
        software.Tags.Created = tag =>
            tag.SetFailures["PlcTag"] = new EngineeringTargetInvocationException("m");
        var request = Request();
        request.Connection = "Link";
        request.PlcTag = "Missing";
        var error = Assert.Throws<WorkerOperationException>(() =>
            HmiTagWriter.Create(software, request)
        );
        Assert.Equal(WorkerFailureCategories.EngineeringRejected, error.FailureCategory);
        Assert.Equal("TIA Portal rejected the operation: m", error.Message);
        Assert.Equal("EngineeringTargetInvocationException", error.EngineeringError!.Type);
        Assert.Equal("PlcTag", error.HmiWriteOutcome!.FailedProperty);
        Assert.Equal("deleted", error.HmiWriteOutcome.Cleanup);
    }

    [Fact]
    public void CreateTag_FatalCleanupFailureIsNotReportedAsAnOrdinaryRejection()
    {
        var software = new HmiSoftware();
        var lost = new NonRecoverableException("Portal closed during cleanup");
        software.Tags.Created = tag =>
        {
            tag.SetFailures["PlcTag"] = new EngineeringTargetInvocationException(
                "Binding rejected"
            );
            tag.DeleteAction = () => throw lost;
        };
        var request = Request();
        request.Connection = "Link";
        request.PlcTag = "Missing";

        var error = Assert.Throws<NonRecoverableException>(() =>
            HmiTagWriter.Create(software, request)
        );

        Assert.Same(lost, error);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    public void CreateTag_PortalLossRetainsTheAllocatedOutcome(
        bool cleanup,
        bool observedDisposal,
        bool localCleanupError
    )
    {
        var software = Unified("Runtime");
        var project = ProjectWith(DeviceWith("Panel", software));
        long revision = 0;
        Exception lost =
            localCleanupError ? new InvalidOperationException("Cleanup identity changed")
            : observedDisposal ? new EngineeringException("Portal closed")
            : new NonRecoverableException("Portal closed");
        software.Tags.Created = tag =>
        {
            if (cleanup)
            {
                tag.SetFailures["PlcTag"] = new EngineeringTargetInvocationException(
                    "Binding rejected"
                );
                tag.DeleteAction = () =>
                {
                    if (observedDisposal)
                        revision++;
                    throw lost;
                };
            }
            else
            {
                tag.NameFailure = lost;
                if (observedDisposal)
                    revision++;
            }
        };
        var request = Request();
        request.Connection = "Link";
        request.PlcTag = "Missing";
        using var scope = HmiWriteExecutionScope.Begin(() => revision);
        scope.EnableMethod("hmi_create_tag");
        var response = scope.Complete(
            WorkerExecution.Execute(
                () =>
                {
                    HmiWriteDispatch.Write(project, "hmi_create_tag", request);
                    return new WorkerResponse { Success = true };
                },
                () => revision,
                mutates: true
            )
        );

        Assert.Equal(WorkerFailureCategories.PortalLost, response.FailureCategory);
        Assert.Null(response.EngineeringError);
        Assert.Equal(HmiWriteExecutionInfo.Possible, response.HmiWriteExecution!.MutationState);
        Assert.Equal("T", response.HmiWriteExecution.Target!.AttemptedName);
        Assert.Equal(
            cleanup ? new[] { "Create", "Connection" } : new[] { "Create" },
            response.HmiWriteOutcome!.AppliedProperties
        );
        Assert.Equal(cleanup ? "failed" : null, response.HmiWriteOutcome.Cleanup);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UpdateTag_TextStageMarksOnlyAnEnteredNativeAssignment(bool firstCultureExists)
    {
        var software = Unified("Runtime");
        var project = ProjectWith(DeviceWith("Panel", software));
        var tag = software.Tags.Create("T", "Table");
        var request = Request();
        request.Comment = firstCultureExists
            ? new() { new("en-US", "Landed"), new("de-DE", "Missing") }
            : new() { new("de-DE", "Missing"), new("en-US", "Skipped") };
        using var scope = HmiWriteExecutionScope.Begin();
        scope.EnableMethod("hmi_update_tag");
        var error = Assert.Throws<WorkerOperationException>(() =>
            HmiWriteDispatch.Write(project, "hmi_update_tag", request)
        );
        var execution = scope
            .Complete(new() { FailureCategory = error.FailureCategory })
            .HmiWriteExecution!;

        Assert.Equal(WorkerFailureCategories.TargetNotFound, error.FailureCategory);
        Assert.Equal("Comment", error.HmiWriteOutcome!.FailedProperty);
        Assert.Empty(error.HmiWriteOutcome.AppliedProperties);
        Assert.Equal(firstCultureExists ? "Landed" : "", tag.Comment.Items.Single().Text);
        Assert.Equal(
            firstCultureExists ? HmiWriteExecutionInfo.Possible : HmiWriteExecutionInfo.None,
            execution.MutationState
        );
        Assert.Equal("T", execution.Target!.OriginalName);
    }

    [Fact]
    public void UpdateTag_PreservesTheObservedNameWhenPortalKeepsTheOriginalName()
    {
        var software = Unified("Runtime");
        var project = ProjectWith(DeviceWith("Panel", software));
        var tag = software.Tags.Create("T", "Table");
        tag.IgnoreNameWrites = true;
        var request = Request();
        request.HmiName = "panel";
        request.TagName = "t";
        request.NewName = "Requested";
        request.DataType = "Int";
        using var scope = HmiWriteExecutionScope.Begin();
        scope.EnableMethod("hmi_update_tag");
        var outcome = HmiWriteDispatch.Write(project, "hmi_update_tag", request);
        var execution = scope.Complete(new() { Success = true }).HmiWriteExecution!;

        Assert.Equal(new[] { "Name", "DataType" }, outcome.AppliedProperties);
        Assert.Equal("Int", tag.DataType);
        Assert.Equal("Panel", execution.Target!.DeviceName);
        Assert.Equal("Runtime", execution.Target.SoftwareName);
        Assert.Equal("T", execution.Target.OriginalName);
        Assert.Equal("Requested", execution.Target.AttemptedName);
        Assert.Equal("T", execution.Target.ResultingName);
    }

    [Fact]
    public void WriteLookupFailure_CarriesEngineeringError()
    {
        var software = new HmiSoftware();
        software.Tags.FindOverride = _ => throw new EngineeringException("lookup broke");
        var error = Assert.Throws<WorkerOperationException>(() =>
            HmiTagWriter.Update(software, Request())
        );
        Assert.Equal(WorkerFailureCategories.WorkerOperationFailed, error.FailureCategory);
        Assert.Equal("Tag 'T' could not be read: lookup broke", error.Message);
        Assert.Equal("lookup broke", error.EngineeringError!.Message);
    }

    [Fact]
    public void ReadPathGuard_OmitsEngineeringError()
    {
        var guard = Assert.Throws<WorkerOperationException>(() =>
            HmiReadLog.Guard<int>(() => throw new EngineeringException("x"), "Thing")
        );
        Assert.Null(guard.EngineeringError);
        var software = new HmiSoftware();
        software.Tags.FindOverride = _ => throw new EngineeringException("x");
        var lookup = Assert.Throws<WorkerOperationException>(() =>
            HmiTagLookup.FindUnique(software, "T")
        );
        Assert.Null(lookup.EngineeringError);
        Assert.Equal("Tag 'T' could not be read: x", lookup.Message);
    }

    [Fact]
    public void CreateCollision_DoesNotDeleteExistingTag()
    {
        var software = new HmiSoftware();
        var existing = software.Tags.Create("T", "Table");
        var error = Assert.Throws<WorkerOperationException>(() =>
            HmiTagWriter.Create(software, Request())
        );
        Assert.Same(existing, software.Tags.Find("T"));
        Assert.Equal("notNeeded", error.HmiWriteOutcome!.Cleanup);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MissingTextCulture_PreservesCategoryAndOutcome(bool update)
    {
        var software = new HmiSoftware();
        var tag = update ? software.Tags.Create("T", "Table") : null;
        var request = Request();
        request.Connection = "Link";
        request.Comment = new() { new("en-US", "Applied"), new("de-DE", "Missing") };
        var error = Assert.Throws<WorkerOperationException>(() =>
            update ? HmiTagWriter.Update(software, request) : HmiTagWriter.Create(software, request)
        );
        Assert.Equal(WorkerFailureCategories.TargetNotFound, error.FailureCategory);
        Assert.Equal("Text culture 'de-DE' was not found.", error.Message);
        Assert.Equal("T", error.HmiWriteOutcome!.ObjectName);
        Assert.Equal(
            update ? new[] { "Connection" } : new[] { "Create", "Connection" },
            error.HmiWriteOutcome.AppliedProperties
        );
        Assert.Equal("Comment", error.HmiWriteOutcome.FailedProperty);
        Assert.Equal(update ? null : "deleted", error.HmiWriteOutcome.Cleanup);
        if (update)
        {
            Assert.Same(tag, software.Tags.Find("T"));
            Assert.Equal("Link", tag!.Connection);
            Assert.Equal("Applied", tag.Comment.Items.Single().Text);
        }
        else
            Assert.Empty(software.Tags.Items);
    }

    [Fact]
    public void Delete_PreservesCategorizedFailureAndWarnings()
    {
        var software = new HmiSoftware();
        var tag = software.Tags.Create("T", "Table");
        tag.DeleteAction = () =>
            throw new WorkerOperationException(
                WorkerFailureCategories.TargetAmbiguous,
                "Identity changed",
                new[] { "Original warning" }
            );
        var error = Assert.Throws<WorkerOperationException>(() =>
            HmiTagWriter.Delete(software, Request())
        );
        Assert.Equal(WorkerFailureCategories.TargetAmbiguous, error.FailureCategory);
        Assert.Equal("Identity changed", error.Message);
        Assert.Equal(new[] { "Original warning" }, error.Warnings);
        Assert.Equal("Delete", error.HmiWriteOutcome!.FailedProperty);
        Assert.Empty(error.HmiWriteOutcome.AppliedProperties);
        Assert.Same(tag, software.Tags.Find("T"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Write_DropsThatHmisSnapshots_EvenAfterPartialFailure(bool fails)
    {
        HmiSoftwareLocator.ResetCache();
        var software = Unified("Runtime");
        var other = Unified("Other");
        var project = ProjectWith(DeviceWith("Panel", software), DeviceWith("OtherPanel", other));
        var id = HmiSnapshotStore.Shared.Put(
            project,
            software,
            "hmi_list_tags",
            new object[] { "T" }
        );
        var retained = HmiSnapshotStore.Shared.Put(
            project,
            other,
            "hmi_list_tags",
            new object[] { "X" }
        );
        if (fails)
            software.Tags.Created = tag =>
                tag.SetFailures["PlcTag"] = new EngineeringException("Rejected");
        var request = Request();
        request.PlcTag = "DB.Member";
        if (fails)
            Assert.Throws<WorkerOperationException>(() =>
                HmiWriteDispatch.Write(project, "hmi_create_tag", request)
            );
        else
            HmiWriteDispatch.Write(project, "hmi_create_tag", request);
        Assert.Throws<WorkerOperationException>(() =>
            HmiSnapshotStore.Shared.Take(project, id, "hmi_list_tags")
        );
        Assert.Same(
            other,
            HmiSnapshotStore.Shared.Take(project, retained, "hmi_list_tags").Software
        );
    }

    [Fact]
    public void Delete_RemovesTag()
    {
        var software = new HmiSoftware();
        software.Tags.Create("T", "Table");
        HmiTagWriter.Delete(software, Request());
        Assert.Empty(software.Tags.Items);
    }
}
