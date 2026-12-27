using TiaMcpServer.Contracts.Block;
using TiaMcpServer.Contracts.Plc;
using TiaMcpServer.Contracts.Safety;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.Plc;
using TiaMcpServer.Worker;
using Xunit;

namespace TiaMcpServer.Tests.Worker;

public sealed class PlcWriteExecutionContractTests
{
    [Fact]
    public void ExecutionMethodsAreExactlyThePublicPlcWritesAfterPatchResolution()
    {
        // patch_block_logic is resolved on the host and dispatched as update_block_logic.
        var expected = PlcOperationCatalog
            .WriteOperationNames.Where(name => name != "patch_block_logic")
            .OrderBy(name => name, StringComparer.Ordinal);

        Assert.Equal(
            expected,
            PlcWriteExecutionMethods.All.OrderBy(name => name, StringComparer.Ordinal)
        );
        Assert.All(PlcWriteExecutionMethods.All, method =>
            Assert.Equal(
                OperationCapability.ProjectMutation,
                OperationPolicyCatalog.GetCapability(method)
            )
        );
        Assert.False(PlcWriteExecutionMethods.Contains("list_tag_tables"));
        Assert.False(PlcWriteExecutionMethods.Contains(null));
    }

    [Theory]
    [InlineData("create_tag", "Tag")]
    [InlineData("update_tag", "Tag")]
    [InlineData("delete_tag", "Tag")]
    [InlineData("create_user_constant", "UserConstant")]
    [InlineData("update_user_constant", "UserConstant")]
    [InlineData("delete_user_constant", "UserConstant")]
    [InlineData("create_tag_table", "TagTable")]
    [InlineData("delete_tag_table", "TagTable")]
    [InlineData("create_block", "Block")]
    [InlineData("delete_block", "Block")]
    [InlineData("update_block_logic", "Block")]
    [InlineData("patch_block_logic", "Block")]
    [InlineData("create_block_group", "BlockGroup")]
    [InlineData("delete_block_group", "BlockGroup")]
    [InlineData("update_type_content", "Type")]
    [InlineData("create_type", "Type")]
    [InlineData("delete_type", "Type")]
    [InlineData("create_type_group", "TypeGroup")]
    [InlineData("delete_type_group", "TypeGroup")]
    public void EachPublicOperationRequiresItsOwnCanonicalTargetKind(string operation, string kind)
    {
        var result = WorkerCallResult.Ok("retained") with { PlcWriteExecution = Evidence(kind) };
        Assert.Same(
            result,
            PlcWriteExecutionContract.Normalize(new() { Operation = operation }, result)
        );

        var wrong = result with
        {
            PlcWriteExecution = Evidence(kind is "Type" or "TypeGroup" ? "Tag" : "Type"),
        };
        var rejected = PlcWriteExecutionContract.Normalize(new() { Operation = operation }, wrong);
        Assert.Equal(WorkerFailureCategories.ProtocolError, rejected.FailureCategory);
        Assert.Null(rejected.PlcWriteExecution!.Target);
        Assert.True(PlcWriteExecutionContract.MayHaveMutated(rejected));
    }

    [Fact]
    public void SuccessfulNoOpCanReportNoneWithCanonicalTarget()
    {
        var result = WorkerCallResult.Ok("unchanged") with
        {
            DispatchState = WorkerDispatchState.Sent,
            PlcWriteExecution = Evidence("Tag", PlcWriteMutationStates.None),
        };
        Assert.Same(result, PlcWriteExecutionContract.Normalize(result));
        Assert.False(PlcWriteExecutionContract.MayHaveMutated(result));
    }

