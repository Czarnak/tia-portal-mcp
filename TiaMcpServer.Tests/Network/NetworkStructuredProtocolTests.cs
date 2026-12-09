using System.Text.Json;
using ModelContextProtocol.Protocol;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.Json;
using TiaMcpServer.Network;
using TiaMcpServer.OperationBatches;
using TiaMcpServer.Tests.TestSupport;
using Xunit;

namespace TiaMcpServer.Tests.Network;

/// <summary>
/// Protocol-level evidence for the Phase 2 <c>network_read</c> JSON contract. Everything here is
/// observed through a real MCP client so the assertions cover what an agent actually receives:
/// the advertised output schema, and one canonical JSON document delivered identically as the
/// text block and as <c>structuredContent</c>.
/// </summary>
[Collection("Mcp protocol serial")]
public class NetworkStructuredProtocolTests
{
    [Fact]
    public async Task ReadEnvelope_IsVersionedAndCanonical()
    {
        await using var harness = await McpProtocolTestHarness.StartAsync<NetworkReadTools>(
            startupProjectPath: "network-roundtrip"
        );

        var tool = Assert.Single(
            await harness.Client.ListToolsAsync(),
            candidate => candidate.Name == "network_read"
        );
        Assert.NotNull(tool.ProtocolTool.OutputSchema);

        var result = await harness.Client.CallToolAsync(
            "network_read",
            new Dictionary<string, object?>
            {
                ["operations"] = new[]
                {
                    new { operationId = "hardware", operation = "read_hardware_config" },
                },
            }
        );

        var structured = CanonicalToolDocument.Read(result);
        Assert.False(result.IsError);
        Assert.Equal("1.0", structured.GetProperty("contractVersion").GetString());
        Assert.Equal(JsonValueKind.Array, structured.GetProperty("warnings").ValueKind);
        Assert.Equal(JsonValueKind.Null, structured.GetProperty("error").ValueKind);
        var textDocument = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
        var structuredDocument = CanonicalJson.Serialize(structured);
        Assert.Equal(textDocument, structuredDocument);
        Assert.Equal(
            JsonValueKind.Object,
            structured
                .GetProperty("batch")
                .GetProperty("operations")[0]
                .GetProperty("result")
                .ValueKind
        );
    }

    [Fact]
    public async Task ReadRejection_HasExplicitNullBatch()
    {
        await using var harness = await McpProtocolTestHarness.StartAsync<NetworkReadTools>();

        var result = await harness.Client.CallToolAsync(
            "network_read",
            new Dictionary<string, object?> { ["operations"] = Array.Empty<object>() }
        );

        var rejected = CanonicalToolDocument.Read(result);
        var rejectedIsError = result.IsError == true;
        Assert.True(rejectedIsError);
        Assert.Equal(JsonValueKind.Null, rejected.GetProperty("batch").ValueKind);
        Assert.Equal("1.0", rejected.GetProperty("contractVersion").GetString());
        Assert.Equal(JsonValueKind.Array, rejected.GetProperty("warnings").ValueKind);
        Assert.Equal(
            WorkerFailureCategories.ValidationError,
            rejected.GetProperty("error").GetProperty("category").GetString()
        );
    }

    [Fact]
    public async Task NetworkRead_MixesPhase2AndPhase3ReadsInRequestOrder()
    {
        await using var harness = await McpProtocolTestHarness.StartAsync<NetworkReadTools>(
            startupProjectPath: "network-roundtrip"
        );

        var result = await harness.Client.CallToolAsync(
            "network_read",
            new Dictionary<string, object?>
            {
                ["operations"] = new object[]
                {
                    new { operationId = "phase2-hardware", operation = "read_hardware_config" },
                    new
                    {
                        operationId = "phase3-list",
                        operation = "list_network_objects",
                        objectKinds = new[] { "node" },
                        pageSize = 20,
                    },
                    new
                    {
                        operationId = "phase3-inspect",
                        operation = "inspect_network_object",
                        target = new
                        {
                            kind = "node",
                            deviceName = "PLC_1",
                            nodeId = "node-1",
                        },
                        attributeNames = new[] { "stringAttribute" },
                    },
                },
            }
        );

        var root = CanonicalToolDocument.Read(result);
        Assert.False(result.IsError);
        var items = root.GetProperty("batch").GetProperty("operations");
        Assert.Equal(
            new[] { "phase2-hardware", "phase3-list", "phase3-inspect" },
            items
                .EnumerateArray()
                .Select(item => item.GetProperty("operationId").GetString())
                .ToArray()
        );
        Assert.All(
            items.EnumerateArray(),
            item => Assert.Equal("succeeded", item.GetProperty("status").GetString())
        );
        Assert.Equal(
            JsonValueKind.Array,
            items[0].GetProperty("result").GetProperty("devices").ValueKind
        );
        Assert.Equal(
            JsonValueKind.Array,
            items[1].GetProperty("result").GetProperty("items").ValueKind
        );
        Assert.Equal(
            JsonValueKind.Array,
            items[2].GetProperty("result").GetProperty("attributes").ValueKind
        );
    }

