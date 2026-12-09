using System.Text.Json;
using TiaMcpServer.Contracts.Hmi;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.Hmi;
using TiaMcpServer.Worker;
using Xunit;

namespace TiaMcpServer.Tests.Worker;

public sealed class HmiWriteExecutionContractTests
{
    [Theory]
    [InlineData(WorkerFailureCategories.EngineeringRejected)]
    [InlineData(WorkerFailureCategories.WorkerOperationFailed)]
    [InlineData(WorkerFailureCategories.PortalLost)]
    public void ValidExecutionDoesNotRewriteNativeOrLossEvidence(string category)
    {
        var result = Failure(category) with
        {
            EngineeringError =
                category == WorkerFailureCategories.PortalLost
                    ? null
                    : new() { Type = "NativeException", Message = "Localized detail" },
            HmiWriteOutcome = new() { AppliedProperties = ["Name"], FailedProperty = "Comment" },
            HmiWriteExecution = RenameExecution(),
        };

        var normalized = HmiWriteExecutionContract.Normalize(UpdateTag(), result);

        Assert.Same(result, normalized);
        Assert.True(HmiWriteExecutionContract.MayHaveMutated(normalized));
    }

    [Theory]
    [InlineData("owner")]
    [InlineData("kind")]
    [InlineData("original name")]
    [InlineData("attempted name")]
    [InlineData("affected tags")]
    [InlineData("outcome")]
    public void ContradictoryEvidenceIsRejectedWithoutPublishingTargetOrOutcome(string mismatch)
    {
        var execution = RenameExecution();
        var target = execution.Target!;
        switch (mismatch)
        {
            case "owner":
                target.DeviceName = "Other";
                break;
            case "kind":
                target.Kind = HmiWriteExecutionTargetInfo.TagTable;
                break;
            case "original name":
                target.OriginalName = "Other";
                break;
            case "attempted name":
                target.AttemptedName = "Other";
                break;
            case "affected tags":
                execution.AffectedTagNames.Add("Other");
                break;
            case "outcome":
                execution.MutationState = HmiWriteExecutionInfo.None;
                break;
        }
        var result = Failure() with
        {
            EngineeringError = new() { Type = "NativeException", Message = "Localized detail" },
            HmiWriteOutcome = new() { AppliedProperties = ["Name"] },
            HmiWriteExecution = execution,
        };

        var rejected = HmiWriteExecutionContract.Normalize(UpdateTag(), result);

        Assert.Equal(WorkerFailureCategories.ProtocolError, rejected.FailureCategory);
        Assert.Equal(WorkerDispatchState.Sent, rejected.DispatchState);
        Assert.Null(rejected.HmiWriteExecution?.Target);
        Assert.Null(rejected.EngineeringError);
        Assert.Null(rejected.HmiWriteOutcome);
        Assert.True(HmiWriteExecutionContract.MayHaveMutated(rejected));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData(HmiWriteExecutionInfo.None, false)]
    [InlineData(HmiWriteExecutionInfo.Possible, true)]
    public void SuccessfulRenameRequiresExecutionEvidenceButAllowsUnavailableObservedName(
        string? state,
        bool expectSuccess
    )
    {
        var execution = RenameExecution();
        execution.Target!.ResultingName = null;
        var result = WorkerCallResult.Ok("{}") with
        {
            DispatchState = WorkerDispatchState.Sent,
            HmiWriteExecution = state is null ? null : execution,
        };
        execution.MutationState = state ?? HmiWriteExecutionInfo.None;

        var normalized = HmiWriteExecutionContract.Normalize(UpdateTag(), result);

        Assert.Equal(expectSuccess, normalized.Success);
        if (!expectSuccess)
        {
            Assert.Equal(WorkerFailureCategories.ProtocolError, normalized.FailureCategory);
            Assert.True(normalized.IsPostOperationFailure);
        }
        Assert.True(HmiWriteExecutionContract.MayHaveMutated(normalized));
    }

