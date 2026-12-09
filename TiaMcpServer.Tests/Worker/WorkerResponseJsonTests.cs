using System.Text.Json;
using TiaMcpServer.Contracts.Block;
using TiaMcpServer.Contracts.Json;
using TiaMcpServer.Contracts.Network;
using TiaMcpServer.Contracts.Plc;
using TiaMcpServer.Contracts.Worker;
using Xunit;

namespace TiaMcpServer.Tests.Worker;

public class WorkerResponseJsonTests
{
    private static readonly JsonSerializerOptions JsonOptions = WorkerJson.Envelope;

    [Fact]
    public void NetworkExecution_RoundTripsAndDistinguishesConditionalEnvelopeFromNullableMembers()
    {
        var response = new WorkerResponse
        {
            Success = false,
            NetworkWriteExecution = new()
            {
                MutationState = NetworkWriteExecutionInfo.Possible,
                Target = new()
                {
                    Kind = NetworkWriteExecutionTargetInfo.Subnet,
                    SubnetId = "Subnet#1",
                },
            },
        };
        var json = JsonSerializer.Serialize(response, JsonOptions);
        using var document = JsonDocument.Parse(json);
        var target = document
            .RootElement.GetProperty("networkWriteExecution")
            .GetProperty("target");
        Assert.Equal(JsonValueKind.Null, target.GetProperty("deviceName").ValueKind);
        Assert.Equal(JsonValueKind.Null, target.GetProperty("nodeId").ValueKind);
        Assert.Equal(JsonValueKind.Null, target.GetProperty("interfacePath").ValueKind);
        var restored = JsonSerializer.Deserialize<WorkerResponse>(json, JsonOptions)!;
        Assert.Equal("Subnet#1", restored.NetworkWriteExecution!.Target!.SubnetId);
        Assert.Equal(
            NetworkWriteExecutionInfo.Possible,
            restored.NetworkWriteExecution.MutationState
        );

        response.NetworkWriteExecution!.Target = null;
        using var withoutTarget = JsonDocument.Parse(
            JsonSerializer.Serialize(response, JsonOptions)
        );
        Assert.Equal(
            JsonValueKind.Null,
            withoutTarget
                .RootElement.GetProperty("networkWriteExecution")
                .GetProperty("target")
                .ValueKind
        );
        response.NetworkWriteExecution = null;
        Assert.DoesNotContain(
            "networkWriteExecution",
            JsonSerializer.Serialize(response, JsonOptions)
        );
    }

    [Fact]
    public void PlcExecution_RoundTripsAndWritesRequiredNullableMembersInsideEnvelope()
    {
        var response = new WorkerResponse
        {
            Success = false,
            PlcWriteExecution = new()
            {
                MutationState = PlcWriteMutationStates.Possible,
                Target = new()
                {
                    Kind = "Block",
                    DeviceName = "Device",
                    PlcName = "PLC",
                    Name = "Main",
                    BlockPath = "PLC/Blocks/Main",
                },
            },
        };
        var json = JsonSerializer.Serialize(response, JsonOptions);
        using var document = JsonDocument.Parse(json);
        var target = document.RootElement.GetProperty("plcWriteExecution").GetProperty("target");
        Assert.Equal(JsonValueKind.Null, target.GetProperty("folderPath").ValueKind);
        Assert.Equal(JsonValueKind.Null, target.GetProperty("tableName").ValueKind);
        Assert.Equal(JsonValueKind.Null, target.GetProperty("typePath").ValueKind);
        var restored = JsonSerializer.Deserialize<WorkerResponse>(json, JsonOptions)!;
        Assert.Equal("PLC/Blocks/Main", restored.PlcWriteExecution!.Target!.BlockPath);
        Assert.Equal(PlcWriteMutationStates.Possible, restored.PlcWriteExecution.MutationState);
        Assert.DoesNotContain(
            "plcWriteExecution",
            JsonSerializer.Serialize(new WorkerResponse { Success = true }, JsonOptions)
        );
    }

    [Fact]
    public void PlcExecution_ExplicitNullTargetSurvivesEnvelopeNullOmission()
    {
        var json = JsonSerializer.Serialize(
            new WorkerResponse
            {
                Success = false,
                PlcWriteExecution = new() { MutationState = PlcWriteMutationStates.None },
            },
            JsonOptions
        );
        using var document = JsonDocument.Parse(json);
        Assert.Equal(
            JsonValueKind.Null,
            document.RootElement.GetProperty("plcWriteExecution").GetProperty("target").ValueKind
        );
    }

    [Fact]
    public void ConfigureNetworkDeviceOutcome_RoundTripsOnFailedResponseAndOmittedOtherwise()
    {
        var response = new WorkerResponse
        {
            Success = false,
            Error = "rejected",
            FailureCategory = WorkerFailureCategories.EngineeringRejected,
            ConfigureNetworkDeviceOutcome = new ConfigureNetworkDeviceResultInfo
            {
                DeviceName = "PLC_1",
                AppliedSettings = { ["Address"] = "10.0.0.1" },
            },
        };
        var json = JsonSerializer.Serialize(response, JsonOptions);
        var restored = JsonSerializer.Deserialize<WorkerResponse>(json, JsonOptions)!;

        Assert.Equal("PLC_1", restored.ConfigureNetworkDeviceOutcome!.DeviceName);
        Assert.Equal(
            "10.0.0.1",
            Assert.Single(restored.ConfigureNetworkDeviceOutcome.AppliedSettings).Value
        );
        Assert.Equal(WorkerFailureCategories.EngineeringRejected, restored.FailureCategory);
        Assert.DoesNotContain(
            "configureNetworkDeviceOutcome",
            JsonSerializer.Serialize(new WorkerResponse { Success = true }, JsonOptions)
        );
    }