    [Fact]
    public async Task NetworkWrite_AdvertisesOutputSchemaAndKeepsEnvelopePhasesMutuallyExclusive()
    {
        using var audit = new TempAuditDirectory();
        await using var harness = await McpProtocolTestHarness.StartAsync<NetworkWriteTools>(
            audit.Path,
            startupProjectPath: "network-roundtrip"
        );

        var tool = Assert.Single(
            await harness.Client.ListToolsAsync(),
            candidate => candidate.Name == "network_write"
        );
        Assert.NotNull(tool.ProtocolTool.OutputSchema);

        var error = await CallWriteAsync(harness, Array.Empty<object>());
        var errorRoot = CanonicalToolDocument.Read(error);
        Assert.True(error.IsError);
        AssertOnlyPopulated(errorRoot, "error", "error");

        var preview = await CallWriteAsync(harness, WriteOperations());
        var previewRoot = CanonicalToolDocument.Read(preview);
        Assert.False(preview.IsError);
        AssertOnlyPopulated(previewRoot, "preview", "none");
        Assert.NotEmpty(previewRoot.GetProperty("effects").EnumerateArray());

        var applied = await CallWriteAsync(harness, WriteOperations(), dryRun: false);
        var appliedRoot = CanonicalToolDocument.Read(applied);
        Assert.False(applied.IsError);
        AssertOnlyPopulated(appliedRoot, "applied", "batch");
        Assert.True(appliedRoot.GetProperty("success").GetBoolean());
    }

    [Fact]
    public async Task NetworkWrite_ExecutedBatchWithAFailedItemIsNotAToolError()
    {
        using var audit = new TempAuditDirectory();
        await using var harness = await McpProtocolTestHarness.StartAsync<NetworkWriteTools>(
            audit.Path,
            startupProjectPath: "network-write-item-failure"
        );
        var operations = WriteOperations();

        var preview = CanonicalToolDocument.Read(await CallWriteAsync(harness, operations));
        var applied = await CallWriteAsync(harness, operations, dryRun: false);

        var root = CanonicalToolDocument.Read(applied);

        // The batch ran, so this is a successful MCP call reporting a failed item — not a tool error.
        Assert.False(applied.IsError);
        AssertOnlyPopulated(root, "applied", "batch");
        Assert.False(root.GetProperty("success").GetBoolean());
        Assert.Equal(
            "failed",
            root.GetProperty("batch").GetProperty("operations")[0].GetProperty("status").GetString()
        );
    }

