using System.Text.Json;
using TiaMcpServer.Contracts.Block;
using TiaMcpServer.Contracts.Json;
using TiaMcpServer.Contracts.Plc;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.Json;
using TiaMcpServer.OperationBatches;
using TiaMcpServer.Plc;
using TiaMcpServer.Worker;
using Xunit;

namespace TiaMcpServer.Tests.Plc;

public class PlcWritePayloadContractTests
{
    private static PlcOperationRequest Op(string operation, string? format = null) =>
        new()
        {
            OperationId = "w",
            Operation = operation,
            Format = format,
        };

    private static BlockImportOutcomeInfo Outcome() =>
        new()
        {
            ImportStage = "completed",
            ImportResultState = "succeeded",
            TargetMutationCommitted = true,
            CompileStage = "completed",
            FinalReadStage = "completed",
            TargetPresent = true,
            ContentRelation = "unverified",
            TemporarySourceState = "not_applicable",
        };

    [Fact]
    public void TagMutationDecodesTyped()
    {
        var payload = WorkerJson.SerializePayload(
            new TagMutationResultInfo
            {
                Operation = "create_tag",
                ProjectPath = null,
                PlcName = "PLC_1",
                TableName = "Inputs",
                TagName = "Start",
            }
        );

        var item = PlcPayloadContract.ProjectWrite(
            Op("create_tag"),
            WorkerCallResult.Ok(payload, new[] { "w" })
        );

        Assert.Equal(OperationBatchStatus.Succeeded, item.Status);
        var result = item.Result!.Value;
        Assert.Equal("PLC_1", result.GetProperty("plcName").GetString());
        Assert.Equal("Start", result.GetProperty("tagName").GetString());
        Assert.Equal(JsonValueKind.Null, result.GetProperty("userConstantName").ValueKind);
        Assert.Equal("w", Assert.Single(item.Warnings));
    }

    [Fact]
    public void TagMutationResult_WithTagState_RoundTrips()
    {
        var result = new TagMutationResultInfo
        {
            Operation = "update_tag",
            Before = new PlcTagStateInfo
            {
                Name = "Start",
                DataTypeName = "Byte",
                LogicalAddress = "%MB10",
                ExternalAccessible = false,
                ExternalVisible = false,
                ExternalWritable = false,
            },
            Observed = new PlcTagStateInfo
            {
                Name = "StartWord",
                DataTypeName = "Word",
                LogicalAddress = "%MW10",
                ExternalAccessible = true,
                ExternalVisible = false,
                ExternalWritable = true,
            },
        };
        var payload = WorkerJson.SerializePayload(result);

        var decoded = CanonicalJson.DeserializeWorkerPayload<TagMutationResultInfo>(payload);

        Assert.Equal(result.Operation, decoded.Operation);
        Assert.Equal(
            WorkerJson.SerializePayload(result.Before),
            WorkerJson.SerializePayload(decoded.Before)
        );
        Assert.Equal(
            WorkerJson.SerializePayload(result.Observed),
            WorkerJson.SerializePayload(decoded.Observed)
        );
    }

    [Fact]
    public void TagMutationResult_NullTagState_IsOmitted()
    {
        var payload = WorkerJson.SerializePayload(
            new TagMutationResultInfo { Operation = "create_tag" }
        );
        using var document = JsonDocument.Parse(payload);

        Assert.False(document.RootElement.TryGetProperty("before", out _));
        Assert.False(document.RootElement.TryGetProperty("observed", out _));
        Assert.False(document.RootElement.TryGetProperty("readBackError", out _));
    }