    [Fact]
    public void SerializesWarningsWithCamelCaseWireName()
    {
        var response = new WorkerResponse
        {
            Success = true,
            Warnings = new List<string> { "Skipping device X: access denied" },
        };

        var json = JsonSerializer.Serialize(response, JsonOptions);

        Assert.Contains("\"warnings\":[\"Skipping device X: access denied\"]", json);
    }

    [Fact]
    public void OmitsWarningsWhenNoneWereCaptured()
    {
        var response = new WorkerResponse { Success = true };

        var json = JsonSerializer.Serialize(response, JsonOptions);

        Assert.DoesNotContain("\"warnings\"", json);
    }

    [Fact]
    public void Deserializes_ResolvedProjectPath()
    {
        const string json =
            """{"success":true,"payload":"{}","resolvedProjectPath":"C:\\proj\\SimpleProject.ap21"}""";

        var response = JsonSerializer.Deserialize<WorkerResponse>(json, JsonOptions);

        Assert.NotNull(response);
        Assert.Equal("C:\\proj\\SimpleProject.ap21", response!.ResolvedProjectPath);
    }

    [Fact]
    public void ResolvedProjectPath_DefaultsToNull()
    {
        const string json = """{"success":true,"payload":"{}"}""";

        var response = JsonSerializer.Deserialize<WorkerResponse>(json, JsonOptions);

        Assert.Null(response!.ResolvedProjectPath);
    }

    [Theory]
    [InlineData("validation_error")]
    [InlineData("binding_conflict")]
    [InlineData("portal_lost")]
    [InlineData("state_changed")]
    [InlineData("worker_operation_failed")]
    [InlineData("worker_timeout")]
    [InlineData("worker_crashed")]
    [InlineData("postcondition_failed")]
    public void WorkerResponse_RoundTripsFailureCategory(string category)
    {
        Assert.True(WorkerFailureCategories.IsKnown(category));
        var response = new WorkerResponse
        {
            Success = false,
            Error = "boom",
            FailureCategory = category,
        };

        var json = JsonSerializer.Serialize(response, JsonOptions);
        var roundTripped = JsonSerializer.Deserialize<WorkerResponse>(json, JsonOptions);

        Assert.Contains($"\"failureCategory\":\"{category}\"", json);
        Assert.NotNull(roundTripped);
        Assert.Equal(category, roundTripped!.FailureCategory);
    }

    [Theory]
    [InlineData("invalid_cursor")]
    [InlineData("cursor_filter_mismatch")]
    [InlineData("cursor_snapshot_mismatch")]
    [InlineData("cursor_out_of_range")]
    [InlineData("cursor_binding_mismatch")]
    public void WorkerFailureCategories_RecognizesCursorFailureCategories(string category)
    {
        Assert.True(WorkerFailureCategories.IsKnown(category));
    }

    [Theory]
    [InlineData("target_not_found")]
    [InlineData("target_ambiguous")]
    [InlineData("target_evidence_mismatch")]
    [InlineData("target_kind_unsupported")]
    public void WorkerFailureCategories_RecognizesTargetSelectionFailureCategories(string category)
    {
        Assert.True(WorkerFailureCategories.IsKnown(category));
    }

    [Fact]
    public void FailureCategory_DefaultsToNull()
    {
        const string json = """{"success":true,"payload":"{}"}""";

        var response = JsonSerializer.Deserialize<WorkerResponse>(json, JsonOptions);

        Assert.Null(response!.FailureCategory);
    }

    [Fact]
    public void OmitsFailureCategoryWhenNull()
    {
        var response = new WorkerResponse { Success = true };

        var json = JsonSerializer.Serialize(response, JsonOptions);

        Assert.DoesNotContain("\"failureCategory\"", json);
    }

    [Fact]
    public void BlockImportOutcome_RoundTripsOnFailedResponseAndOmittedOtherwise()
    {
        var outcome = new BlockImportOutcomeInfo
        {
            ImportStage = "unknown",
            ImportResultState = "unavailable",
            TargetMutationCommitted = null,
            CompileStage = "unavailable",
            FinalReadStage = "unavailable",
            TemporarySourceState = "unknown",
            ContentRelation = "unknown",
        };
        var response = new WorkerResponse
        {
            Success = false,
            Error = "bounded failure",
            FailureCategory = WorkerFailureCategories.PostconditionFailed,
            Warnings = new List<string> { "bounded warning" },
            BlockImportOutcome = outcome,
        };

        var json = JsonSerializer.Serialize(response, JsonOptions);
        var restored = JsonSerializer.Deserialize<WorkerResponse>(json, JsonOptions)!;
        Assert.Equal("unknown", restored.BlockImportOutcome!.ImportStage);
        Assert.Equal(WorkerFailureCategories.PostconditionFailed, restored.FailureCategory);
        Assert.Equal("bounded warning", Assert.Single(restored.Warnings!));
        Assert.DoesNotContain(
            "blockImportOutcome",
            JsonSerializer.Serialize(new WorkerResponse { Success = true }, JsonOptions)
        );
    }
}