    /// <summary>
    /// Complete real-protocol proof for a multi-homed device (Task 7): read both ports, select the
    /// PLC-facing one by its exact nodeId, preview and apply a change to it, then read again and
    /// compare. The database-facing port must be byte-for-byte unchanged in the canonical read
    /// model - not merely "still reports the same IP", but the entire node object, proving the
    /// configure touched nothing else about it. All four calls share one MCP session and therefore
    /// one FakeWorker process, so the second read observes the SAME process-local mutable state the
    /// apply just changed.
    /// </summary>
    [Fact]
    public async Task NetworkWrite_MultiHomedFlow_ReadSelectPreviewApplyRead_ChangesOnlySelectedPortAndLeavesTheOtherByteForByteUnchanged()
    {
        using var audit = new TempAuditDirectory();
        const string scenario = "multi-homed-network";
        await using var harness = await McpProtocolTestHarness.StartAsync<
            NetworkReadTools,
            NetworkWriteTools
        >(audit.Path, startupProjectPath: scenario);

        var before = await ReadHardwareConfigAsync(harness);
        var beforePlc = FindNodeByNodeId(before, "node-plc");
        var beforeDb = FindNodeByNodeId(before, "node-db");
        Assert.Equal("192.168.0.20", beforePlc.GetProperty("ipAddress").GetString());
        Assert.Equal("10.20.30.40", beforeDb.GetProperty("ipAddress").GetString());

        var operations = new object[]
        {
            new
            {
                operationId = "configure",
                operation = "configure_network_device",
                target = new { deviceName = "PC_1", nodeId = "node-plc" },
                changes = new { ipAddress = "192.168.0.99" },
            },
        };

        var preview = CanonicalToolDocument.Read(await CallWriteAsync(harness, operations));

        // The preview's own resolved target evidence already proves node-plc (not node-db, not a
        // guess) is what was matched, before anything is applied.
        var previewTarget = preview
            .GetProperty("effects")[0]
            .GetProperty("effect")
            .GetProperty("target");
        Assert.Equal("node-plc", previewTarget.GetProperty("nodeId").GetString());
        Assert.Equal("PC_1", previewTarget.GetProperty("deviceName").GetString());

        var applied = await CallWriteAsync(harness, operations, dryRun: false);
        var appliedRoot = CanonicalToolDocument.Read(applied);
        Assert.False(applied.IsError);
        Assert.True(appliedRoot.GetProperty("success").GetBoolean());
        Assert.Equal(
            "succeeded",
            appliedRoot
                .GetProperty("batch")
                .GetProperty("operations")[0]
                .GetProperty("status")
                .GetString()
        );

        var after = await ReadHardwareConfigAsync(harness);
        var afterPlc = FindNodeByNodeId(after, "node-plc");
        var afterDb = FindNodeByNodeId(after, "node-db");

        Assert.Equal("192.168.0.99", afterPlc.GetProperty("ipAddress").GetString());
        Assert.False(JsonElement.DeepEquals(beforePlc, afterPlc));
        Assert.True(JsonElement.DeepEquals(beforeDb, afterDb));
    }

    /// <summary>
    /// A worker success envelope whose payload fails its declared contract must not silently stop a
    /// read batch: reads are independent, so a later operation still runs.
    /// </summary>
    [Fact]
    public async Task NetworkRead_InvalidSuccessPayloadBecomesProtocolErrorAndLaterOperationsStillRun()
    {
        await using var harness = await McpProtocolTestHarness.StartAsync<NetworkReadTools>(
            startupProjectPath: "invalid-network-success-payload"
        );

        var result = await harness.Client.CallToolAsync(
            "network_read",
            new Dictionary<string, object?>
            {
                ["operations"] = new object[]
                {
                    new
                    {
                        operationId = "bad-catalog",
                        operation = "search_equipment_catalog",
                        query = "OrderNumber:TEST",
                    },
                    new { operationId = "good-hardware", operation = "read_hardware_config" },
                },
            }
        );

        var root = CanonicalToolDocument.Read(result);
        Assert.False(result.IsError);

        var items = root.GetProperty("batch").GetProperty("operations");
        Assert.Equal("failed", items[0].GetProperty("status").GetString());
        Assert.Equal(
            WorkerFailureCategories.ProtocolError,
            items[0].GetProperty("failure").GetProperty("category").GetString()
        );
        Assert.DoesNotContain(
            "unexpectedShape",
            items[0].GetProperty("failure").GetProperty("message").GetString()
        );

        // The later, independent read still ran despite the earlier protocol_error.
        Assert.Equal("succeeded", items[1].GetProperty("status").GetString());
    }

