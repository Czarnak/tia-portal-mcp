using TiaMcpServer.OperationBatches;
using TiaMcpServer.Plc;
using TiaMcpServer.Worker;
using Xunit;

namespace TiaMcpServer.Tests.Plc;

public class PlcReadBudgetTests
{
    private static StructuredOperationItem Read(string id, string content) =>
        PlcPayloadContract.Project(
            new PlcOperationRequest
            {
                OperationId = id,
                Operation = "get_block_content",
                BlockPath = "PLC_1/" + id,
            },
            WorkerCallResult.Ok(content)
        );

    [Fact]
    public void OversizedContentIsOmittedWhole()
    {
        var batch = StructuredOperationBatch.FromItems(
            new[] { Read("big", new string('x', 70_000)), Read("small", "<a/>") }
        );

        var bounded = PlcReadTools.ApplyBudget(batch);

        var big = bounded.Operations[0];
        Assert.Equal(OperationBatchStatus.Omitted, big.Status);
        Assert.Null(big.Result);
        Assert.Equal("plc_read", big.Omission!.RetryTool);
        Assert.Contains("plc_read", big.Omission.Guidance);
        Assert.Contains("--max-item-chars", big.Omission.Guidance);
        Assert.Contains("--max-document-chars", big.Omission.Guidance);
        Assert.Equal(OperationBatchStatus.Succeeded, bounded.Operations[1].Status);
        Assert.NotNull(bounded.Operations[1].Result);
    }

    [Fact]
    public void OversizedInventoryGuidanceNamesEveryNarrowingField()
    {
        var payload =
            "{\"isComplete\":true,\"messages\":[],\"plcs\":[{\"plcName\":\"P\",\"deviceName\":null,\"tables\":"
            + "[{\"name\":\""
            + new string('t', 70_000)
            + "\",\"folderPath\":\"/\",\"isDefault\":false,\"tags\":[],\"userConstants\":[]}]}]}";
        var item = PlcPayloadContract.Project(
            new PlcOperationRequest { OperationId = "tags", Operation = "list_tag_tables" },
            WorkerCallResult.Ok(payload)
        );

        var bounded = PlcReadTools.ApplyBudget(StructuredOperationBatch.FromItems(new[] { item }));

        var guidance = bounded.Operations[0].Omission!.Guidance;
        Assert.Contains("plcName", guidance);
        Assert.Contains("folderPath", guidance);
        Assert.Contains("tableName", guidance);
    }

    [Fact]
    public void OversizedOpcUaInventoryGuidanceNamesPlcName()
    {
        var payload =
            "{\"isComplete\":true,\"messages\":[],\"exportDirectory\":\"C:\\\\x\",\"plcs\":[{\"plcName\":\"P\",\"deviceName\":\"D\","
            + "\"hasOpcUaProvider\":true,\"referenceNamespaces\":[],\"simaticInterfaces\":"
            + "[{\"name\":\""
            + new string('t', 70_000)
            + "\",\"enabled\":null,\"lastModified\":null,\"filePath\":\"C:\\\\x.xml\"}],"
            + "\"serverInterfaces\":[]}]}";
        var item = PlcPayloadContract.Project(
            new PlcOperationRequest
            {
                OperationId = "opcua",
                Operation = "list_opcua_server_interfaces",
                ExportDirectory = @"C:\TiaMcpTests\opcua-export",
            },
            WorkerCallResult.Ok(payload)
        );

        var bounded = PlcReadTools.ApplyBudget(StructuredOperationBatch.FromItems(new[] { item }));

        var guidance = bounded.Operations[0].Omission!.Guidance;
        Assert.Contains("plcName", guidance);
    }
}