    [Fact]
    public void TagState_NullFlag_IsOmitted()
    {
        var payload = WorkerJson.SerializePayload(new PlcTagStateInfo { ExternalWritable = false });
        using var document = JsonDocument.Parse(payload);

        Assert.False(document.RootElement.TryGetProperty("externalAccessible", out _));
        Assert.False(document.RootElement.TryGetProperty("externalVisible", out _));
        Assert.False(document.RootElement.GetProperty("externalWritable").GetBoolean());
        var decoded = CanonicalJson.DeserializeWorkerPayload<PlcTagStateInfo>(payload);
        Assert.Null(decoded.ExternalAccessible);
        Assert.Null(decoded.ExternalVisible);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void UpdateTagPayloadWithoutStateOrError_IsProtocolError(string? error) =>
        AssertTagPayloadProtocolError(
            "update_tag",
            new TagMutationResultInfo { Operation = "update_tag", ReadBackError = error }
        );

    [Fact]
    public void UpdateTagPayloadWithBothStatesAndError_IsProtocolError() =>
        AssertTagPayloadProtocolError(
            "update_tag",
            new TagMutationResultInfo
            {
                Operation = "update_tag",
                Before = TagState(),
                Observed = TagState(),
                ReadBackError = "unexpected error",
            }
        );

    [Fact]
    public void OtherTagOperationPayloadWithState_IsProtocolError() =>
        AssertTagPayloadProtocolError(
            "create_tag",
            new TagMutationResultInfo { Operation = "create_tag", Observed = TagState() }
        );

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void UpdateTagItemResult_OmitsTagState(bool readBackFailed)
    {
        var result = ProjectTag(
            "update_tag",
            new TagMutationResultInfo
            {
                Operation = "update_tag",
                TagName = "Start",
                Before = TagState(),
                Observed = readBackFailed ? null : TagState(),
                ReadBackError = readBackFailed ? "scripted read-back failure" : null,
            }
        );

        Assert.Equal(OperationBatchStatus.Succeeded, result.Status);
        var itemResult = result.Result!.Value;
        Assert.False(itemResult.TryGetProperty("before", out _));
        Assert.False(itemResult.TryGetProperty("observed", out _));
        Assert.False(itemResult.TryGetProperty("readBackError", out _));
        Assert.Equal("Start", itemResult.GetProperty("tagName").GetString());
    }

    [Theory]
    [InlineData("create_tag", "\"Start\"", "null")]
    [InlineData("update_user_constant", "null", "\"Start\"")]
    public void OtherTagOperationResults_AreUnchanged(
        string operation,
        string tagName,
        string constantName
    )
    {
        var result = ProjectTag(
            operation,
            new TagMutationResultInfo
            {
                Operation = operation,
                PlcName = "PLC_1",
                TableName = "Inputs",
                TagName = tagName == "null" ? null : "Start",
                UserConstantName = constantName == "null" ? null : "Start",
            }
        );

        Assert.Equal(OperationBatchStatus.Succeeded, result.Status);
        Assert.Equal(
            $$"""{"folderPath":"/","operation":"{{operation}}","plcName":"PLC_1","projectPath":null,"success":true,"tableName":"Inputs","tagName":{{tagName}},"userConstantName":{{constantName}}}""",
            result.Result!.Value.GetRawText()
        );
    }

    private static StructuredOperationItem ProjectTag(
        string operation,
        TagMutationResultInfo result
    ) =>
        PlcPayloadContract.ProjectWrite(
            Op(operation),
            WorkerCallResult.Ok(WorkerJson.SerializePayload(result)),
            _ => { }
        );

    private static void AssertTagPayloadProtocolError(
        string operation,
        TagMutationResultInfo result
    )
    {
        var item = ProjectTag(operation, result);
        Assert.Equal(OperationBatchStatus.Failed, item.Status);
        Assert.Equal(WorkerFailureCategories.ProtocolError, item.Failure!.Category);
        Assert.Null(item.Result);
    }

    private static PlcTagStateInfo TagState() =>
        new()
        {
            Name = "Start",
            DataTypeName = "Bool",
            LogicalAddress = "%I0.0",
        };

    [Theory]
    [InlineData("create_block")]
    [InlineData("delete_block_group")]
    public void BlockMutationDecodesTyped(string operation)
    {
        var payload = WorkerJson.SerializePayload(
            new BlockMutationResultInfo
            {
                Operation = operation,
                PlcName = "PLC_1",
                BlockPath = "PLC_1/Blocks/B",
            }
        );

        var item = PlcPayloadContract.ProjectWrite(Op(operation), WorkerCallResult.Ok(payload));

        Assert.Equal(OperationBatchStatus.Succeeded, item.Status);
        Assert.Equal("PLC_1/Blocks/B", item.Result!.Value.GetProperty("blockPath").GetString());
    }

    [Fact]
    public void CreateBlockCarriesNumberAndObEventClass()
    {
        var payload = WorkerJson.SerializePayload(
            new BlockMutationResultInfo
            {
                Operation = "create_block",
                PlcName = "PLC_1",
                BlockPath = "PLC_1/Blocks/Cyclic",
                BlockType = "OB",
                Language = "SCL",
                Number = 123,
                ObEventClass = "CyclicInterrupt",
            }
        );

        var item = PlcPayloadContract.ProjectWrite(
            Op("create_block"),
            WorkerCallResult.Ok(payload)
        );

        Assert.Equal(OperationBatchStatus.Succeeded, item.Status);
        Assert.Equal(123, item.Result!.Value.GetProperty("number").GetInt32());
        Assert.Equal("CyclicInterrupt", item.Result.Value.GetProperty("obEventClass").GetString());
    }

    [Fact]
    public void DeleteBlockWithNullNumberDecodes()
    {
        var payload = WorkerJson.SerializePayload(
            new BlockMutationResultInfo
            {
                Operation = "delete_block",
                PlcName = "PLC_1",
                BlockPath = "PLC_1/Blocks/B",
            }
        );
        Assert.Contains("\"number\":null", payload);

        var item = PlcPayloadContract.ProjectWrite(
            Op("delete_block"),
            WorkerCallResult.Ok(payload)
        );

        Assert.Equal(OperationBatchStatus.Succeeded, item.Status);
        Assert.Equal(JsonValueKind.Null, item.Result!.Value.GetProperty("number").ValueKind);
        Assert.Equal(JsonValueKind.Null, item.Result.Value.GetProperty("obEventClass").ValueKind);
    }

    [Theory]
    [InlineData("update_type_content", true)]
    [InlineData("create_type", false)]
    public void TypeImportDecodesTyped(string operation, bool projectNodeRemoved)
    {
        var payload = WorkerJson.SerializePayload(
            new PlcTypeImportResultInfo
            {
                Operation = operation,
                TypePath = "PLC_1/Types/T",
                TypeName = "T",
                Format = "source",
                ProjectNodeRemoved = projectNodeRemoved,
                GeneratedObjectCount = 1,
            }
        );

        var item = PlcPayloadContract.ProjectWrite(
            Op(operation),
            WorkerCallResult.Ok(payload) with
            {
                BlockImportOutcome = Outcome(),
            }
        );

        Assert.Equal(OperationBatchStatus.Succeeded, item.Status);
        var json = item.Result!.Value;
        Assert.Equal(operation, json.GetProperty("operation").GetString());
        Assert.Equal(1, json.GetProperty("generatedObjectCount").GetInt32());
        Assert.Equal("T", json.GetProperty("typeName").GetString());
        Assert.Equal(projectNodeRemoved, json.GetProperty("projectNodeRemoved").GetBoolean());
        Assert.Equal(
            "completed",
            json.GetProperty("importOutcome").GetProperty("importStage").GetString()
        );
    }

    [Theory]
    [InlineData("update_type_content")]
    [InlineData("create_type")]
    public void TypeImportSuccessWithoutOutcomeIsProtocolError(string operation)
    {
        var payload = WorkerJson.SerializePayload(
            new PlcTypeImportResultInfo
            {
                Operation = operation,
                TypePath = "PLC_1/Types/T",
                TypeName = "T",
                Format = "source",
                ProjectNodeRemoved = true,
                GeneratedObjectCount = 1,
            }
        );

        var item = PlcPayloadContract.ProjectWrite(
            Op(operation),
            WorkerCallResult.Ok(payload),
            _ => { }
        );

        Assert.Equal(OperationBatchStatus.Failed, item.Status);
        Assert.Equal(WorkerFailureCategories.ProtocolError, item.Failure!.Category);
    }

    [Theory]
    [InlineData("delete_type")]
    [InlineData("create_type_group")]
    [InlineData("delete_type_group")]
    public void TypeMutationDecodesTyped(string operation)
    {
        var payload = WorkerJson.SerializePayload(
            new PlcTypeMutationResultInfo
            {
                Success = true,
                Operation = operation,
                PlcName = "PLC_1",
                TypePath = "PLC_1/Types/T",
                TypeName = "T",
            }
        );

        var item = PlcPayloadContract.ProjectWrite(Op(operation), WorkerCallResult.Ok(payload));

        Assert.Equal(OperationBatchStatus.Succeeded, item.Status);
        var json = item.Result!.Value;
        Assert.Equal(operation, json.GetProperty("operation").GetString());
        Assert.Equal("PLC_1/Types/T", json.GetProperty("typePath").GetString());
        Assert.Equal("T", json.GetProperty("typeName").GetString());
        Assert.Equal("PLC_1", json.GetProperty("plcName").GetString());
    }

    [Fact]
    public void TypeImportFailureExposesOutcome()
    {
        var failed = WorkerCallResult.Fail(
            WorkerFailureCategories.PostconditionFailed,
            "Block update verification did not complete."
        ) with
        {
            BlockImportOutcome = Outcome(),
        };

        var item = PlcPayloadContract.ProjectWrite(Op("update_type_content"), failed);

        Assert.Equal(OperationBatchStatus.Failed, item.Status);
        Assert.Equal(WorkerFailureCategories.PostconditionFailed, item.Failure!.Category);
        Assert.Equal(Outcome(), item.Failure.BlockImportOutcome);
    }

    [Theory]
    [InlineData("create_tag", """{"success":true,"operation":"create_tag","secret":"leak-me"}""")]
    [InlineData("create_tag", """{"success":true,"operation":"create_tag"}""")]
    [InlineData("create_tag", "not json leak-me")]
    [InlineData(
        "create_tag",
        """{"\uD800":"leak-me","folderPath":"/","operation":"create_tag","plcName":"P","projectPath":null,"success":true,"tableName":"T","tagName":"Tag","userConstantName":null}"""
    )]
    [InlineData("create_block", """{"success":true,"operation":"create_block"}""")]
    [InlineData(
        "create_block",
        """{"success":true,"operation":"create_block","projectPath":null,"plcName":"P","blockPath":"P/B","blockType":"OB","language":"SCL","obEventClass":"ProgramCycle"}"""
    )]
    [InlineData("update_type_content", """{"success":true}""")]
    [InlineData("create_type", """{"success":true,"secret":"leak-me"}""")]
    [InlineData("delete_type", """{"success":true,"secret":"leak-me"}""")]
    public void MissingMemberIsProtocolErrorWithoutEcho(string operation, string payload)
    {
        var diagnostics = new List<string>();

        var item = PlcPayloadContract.ProjectWrite(
            Op(operation),
            WorkerCallResult.Ok(payload) with
            {
                BlockImportOutcome = operation == "create_type" ? Outcome() : null,
            },
            diagnostics.Add
        );

        Assert.Equal(OperationBatchStatus.Failed, item.Status);
        Assert.Null(item.Result);
        Assert.Equal(WorkerFailureCategories.ProtocolError, item.Failure!.Category);
        Assert.DoesNotContain("leak-me", item.Failure.Message);
        Assert.DoesNotContain(diagnostics, line => line.Contains("leak-me"));
        Assert.Single(diagnostics);
    }

    [Fact]
    public void BlockImportSuccessCarriesOutcome()
    {
        var result = WorkerCallResult.Ok("Import succeeded.") with
        {
            BlockImportOutcome = Outcome(),
        };

        var item = PlcPayloadContract.ProjectWrite(Op("update_block_logic", "source"), result);

        Assert.Equal(OperationBatchStatus.Succeeded, item.Status);
        var json = item.Result!.Value;
        Assert.Equal("source", json.GetProperty("format").GetString());
        Assert.Equal(
            "completed",
            json.GetProperty("importOutcome").GetProperty("importStage").GetString()
        );
        Assert.DoesNotContain("Import succeeded", json.GetRawText());
    }

    [Fact]
    public void BlockImportSuccessWithoutOutcomeIsProtocolError()
    {
        var item = PlcPayloadContract.ProjectWrite(
            Op("update_block_logic"),
            WorkerCallResult.Ok("Import succeeded."),
            _ => { }
        );

        Assert.Equal(OperationBatchStatus.Failed, item.Status);
        Assert.Equal(WorkerFailureCategories.ProtocolError, item.Failure!.Category);
    }

    [Fact]
    public void FailureKeepsCategoryAndOutcome()
    {
        var failed = WorkerCallResult.Fail(
            WorkerFailureCategories.StateChanged,
            "hash changed"
        ) with
        {
            BlockImportOutcome = Outcome(),
        };

        var item = PlcPayloadContract.ProjectWrite(Op("update_block_logic"), failed);

        Assert.Equal(OperationBatchStatus.Failed, item.Status);
        Assert.Equal(WorkerFailureCategories.StateChanged, item.Failure!.Category);
        Assert.Equal("hash changed", item.Failure.Message);
        Assert.Equal(Outcome(), item.Failure.BlockImportOutcome);
    }

    [Fact]
    public void FailureWithoutOutcomeOmitsTheMember()
    {
        var item = PlcPayloadContract.ProjectWrite(
            Op("create_tag"),
            WorkerCallResult.Fail(WorkerFailureCategories.TargetNotFound, "no table")
        );

        Assert.Null(item.Failure!.BlockImportOutcome);
        Assert.DoesNotContain(
            "blockImportOutcome",
            JsonSerializer.Serialize(
                item.Failure,
                new JsonSerializerOptions(JsonSerializerDefaults.Web)
            )
        );
    }

    [Fact]
    public void ReadOperationIsRejectedByTheWriteProjection()
    {
        var item = PlcPayloadContract.ProjectWrite(
            Op("get_block_content"),
            WorkerCallResult.Ok("x"),
            _ => { }
        );

        Assert.Equal(WorkerFailureCategories.ProtocolError, item.Failure!.Category);
    }
}