    /// <summary>
    /// The write-side counterpart: a worker success envelope with a contract-violating payload
    /// becomes <c>protocol_error</c>, stops the sequential apply (later writes are skipped), warns
    /// that a mutation may already have occurred, and stays MCP <c>isError:false</c> because a
    /// usable batch (one that ran) exists.
    /// </summary>
    [Fact]
    public async Task NetworkWrite_InvalidSuccessPayloadBecomesProtocolErrorSkipsLaterWritesWarnsAndKeepsIsErrorFalse()
    {
        using var audit = new TempAuditDirectory();
        await using var harness = await McpProtocolTestHarness.StartAsync<NetworkWriteTools>(
            audit.Path,
            startupProjectPath: "invalid-network-success-payload"
        );
        var operations = new object[]
        {
            new
            {
                operationId = "bad-create",
                operation = "add_network_device",
                typeIdentifier = "OrderNumber:TEST",
                deviceName = "PLC_1",
            },
            new
            {
                operationId = "never-reached",
                operation = "add_network_device",
                typeIdentifier = "OrderNumber:TEST",
                deviceName = "PLC_2",
            },
        };

        var preview = CanonicalToolDocument.Read(await CallWriteAsync(harness, operations));

        var applied = await CallWriteAsync(harness, operations, dryRun: false);
        var root = CanonicalToolDocument.Read(applied);

        // The batch RAN (a usable batch exists), so this stays a successful MCP call even though
        // the batch itself reports failure.
        Assert.False(applied.IsError);
        Assert.False(root.GetProperty("success").GetBoolean());

        var items = root.GetProperty("batch").GetProperty("operations");
        Assert.Equal("failed", items[0].GetProperty("status").GetString());
        Assert.Equal(
            WorkerFailureCategories.ProtocolError,
            items[0].GetProperty("failure").GetProperty("category").GetString()
        );
        Assert.DoesNotContain(
            "unexpectedShape",
            items[0].GetProperty("failure").GetProperty("message").GetString()
        );

        Assert.Equal("skipped", items[1].GetProperty("status").GetString());
        Assert.Equal(
            StructuredOperationSkipReasons.EarlierOperationFailed,
            items[1].GetProperty("skipReason").GetString()
        );

        var warning = items[0].GetProperty("warnings")[0].GetString();
        Assert.Contains("may already have changed", warning);
        Assert.Contains("no rollback", warning, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task NetworkWrite_InputSchemaDoesNotAdvertiseLegacyFlatConfigureFields()
    {
        using var audit = new TempAuditDirectory();
        await using var harness = await McpProtocolTestHarness.StartAsync<NetworkWriteTools>(
            audit.Path
        );

        var tool = Assert.Single(
            await harness.Client.ListToolsAsync(),
            candidate => candidate.Name == "network_write"
        );
        var schema = tool.ProtocolTool.InputSchema.GetRawText();

        // The legacy flat configure fields are gone from the operation object. ioSystemName may
        // still appear inside target as optional Phase 3 selector evidence.
        Assert.DoesNotContain("\"subnetName\"", schema, StringComparison.Ordinal);
        using var schemaDocument = JsonDocument.Parse(schema);
        var operationProperties = EnumerateSchemaObjects(schemaDocument.RootElement)
            .Where(candidate =>
                candidate.TryGetProperty("properties", out var properties)
                && properties.TryGetProperty("operationId", out _)
                && properties.TryGetProperty("operation", out _)
            )
            .Select(candidate => candidate.GetProperty("properties"))
            .ToArray();
        Assert.NotEmpty(operationProperties);
        foreach (var properties in operationProperties)
        {
            Assert.False(properties.TryGetProperty("subnetName", out _));
            Assert.False(properties.TryGetProperty("ioSystemName", out _));
        }

        // ...and the surviving scalars are offered once each, inside changes only.
        foreach (var scalar in new[] { "\"ipAddress\"", "\"subnetMask\"", "\"pnDeviceName\"" })
        {
            Assert.Equal(1, RepositoryFiles.CountOccurrences(schema, scalar));
        }

        // Finally, the nested selectors are advertised closed, so an unknown member is not merely
        // rejected at runtime but never offered.
        foreach (
            var member in new[]
            {
                "\"target\"",
                "\"changes\"",
                "\"nodeId\"",
                "\"subnet\"",
                "\"ioSystem\"",
            }
        )
        {
            Assert.Contains(member, schema, StringComparison.Ordinal);
        }

        Assert.Contains("\"additionalProperties\":false", schema, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(
        "target",
        """{"deviceName":"PLC_1","nodeId":"node-1","unknownSelector":true}""",
        "$[0].target.unknownSelector"
    )]
    [InlineData("subnetName", "\"PN/IE_1\"", "$[0].subnetName")]
    [InlineData("target", "\"PLC_1\"", "$[0].target")]
    [InlineData(
        "changes",
        """{"ipAddress":"192.168.0.10","ioSystem":{"subnetId":"S1","number":"first"}}""",
        "$[0].changes.ioSystem.number"
    )]
    public async Task NetworkWrite_RejectsMalformedOperationInputAtTheProtocolBoundary(
        string member,
        string json,
        string expectedPath
    )
    {
        using var audit = new TempAuditDirectory();
        Directory.CreateDirectory(audit.Path);
        using var requests = new FakeWorkerRequestLog(audit.Path);
        await using var harness = await McpProtocolTestHarness.StartAsync<NetworkWriteTools>(
            audit.Path,
            startupProjectPath: "network-roundtrip"
        );
        Assert.True(harness.WorkerClient.BindingSnapshot.IsVerified);
        var before = requests.Methods();

        var operation = new Dictionary<string, object?>
        {
            ["operationId"] = "configure",
            ["operation"] = "configure_network_device",
            ["target"] = new { deviceName = "PLC_1", nodeId = "node-1" },
            ["changes"] = new { ipAddress = "192.168.0.10" },
        };
        operation[member] = JsonSerializer.Deserialize<JsonElement>(json);

        var result = await CallWriteAsync(harness, new object[] { operation });

        ArgumentRejectionAssert.IsCanonicalValidationError(result, "network_write");
        var rejection = result.StructuredContent!.Value;
        Assert.Equal("error", rejection.GetProperty("phase").GetString());
        Assert.Equal("network_write", rejection.GetProperty("tool").GetString());
        Assert.Contains(
            $"argument 'operations' is malformed at {expectedPath}.",
            rejection.GetProperty("error").GetProperty("message").GetString()
        );
        Assert.Equal(before, requests.Methods());
        Assert.Empty(NetworkGuardedWriteMcpTests.AuditLines(audit.Path));
    }

    private static ValueTask<CallToolResult> CallWriteAsync(
        McpProtocolTestHarness harness,
        object operations,
        bool dryRun = true
    )
    {
        var arguments = new Dictionary<string, object?>
        {
            ["operations"] = operations,
            ["dryRun"] = dryRun,
        };

        return harness.Client.CallToolAsync("network_write", arguments);
    }

    /// <summary>Runs one read_hardware_config through the actual MCP protocol and returns its
    /// decoded HardwareConfigInfo result element.</summary>
    private static async Task<JsonElement> ReadHardwareConfigAsync(McpProtocolTestHarness harness)
    {
        var result = await harness.Client.CallToolAsync(
            "network_read",
            new Dictionary<string, object?>
            {
                ["operations"] = new object[]
                {
                    new { operationId = "read", operation = "read_hardware_config" },
                },
            }
        );

        Assert.False(result.IsError);
        return CanonicalToolDocument
            .Read(result)
            .GetProperty("batch")
            .GetProperty("operations")[0]
            .GetProperty("result");
    }

    /// <summary>Walks every device/item/interface to find the one node reporting <paramref name="nodeId"/>.</summary>
    private static JsonElement FindNodeByNodeId(JsonElement hardwareConfig, string nodeId) =>
        hardwareConfig
            .GetProperty("devices")
            .EnumerateArray()
            .SelectMany(device => device.GetProperty("items").EnumerateArray())
            .SelectMany(item => item.GetProperty("networkInterfaces").EnumerateArray())
            .SelectMany(networkInterface => networkInterface.GetProperty("nodes").EnumerateArray())
            .Single(node => node.GetProperty("nodeId").GetString() == nodeId);

    private static object[] WriteOperations() =>
        new object[]
        {
            new
            {
                operationId = "add",
                operation = "add_network_device",
                typeIdentifier = "OrderNumber:TEST",
                deviceName = "AddedPLC",
            },
            new
            {
                operationId = "configure",
                operation = "configure_network_device",
                target = new { deviceName = "PLC_1", nodeId = "node-1" },
                changes = new { ipAddress = "192.168.0.10" },
            },
        };

    /// <summary>Asserts the discriminated envelope reports <paramref name="phase"/> and populates only
    /// <paramref name="populated"/> out of preview/batch/error.</summary>
    private static void AssertOnlyPopulated(JsonElement root, string phase, string populated)
    {
        Assert.Equal(phase, root.GetProperty("phase").GetString());
        foreach (var member in new[] { "batch", "error" })
        {
            Assert.Equal(
                member == populated ? JsonValueKind.Object : JsonValueKind.Null,
                root.GetProperty(member).ValueKind
            );
        }
    }

    private static IEnumerable<JsonElement> EnumerateSchemaObjects(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            yield return element;
            foreach (var property in element.EnumerateObject())
            {
                foreach (var descendant in EnumerateSchemaObjects(property.Value))
                {
                    yield return descendant;
                }
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                foreach (var descendant in EnumerateSchemaObjects(item))
                {
                    yield return descendant;
                }
            }
        }
    }
}
