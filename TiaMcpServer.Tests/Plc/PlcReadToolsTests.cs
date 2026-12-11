using System.Text.Json;
using ModelContextProtocol.Protocol;
using TiaMcpServer.Contracts.Project;
using TiaMcpServer.Contracts.Safety;
using TiaMcpServer.Plc;
using TiaMcpServer.Safety;
using TiaMcpServer.Tests.TestSupport;
using TiaMcpServer.Tests.Worker;
using TiaMcpServer.Worker;
using Xunit;

namespace TiaMcpServer.Tests.Plc;

[Collection(RealWorkerProcessCollection.Name)]
public class PlcReadToolsTests
{
    private const string Scenario = "plc-read-roundtrip";

    private static PlcOperationRequest Block(string id, string path = "PLC_1/Main") =>
        new()
        {
            OperationId = id,
            Operation = "get_block_content",
            BlockPath = path,
        };

    [Fact]
    public async Task ListOpcUaServerInterfacesReachesTheWorkerAndDecodesTyped()
    {
        using var client = await FakeWorkerClients.CreateBoundAsync(
            Scenario,
            McpAccessMode.ReadOnly
        );
        var exportDirectory = Path.Combine(
            Path.GetTempPath(),
            "TiaMcpTests-" + Guid.NewGuid().ToString("N")
        );

        var result = await PlcReadTools.PlcRead(
            client,
            new[]
            {
                new PlcOperationRequest
                {
                    OperationId = "opcua",
                    Operation = "list_opcua_server_interfaces",
                    ExportDirectory = exportDirectory,
                },
            }
        );

        Assert.False(result.IsError);
        var root = CanonicalToolDocument.Read(result);
        var item = root.GetProperty("batch").GetProperty("operations")[0];
        Assert.Equal("succeeded", item.GetProperty("status").GetString());
        var inventory = item.GetProperty("result");
        var callDirectory = Path.Combine(exportDirectory, "fake-call");
        Assert.Equal(callDirectory, inventory.GetProperty("exportDirectory").GetString());
        var plc = inventory.GetProperty("plcs")[0];
        Assert.True(plc.GetProperty("hasOpcUaProvider").GetBoolean());
        Assert.Equal(
            Path.Combine(callDirectory, "PLC_1", "simatic", "MIS_PLC_1.xml"),
            plc.GetProperty("simaticInterfaces")[0].GetProperty("filePath").GetString()
        );
    }

    [Fact]
    public async Task FailedItemDoesNotStopLaterItems()
    {
        using var client = await FakeWorkerClients.CreateBoundAsync(
            Scenario,
            McpAccessMode.ReadOnly
        );

        var result = await PlcReadTools.PlcRead(
            client,
            new[]
            {
                Block("missing", "PLC_1/Missing"),
                Block("ok"),
                new PlcOperationRequest { OperationId = "tags", Operation = "list_tag_tables" },
            }
        );

        Assert.False(result.IsError);
        var root = CanonicalToolDocument.Read(result);
        Assert.Equal("plc_read", root.GetProperty("tool").GetString());
        Assert.Equal("1.0", root.GetProperty("contractVersion").GetString());
        Assert.False(root.GetProperty("success").GetBoolean());
        Assert.Equal(JsonValueKind.Array, root.GetProperty("warnings").ValueKind);
        var items = root.GetProperty("batch").GetProperty("operations");
        Assert.Equal("failed", items[0].GetProperty("status").GetString());
        Assert.Equal("succeeded", items[1].GetProperty("status").GetString());
        Assert.Equal(
            "PLC_1_Device",
            items[2]
                .GetProperty("result")
                .GetProperty("plcs")[0]
                .GetProperty("deviceName")
                .GetString()
        );
    }

    [Fact]
    public async Task InvalidItemFieldFailsThatItemAndLaterItemsStillRun()
    {
        using var client = await FakeWorkerClients.CreateBoundAsync(
            Scenario,
            McpAccessMode.ReadOnly
        );
        var badFormat = Block("bad");
        badFormat.Format = "json";
        var missingPath = new PlcOperationRequest
        {
            OperationId = "missing",
            Operation = "get_type_content",
        };

        var result = await PlcReadTools.PlcRead(
            client,
            new[] { badFormat, missingPath, Block("ok") }
        );

        Assert.False(result.IsError);
        var root = CanonicalToolDocument.Read(result);
        Assert.Equal(JsonValueKind.Null, root.GetProperty("error").ValueKind);
        Assert.False(root.GetProperty("success").GetBoolean());
        var items = root.GetProperty("batch").GetProperty("operations");
        Assert.Equal("failed", items[0].GetProperty("status").GetString());
        var failure = items[0].GetProperty("failure");
        Assert.Equal("validation_error", failure.GetProperty("category").GetString());
        Assert.Contains("Invalid format 'json'", failure.GetProperty("message").GetString());
        Assert.Equal("failed", items[1].GetProperty("status").GetString());
        Assert.Contains(
            "missing required field(s): typePath",
            items[1].GetProperty("failure").GetProperty("message").GetString()
        );
        Assert.Equal("succeeded", items[2].GetProperty("status").GetString());
    }

    [Fact]
    public async Task ListTagTablesForwardsTableNameAndFolderPath()
    {
        using var client = await FakeWorkerClients.CreateBoundAsync(
            Scenario,
            McpAccessMode.ReadOnly
        );

        var result = await PlcReadTools.PlcRead(
            client,
            new[]
            {
                new PlcOperationRequest
                {
                    OperationId = "tags",
                    Operation = "list_tag_tables",
                    TableName = "Motors",
                    FolderPath = "/Line",
                },
            }
        );

        var table = CanonicalToolDocument
            .Read(result)
            .GetProperty("batch")
            .GetProperty("operations")[0]
            .GetProperty("result")
            .GetProperty("plcs")[0]
            .GetProperty("tables")[0];
        Assert.Equal("Motors", table.GetProperty("name").GetString());
        Assert.Equal("/Line", table.GetProperty("folderPath").GetString());
    }

    [Fact]
    public async Task ValidationFailureIsErrorEnvelope()
    {
        using var client = await FakeWorkerClients.CreateBoundAsync(
            Scenario,
            McpAccessMode.ReadOnly
        );

        var result = await PlcReadTools.PlcRead(client, new[] { Block("a"), Block("a") });

        Assert.True(result.IsError);
        var root = CanonicalToolDocument.Read(result);
        Assert.False(root.GetProperty("success").GetBoolean());
        Assert.Equal(
            "validation_error",
            root.GetProperty("error").GetProperty("category").GetString()
        );
        Assert.Equal(JsonValueKind.Null, root.GetProperty("batch").ValueKind);
    }

    [Fact]
    public async Task TextEqualsStructuredContent()
    {
        using var client = await FakeWorkerClients.CreateBoundAsync(
            Scenario,
            McpAccessMode.ReadOnly
        );

        var result = await PlcReadTools.PlcRead(client, new[] { Block("ok") });

        var text = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
        Assert.Equal(text, CanonicalToolDocument.Read(result).GetRawText());
        using var doc = JsonDocument.Parse(text);
        var content = doc
            .RootElement.GetProperty("batch")
            .GetProperty("operations")[0]
            .GetProperty("result");
        Assert.Equal(JsonValueKind.Object, content.ValueKind);
    }
}
