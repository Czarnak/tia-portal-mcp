using System.Text.Json;
using ModelContextProtocol.Protocol;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.Json;
using TiaMcpServer.Network;
using TiaMcpServer.Tests.TestSupport;
using Xunit;

namespace TiaMcpServer.Tests.Network;

[Collection("Mcp protocol serial")]
public class NetworkIntrospectionSafetyRegressionTests
{
    [Fact]
    public async Task GuardedWrite_AppliesAfterIndependentDryRun()
    {
        using var audit = new TempAuditDirectory();
        await using var harness = await McpProtocolTestHarness.StartAsync<NetworkWriteTools>(
            audit.Path,
            startupProjectPath: "network-roundtrip"
        );
        var operations = ConfigureOperation("PLC_1", "node-1");

        var preview = CanonicalToolDocument.Read(await CallWriteAsync(harness, operations));
        var appliedResult = await CallWriteAsync(harness, operations, dryRun: false);
        var applied = CanonicalToolDocument.Read(appliedResult);

        Assert.False(appliedResult.IsError);
        Assert.Equal("applied", applied.GetProperty("phase").GetString());
        Assert.True(applied.GetProperty("success").GetBoolean());
    }

    [Fact]
    public async Task GuardedWrite_UsesCurrentTargetWhenDescriptivePreviewRejectsIncompleteDiscovery()
    {
        using var audit = new TempAuditDirectory();
        Directory.CreateDirectory(audit.Path);
        using var requests = new FakeWorkerRequestLog(audit.Path);
        await using var harness = await McpProtocolTestHarness.StartAsync<NetworkWriteTools>(
            audit.Path,
            startupProjectPath: "network-guarded-traversal-nodeEnumeration"
        );
        var operations = ConfigureOperation("PLC_Grouped", "node-2");

        var preview = CanonicalToolDocument.Read(await CallWriteAsync(harness, operations));
        var appliedResult = await CallWriteAsync(harness, operations, dryRun: false);
        var applied = CanonicalToolDocument.Read(appliedResult);

        Assert.False(appliedResult.IsError);
        Assert.True(applied.GetProperty("success").GetBoolean());
        Assert.Equal("applied", applied.GetProperty("phase").GetString());
        Assert.Equal(
            WorkerFailureCategories.WorkerOperationFailed,
            preview.GetProperty("error").GetProperty("category").GetString()
        );
        Assert.Single(requests.Methods(), method => method == "configure_network_device");
        Assert.Single(requests.Methods(), method => method == "read_hardware_config");
    }

    private static object[] ConfigureOperation(string deviceName, string nodeId) =>
        new object[]
        {
            new
            {
                operationId = "configure",
                operation = "configure_network_device",
                target = new { deviceName, nodeId },
                changes = new { ipAddress = "192.168.0.99" },
            },
        };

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
}