    [Fact]
    public void AbsenceOfMutationRequiresNotSentOrValidNoneEvidence()
    {
        var failure = Failure(WorkerFailureCategories.TargetNotFound);
        var noMutation = failure with { HmiWriteExecution = new() };
        var malformed = failure with { HmiWriteExecution = new() { MutationState = "unknown" } };
        var notSent = failure with { DispatchState = WorkerDispatchState.NotSent };

        Assert.True(HmiWriteExecutionContract.MayHaveMutated(failure));
        Assert.True(HmiWriteExecutionContract.MayHaveMutated(malformed));
        Assert.False(HmiWriteExecutionContract.MayHaveMutated(notSent));
        Assert.False(
            HmiWriteExecutionContract.MayHaveMutated(
                HmiWriteExecutionContract.Normalize(UpdateTag(), noMutation)
            )
        );
    }

    [Theory]
    [InlineData(null)]
    [InlineData("discrete")]
    [InlineData("analog")]
    public void TargetOnlyUpdateWithEmptyReceiptSucceedsWithoutMutation(string? alarmKind)
    {
        var item = alarmKind is null
            ? new HmiWriteOperationRequest { Operation = "update_tag", TagName = "Original" }
            : new HmiWriteOperationRequest
            {
                Operation = "update_alarm",
                AlarmName = "Original",
                AlarmKind = alarmKind,
            };
        var result = NoMutationUpdate(alarmKind);

        var normalized = HmiWriteExecutionContract.Normalize(item, result);

        Assert.Same(result, normalized);
        Assert.False(HmiWriteExecutionContract.MayHaveMutated(normalized));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void SuccessfulNoneEvidenceCannotClaimAMutatingRequestOrACompletedStage(
        bool requestedChange,
        bool appliedStage
    )
    {
        var item = new HmiWriteOperationRequest
        {
            Operation = "update_tag",
            TagName = "Original",
            DataType = requestedChange ? "Int" : null,
        };
        var result = NoMutationUpdate();
        if (appliedStage)
            result = result with
            {
                Payload = result.Payload.Replace(
                    "[]",
                    """["DataType"]""",
                    StringComparison.Ordinal
                ),
            };

        var rejected = HmiWriteExecutionContract.Normalize(item, result);

        Assert.Equal(WorkerFailureCategories.ProtocolError, rejected.FailureCategory);
        Assert.True(HmiWriteExecutionContract.MayHaveMutated(rejected));
    }

    [Theory]
    [InlineData("update_tag", null, true)]
    [InlineData("update_tag", "Original", true)]
    [InlineData("update_tag", "Unrelated", false)]
    [InlineData("delete_tag", null, true)]
    [InlineData("delete_tag", "Original", false)]
    public void OnlyARenameMayReturnADifferentNameAndDeleteCannotReturnAName(
        string operation,
        string? resultingName,
        bool valid
    )
    {
        var item = new HmiWriteOperationRequest { Operation = operation, TagName = "Original" };
        var execution = RenameExecution();
        execution.Target!.AttemptedName = null;
        execution.Target.ResultingName = resultingName;
        var result = WorkerCallResult.Ok("{}") with { HmiWriteExecution = execution };

        var normalized = HmiWriteExecutionContract.Normalize(item, result);

        Assert.Equal(valid, normalized.Success);
    }

    [Fact]
    public void TableDeleteAcceptsObservedAffectedTagsAndRejectsDuplicateClaims()
    {
        var item = new HmiWriteOperationRequest
        {
            Operation = "delete_tag_table",
            TableName = "table",
        };
        var execution = new HmiWriteExecutionInfo
        {
            MutationState = HmiWriteExecutionInfo.Possible,
            AffectedTagNames = ["Tag"],
            Target = new()
            {
                DeviceName = "Panel",
                SoftwareName = "Unified",
                Kind = HmiWriteExecutionTargetInfo.TagTable,
                OriginalName = "Table",
            },
        };
        var result = WorkerCallResult.Ok("{}") with { HmiWriteExecution = execution };
        HmiWriteTagCandidateInfo[] candidates =
        [
            new()
            {
                DeviceName = "panel",
                SoftwareName = "unified",
                TagName = "tag",
            },
        ];
        Assert.Same(result, HmiWriteExecutionContract.Normalize(item, result, candidates));
        Assert.Equal(
            WorkerFailureCategories.ProtocolError,
            HmiWriteExecutionContract.Normalize(item, result).FailureCategory
        );
        Assert.Equal(
            WorkerFailureCategories.ProtocolError,
            HmiWriteExecutionContract
                .Normalize(
                    item,
                    result,
                    [
                        new()
                        {
                            DeviceName = "other",
                            SoftwareName = "unified",
                            TagName = "tag",
                        },
                    ]
                )
                .FailureCategory
        );

        execution.AffectedTagNames.Add("tag");
        var rejected = HmiWriteExecutionContract.Normalize(item, result, candidates);

        Assert.Equal(WorkerFailureCategories.ProtocolError, rejected.FailureCategory);
        Assert.Empty(rejected.HmiWriteExecution!.AffectedTagNames);
        Assert.True(HmiWriteExecutionContract.MayHaveMutated(rejected));
    }

    [Theory]
    [InlineData("""{"hmiWriteExecution":null}""", "hmi_update_tag", true)]
    [InlineData(
        """{"hmiWriteExecution":{"mutationState":"none","target":null,"affectedTagNames":[]}}""",
        "hmi_update_tag",
        true
    )]
    [InlineData(
        """{"hmiWriteExecution":{"mutationState":"none","target":null,"affectedTagNames":[]}}""",
        "hmi_get_tag",
        false
    )]
    [InlineData("""{"HmiWriteExecution":null}""", "hmi_update_tag", false)]
    [InlineData("""{"hmiWriteExecution":null,"hmiWriteExecution":null}""", "hmi_update_tag", false)]
    [InlineData(
        """{"hmiWriteExecution":{"mutationState":"none","MutationState":"none","target":null,"affectedTagNames":[]}}""",
        "hmi_update_tag",
        false
    )]
    [InlineData(
        """{"hmiWriteExecution":{"mutationState":"none","target":null}}""",
        "hmi_update_tag",
        false
    )]
    [InlineData(
        """{"hmiWriteExecution":{"mutationState":"none","target":null,"affectedTagNames":null}}""",
        "hmi_update_tag",
        false
    )]
    public void StrictWireEvidenceRejectsAmbiguousOrUnrelatedMembers(
        string json,
        string method,
        bool valid
    )
    {
        using var document = JsonDocument.Parse(json);
        if (valid)
            HmiWriteExecutionContract.ValidateEnvelope(document.RootElement, method);
        else
            Assert.Throws<JsonException>(() =>
                HmiWriteExecutionContract.ValidateEnvelope(document.RootElement, method)
            );
    }

    private static WorkerCallResult Failure(
        string category = WorkerFailureCategories.EngineeringRejected
    ) =>
        WorkerCallResult.Fail(category, "worker failure") with
        {
            DispatchState = WorkerDispatchState.Sent,
        };

    private static WorkerCallResult NoMutationUpdate(string? alarmKind = null)
    {
        var execution = RenameExecution();
        execution.MutationState = HmiWriteExecutionInfo.None;
        execution.Target!.Kind = alarmKind is null
            ? HmiWriteExecutionTargetInfo.Tag
            : HmiWriteExecutionTargetInfo.Alarm;
        execution.Target.AlarmKind = alarmKind;
        execution.Target.AttemptedName = null;
        execution.Target.ResultingName = null;
        return WorkerCallResult.Ok(
            """
            {"objectName":"Original","appliedProperties":[],"failedProperty":null,"cleanup":null,"cleanupMessage":null}
            """
        ) with
        {
            HmiWriteExecution = execution,
        };
    }

    private static HmiWriteOperationRequest UpdateTag() =>
        new()
        {
            Operation = "update_tag",
            HmiName = "panel",
            TagName = "original",
            NewName = "Renamed",
        };

    private static HmiWriteExecutionInfo RenameExecution() =>
        new()
        {
            MutationState = HmiWriteExecutionInfo.Possible,
            Target = new()
            {
                DeviceName = "Panel",
                SoftwareName = "Unified",
                Kind = HmiWriteExecutionTargetInfo.Tag,
                OriginalName = "Original",
                AttemptedName = "Renamed",
                ResultingName = "Observed",
            },
        };
}