    [Fact]
    public void NominalSuccessWithoutIdentityFailsWithoutPublishingItsPayload()
    {
        var original = WorkerCallResult.Ok("PRIVATE_MARKER") with
        {
            DispatchState = WorkerDispatchState.Sent,
        };
        var result = PlcWriteExecutionContract.Normalize(original);
        Assert.False(result.Success);
        Assert.Equal(WorkerFailureCategories.ProtocolError, result.FailureCategory);
        Assert.Empty(result.Payload);
        Assert.DoesNotContain("PRIVATE_MARKER", result.Error);
        Assert.Equal(WorkerDispatchState.Sent, result.DispatchState);
        Assert.True(result.IsPostOperationFailure);
        Assert.True(PlcWriteExecutionContract.MayHaveMutated(result));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PossibleOrUnknownFailureCannotBeTreatedAsNoChangeFromItsCategory(
        bool reportedPossible
    )
    {
        var result = WorkerCallResult.Fail(
            WorkerFailureCategories.StateChanged,
            "refused after possible work"
        ) with
        {
            DispatchState = WorkerDispatchState.Sent,
            PlcWriteExecution = reportedPossible ? Evidence("Tag") : null,
        };
        Assert.Same(result, PlcWriteExecutionContract.Normalize(result));
        Assert.True(PlcWriteExecutionContract.MayHaveMutated(result));
    }

    [Fact]
    public void ConfirmedPreflightFailureIsNotSentAndDoesNotMutate()
    {
        var target = Target("Block");
        var result = PlcWriteExecutionContract.PreparationFailure(
            WorkerFailureCategories.StateChanged,
            "stale",
            target
        );
        Assert.False(result.Success);
        Assert.Equal(WorkerDispatchState.NotSent, result.DispatchState);
        Assert.Same(target, result.PlcWriteExecution!.Target);
        Assert.Equal(PlcWriteMutationStates.None, result.PlcWriteExecution.MutationState);
        Assert.False(PlcWriteExecutionContract.MayHaveMutated(result));
    }

    [Theory]
    [InlineData(WorkerFailureCategories.StateChanged)]
    [InlineData(WorkerFailureCategories.TargetNotFound)]
    [InlineData(WorkerFailureCategories.ValidationError)]
    public void SentBlockPreflightNonePreservesItsFailureWithoutAnImportOutcome(string category)
    {
        var original = WorkerCallResult.Fail(
            category,
            "preflight refusal",
            new[] { "retained warning" }
        ) with
        {
            DispatchState = WorkerDispatchState.Sent,
            PlcWriteExecution = Evidence("Block", PlcWriteMutationStates.None),
        };
        var result = OpennessWorkerClient.NormalizeBlockImportOutcome(
            original,
            SourceFormatNames.Xml
        );
        Assert.Same(original, result);
        Assert.Equal(category, result.FailureCategory);
        Assert.Null(result.BlockImportOutcome);
        Assert.Equal("retained warning", Assert.Single(result.Warnings));
        Assert.False(PlcWriteExecutionContract.MayHaveMutated(result));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SentPossibleBlockMutationStillRequiresValidImportOutcome(bool malformed)
    {
        var original = WorkerCallResult.Fail(
            WorkerFailureCategories.StateChanged,
            "PRIVATE_MARKER"
        ) with
        {
            DispatchState = WorkerDispatchState.Sent,
            PlcWriteExecution = Evidence("Block"),
            BlockImportOutcome = malformed ? new() { ImportStage = "invalid" } : null,
        };
        var result = OpennessWorkerClient.NormalizeBlockImportOutcome(
            original,
            SourceFormatNames.Xml
        );
        Assert.Equal(WorkerFailureCategories.ProtocolError, result.FailureCategory);
        Assert.DoesNotContain("PRIVATE_MARKER", result.Error);
        Assert.Null(result.BlockImportOutcome!.TargetMutationCommitted);
        Assert.Equal(WorkerDispatchState.Sent, result.DispatchState);
        Assert.True(PlcWriteExecutionContract.MayHaveMutated(result));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NoneCannotOverrideKnownTargetCommitEvenWithContradictoryNotSent(bool notSent)
    {
        var original = WorkerCallResult.Fail(
            WorkerFailureCategories.StateChanged,
            "contradictory"
        ) with
        {
            DispatchState = notSent ? WorkerDispatchState.NotSent : WorkerDispatchState.Sent,
            PlcWriteExecution = Evidence("Block", PlcWriteMutationStates.None),
            BlockImportOutcome = new() { TargetMutationCommitted = true },
        };
        var result = OpennessWorkerClient.NormalizeBlockImportOutcome(
            original,
            SourceFormatNames.Xml
        );
        Assert.Equal(WorkerFailureCategories.ProtocolError, result.FailureCategory);
        Assert.Null(result.PlcWriteExecution!.Target);
        Assert.Equal(PlcWriteMutationStates.Possible, result.PlcWriteExecution.MutationState);
        Assert.True(PlcWriteExecutionContract.MayHaveMutated(result));
    }

    [Theory]
    [InlineData("bad-state")]
    [InlineData("bad-kind")]
    [InlineData("missing-owner")]
    [InlineData("wrong-owner-path")]
    [InlineData("wrong-root")]
    [InlineData("missing-member")]
    [InlineData("empty-segment")]
    [InlineData("contradictory-name")]
    public void InvalidTypedEvidenceDiscardsItsTargetAndRemainsPossible(string fault)
    {
        var evidence = Evidence("Block", PlcWriteMutationStates.None);
        switch (fault)
        {
            case "bad-state":
                evidence.MutationState = "unknown";
                break;
            case "bad-kind":
                evidence.Target!.Kind = "Unknown";
                break;
            case "missing-owner":
                evidence.Target!.DeviceName = "";
                break;
            case "wrong-owner-path":
                evidence.Target!.BlockPath = "Other/Blocks/Main";
                break;
            case "wrong-root":
                evidence.Target!.BlockPath = "PLC/Types/Main";
                break;
            case "missing-member":
                evidence.Target!.BlockPath = "PLC/Blocks";
                break;
            case "empty-segment":
                evidence.Target!.BlockPath = "PLC/Blocks//Main";
                break;
            case "contradictory-name":
                evidence.Target!.Name = "PRIVATE_MARKER";
                break;
        }
        var result = PlcWriteExecutionContract.Normalize(
            WorkerCallResult.Fail(WorkerFailureCategories.StateChanged, "old") with
            {
                DispatchState = WorkerDispatchState.Sent,
                PlcWriteExecution = evidence,
            }
        );
        Assert.Equal(WorkerFailureCategories.ProtocolError, result.FailureCategory);
        Assert.Null(result.PlcWriteExecution!.Target);
        Assert.DoesNotContain("PRIVATE_MARKER", result.Error);
        Assert.True(PlcWriteExecutionContract.MayHaveMutated(result));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Folder")]
    [InlineData("/Folder/")]
    [InlineData("/Folder//Nested")]
    public void TagTargetsRequireCanonicalFolderPlacement(string? folder)
    {
        var execution = Evidence("Tag");
        execution.Target!.FolderPath = folder;
        var result = PlcWriteExecutionContract.Normalize(
            WorkerCallResult.Ok("unused") with
            {
                PlcWriteExecution = execution,
            }
        );
        Assert.Equal(WorkerFailureCategories.ProtocolError, result.FailureCategory);
    }

    [Theory]
    [InlineData("Block", "Area/PLC", "Area/PLC/Blocks/Nested/Main")]
    [InlineData("BlockGroup", "PLC", "PLC/Units/Unit/Blocks/Nested/Main")]
    [InlineData("Type", "PLC", "PLC/Units/Unit/Types/Nested/Main")]
    public void CanonicalOwnerPrefixAndUnitPlacementAreRetained(
        string kind,
        string plc,
        string path
    )
    {
        var execution = Evidence(kind);
        execution.Target!.PlcName = plc;
        if (kind == "Type")
            execution.Target.TypePath = path;
        else
            execution.Target.BlockPath = path;
        var result = WorkerCallResult.Ok("retained") with { PlcWriteExecution = execution };
        Assert.Same(result, PlcWriteExecutionContract.Normalize(result));
    }

    [Theory]
    [InlineData("Type", "A/B", "P%2FL/Units/U%2F1/Types/G%2FH/A%2FB", true)]
    [InlineData("Type", "A/B", "P%2FL/Types/ G%2FH /A%2FB", true)]
    [InlineData("Type", "A/B", "P%2FL/Types/ /A%2FB", false)]
    [InlineData("TypeGroup", "A%2FB", "P%2FL/Types/A%252FB", true)]
    [InlineData("Type", "A/B", "P%2FL/Types/A/B", false)]
    [InlineData("Type", "A%2FB", "P%2FL/Types/A%2FB", false)]
    [InlineData("TypeGroup", "A", "P/L/Types/A", false)]
    [InlineData("Type", "A", "P%2FL/A", false)]
    [InlineData("Type", "A", "P%2FL/Types//A", false)]
    [InlineData("Type", "A", "P%2FL/types/A", false)]
    public void TypeEvidenceRequiresACanonicalPathAndRawNames(
        string kind,
        string name,
        string path,
        bool valid
    )
    {
        var execution = Evidence(kind);
        execution.Target!.PlcName = "P/L";
        execution.Target.Name = name;
        execution.Target.TypePath = path;
        var result = WorkerCallResult.Ok("retained") with { PlcWriteExecution = execution };
        var normalized = PlcWriteExecutionContract.Normalize(result);
        if (valid)
            Assert.Same(result, normalized);
        else
            Assert.Equal(WorkerFailureCategories.ProtocolError, normalized.FailureCategory);
    }

    [Theory]
    [InlineData("Block", "PLC/Blocks/./../Main")]
    [InlineData("BlockGroup", "PLC/Blocks/Group\\Name")]
    [InlineData("Type", "PLC/Types/./Group\\Name/Main")]
    public void LogicalObjectNamesAreNotSubjectToFilesystemSegmentRules(string kind, string path)
    {
        var execution = Evidence(kind);
        execution.Target!.Name = path[(path.LastIndexOf('/') + 1)..];
        if (kind == "Type")
            execution.Target.TypePath = path;
        else
            execution.Target.BlockPath = path;
        var result = WorkerCallResult.Ok("retained") with { PlcWriteExecution = execution };
        Assert.Same(result, PlcWriteExecutionContract.Normalize(result));
    }

    [Fact]
    public void LogicalTagFolderNamesAreNotFilesystemTraversal()
    {
        var execution = Evidence("Tag");
        execution.Target!.FolderPath = "/./../Group\\Name";
        var result = WorkerCallResult.Ok("retained") with { PlcWriteExecution = execution };
        Assert.Same(result, PlcWriteExecutionContract.Normalize(result));
    }

    [Theory]
    [InlineData("Block")]
    [InlineData("BlockGroup")]
    [InlineData("Type")]
    public void PathTargetWithoutItsApplicableNameIsRejected(string kind)
    {
        var execution = Evidence(kind);
        execution.Target!.Name = null;
        var result = PlcWriteExecutionContract.Normalize(
            WorkerCallResult.Ok("untrusted") with
            {
                PlcWriteExecution = execution,
            }
        );
        Assert.Equal(WorkerFailureCategories.ProtocolError, result.FailureCategory);
        Assert.Null(result.PlcWriteExecution!.Target);
        Assert.True(PlcWriteExecutionContract.MayHaveMutated(result));
    }

    [Fact]
    public void TagTableCannotCarryAnInapplicableMemberName()
    {
        var execution = Evidence("TagTable");
        execution.Target!.Name = "PRIVATE_MARKER";
        var result = PlcWriteExecutionContract.Normalize(
            WorkerCallResult.Ok("untrusted") with
            {
                PlcWriteExecution = execution,
            }
        );
        Assert.Equal(WorkerFailureCategories.ProtocolError, result.FailureCategory);
        Assert.Null(result.PlcWriteExecution!.Target);
    }

    [Fact]
    public void FailedTagUpdateEvidenceIsRetained()
    {
        var evidence = Evidence("Tag");
        evidence.TagUpdate = TagUpdate();

        var result = NormalizeTagUpdate(evidence, success: false);

        Assert.Equal(WorkerFailureCategories.EngineeringRejected, result.FailureCategory);
        Assert.Same(evidence.TagUpdate, result.PlcWriteExecution!.TagUpdate);
    }

    [Theory]
    [InlineData("success")]
    [InlineData("no-mutation")]
    [InlineData("wrong-kind")]
    [InlineData("missing-name")]
    [InlineData("missing-state")]
    public void ContradictoryTagUpdateEvidenceIsRejected(string fault)
    {
        var evidence = Evidence(
            fault == "wrong-kind" ? "UserConstant" : "Tag",
            fault == "no-mutation" ? PlcWriteMutationStates.None : PlcWriteMutationStates.Possible
        );
        evidence.TagUpdate = TagUpdate();
        if (fault == "missing-name")
            evidence.TagUpdate.Observed.Name = "";
        if (fault == "missing-state")
            evidence.TagUpdate.Before = null!;

        var result = NormalizeTagUpdate(evidence, success: fault == "success");

        Assert.Equal(WorkerFailureCategories.ProtocolError, result.FailureCategory);
        Assert.Null(result.PlcWriteExecution!.TagUpdate);
        Assert.True(PlcWriteExecutionContract.MayHaveMutated(result));
    }

    private static WorkerCallResult NormalizeTagUpdate(
        PlcWriteExecutionInfo evidence,
        bool success
    ) =>
        PlcWriteExecutionContract.Normalize(
            new PlcOperationRequest { OperationId = "tag", Operation = "update_tag" },
            (
                success
                    ? WorkerCallResult.Ok("{}")
                    : WorkerCallResult.Fail(WorkerFailureCategories.EngineeringRejected, "rejected")
            ) with
            {
                DispatchState = WorkerDispatchState.Sent,
                PlcWriteExecution = evidence,
            }
        );

    private static PlcTagUpdateEvidenceInfo TagUpdate() =>
        new()
        {
            Before = new() { Name = "Main", DataTypeName = "Bool" },
            Observed = new() { Name = "Renamed", DataTypeName = "Bool" },
        };

    private static PlcWriteExecutionInfo Evidence(
        string kind,
        string state = PlcWriteMutationStates.Possible
    ) => new() { Target = Target(kind), MutationState = state };

    private static PlcWriteExecutionTargetInfo Target(string kind) =>
        new()
        {
            Kind = kind,
            DeviceName = "Device",
            PlcName = "PLC",
            FolderPath = kind is "Tag" or "UserConstant" or "TagTable" ? "/" : null,
            TableName = kind is "Tag" or "UserConstant" or "TagTable" ? "Table" : null,
            Name = kind == "TagTable" ? null : "Main",
            BlockPath = kind is "Block" or "BlockGroup" ? "PLC/Blocks/Main" : null,
            TypePath = kind is "Type" or "TypeGroup" ? "PLC/Types/Main" : null,
        };
}
