using System.Text.Json;
using TiaMcpServer.Contracts.Json;
using TiaMcpServer.Contracts.Plc;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OperationBatches;
using TiaMcpServer.Plc;
using TiaMcpServer.Safety.Pipeline;
using TiaMcpServer.Worker;
using Xunit;

namespace TiaMcpServer.Tests.Plc;

public class PlcPayloadContractTests
{
    private static PlcOperationRequest Block(
        bool? withDependencies = null,
        string? format = null
    ) =>
        new()
        {
            OperationId = "a",
            Operation = "get_block_content",
            BlockPath = "PLC_1/Main",
            WithDependencies = withDependencies,
            Format = format,
        };

    private static PlcOperationRequest Tags() =>
        new() { OperationId = "t", Operation = "list_tag_tables" };

    [Fact]
    public void ContentResultCarriesFormatAndHash()
    {
        var item = PlcPayloadContract.Project(
            Block(),
            WorkerCallResult.Ok("<Doc/>", new[] { "w" })
        );

        Assert.Equal(OperationBatchStatus.Succeeded, item.Status);
        var result = item.Result!.Value;
        Assert.Equal("xml", result.GetProperty("format").GetString());
        Assert.Equal("<Doc/>", result.GetProperty("content").GetString());
        Assert.Equal(
            ContentHashes.Compute("xml", "<Doc/>"),
            result.GetProperty("contentHash").GetString()
        );
        Assert.StartsWith("xml:sha256:", result.GetProperty("contentHash").GetString());
        Assert.Equal("w", result.GetProperty("warnings")[0].GetString());
        Assert.Equal("w", Assert.Single(item.Warnings));
    }

    [Fact]
    public void TypeContentDefaultsToSourceFormat()
    {
        var op = new PlcOperationRequest
        {
            OperationId = "a",
            Operation = "get_type_content",
            TypePath = "PLC_1/Types/T",
        };

        var item = PlcPayloadContract.Project(op, WorkerCallResult.Ok("TYPE"));

        Assert.StartsWith(
            "source:sha256:",
            item.Result!.Value.GetProperty("contentHash").GetString()
        );
    }

    [Fact]
    public void WithDependenciesHashIsNull()
    {
        var item = PlcPayloadContract.Project(
            Block(withDependencies: true, format: "source"),
            WorkerCallResult.Ok("many")
        );

        var hash = item.Result!.Value.GetProperty("contentHash");
        Assert.Equal(JsonValueKind.Null, hash.ValueKind);
    }

    [Fact]
    public void CommentInventoryKeepsBothKindsOfMemberAndEmptyTexts()
    {
        var result = ProjectCommentInventory(
            """[{"culture":"pl-PL","text":"Wyjście"},{"culture":"en-US","text":""}]""",
            """[{"culture":"de-DE","text":"Strom"}]"""
        );

        Assert.Equal(OperationBatchStatus.Succeeded, result.Status);
        var table = result.Result!.Value.GetProperty("plcs")[0].GetProperty("tables")[0];
        var tag = table.GetProperty("tags")[0].GetProperty("comment");
        Assert.Equal("pl-PL", tag[0].GetProperty("culture").GetString());
        Assert.Equal("Wyjście", tag[0].GetProperty("text").GetString());
        Assert.Equal("", tag[1].GetProperty("text").GetString());
        Assert.Equal(
            "Strom",
            table
                .GetProperty("userConstants")[0]
                .GetProperty("comment")[0]
                .GetProperty("text")
                .GetString()
        );
    }

    [Theory]
    [InlineData(null, "[]")]
    [InlineData("[]", null)]
    [InlineData("[null]", "[]")]
    [InlineData("[]", """[{"culture":"en-US"}]""")]
    [InlineData("""[{"culture":"en-US","text":"leak-me"},{"culture":"EN-us","text":""}]""", "[]")]
    public void CommentInventoryRejectsMissingOrMalformedEvidence(string? tag, string? constant)
    {
        var result = ProjectCommentInventory(tag, constant);

        Assert.Equal(WorkerFailureCategories.ProtocolError, result.Failure!.Category);
        Assert.Null(result.Result);
        Assert.DoesNotContain("leak-me", result.Failure.Message);
    }

    private static StructuredOperationItem ProjectCommentInventory(string? tag, string? constant)
    {
        var request = Tags();
        request.IncludeComments = true;
        const string validConstant = """{"name":"K","dataType":"Int","value":"1"}""";
        static string Member(string member, string? value) =>
            value is null
                ? "[" + member + "]"
                : "[" + member[..^1] + ",\"comment\":" + value + "}]";
        var table = Table(Member(ValidTag, tag), Member(validConstant, constant));
        return PlcPayloadContract.Project(request, WorkerCallResult.Ok(Inventory(tables: table)));
    }

    [Fact]
    public void IncompleteInventoryMayOmitAnUnreadableCommentButCannotLeakUnrequestedComments()
    {
        var table = new TagTableInfo
        {
            Tags = { new TagInfo { Name = "A" } },
            UserConstants =
            {
                new UserConstantInfo { Name = "K", Comment = [] },
            },
        };
        var inventory = new PlcTagInventoryInfo
        {
            IsComplete = false,
            Messages = { "Unreadable comment" },
            Plcs = { new PlcTagInventoryPlcInfo { Tables = { table } } },
        };
        var payload = WorkerCallResult.Ok(WorkerJson.SerializePayload(inventory));
        var request = Tags();
        Assert.Equal(
            WorkerFailureCategories.ProtocolError,
            PlcPayloadContract.Project(request, payload).Failure!.Category
        );
        request.IncludeComments = true;
        Assert.Equal(
            OperationBatchStatus.Succeeded,
            PlcPayloadContract.Project(request, payload).Status
        );
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void UpdateTagRejectsDuplicateCommentEvidence(bool before)
    {
        var result = new TagMutationResultInfo
        {
            Operation = "update_tag",
            Before = new PlcTagStateInfo(),
            Observed = new PlcTagStateInfo(),
        };
        var state = before ? result.Before : result.Observed;
        state.Comment = [new("en-US", "A"), new("en-us", "B")];
        Assert.Throws<JsonException>(() =>
            PlcPayloadContract.DecodeTagWrite("update_tag", WorkerJson.SerializePayload(result))
        );
    }

    [Fact]
    public void TagInventoryDecodesTyped()
    {
        var inventory = new PlcTagInventoryInfo
        {
            IsComplete = false,
            Messages = { "skipped table X" },
            Plcs =
            {
                new PlcTagInventoryPlcInfo { PlcName = "PLC_1", DeviceName = null },
            },
        };

        var item = PlcPayloadContract.Project(
            Tags(),
            WorkerCallResult.Ok(WorkerJson.SerializePayload(inventory))
        );

        Assert.Equal(OperationBatchStatus.Succeeded, item.Status);
        var result = item.Result!.Value;
        Assert.False(result.GetProperty("isComplete").GetBoolean());
        Assert.Equal("PLC_1", result.GetProperty("plcs")[0].GetProperty("plcName").GetString());
        Assert.Equal(
            JsonValueKind.Null,
            result.GetProperty("plcs")[0].GetProperty("deviceName").ValueKind
        );
    }

    [Theory]
    [InlineData("""{"tables":[],"secret":"leak-me"}""")]
    [InlineData("not json leak-me")]
    [InlineData("""{"isComplete":true}""")]
    public void MalformedInventoryIsProtocolErrorWithoutEcho(string payload)
    {
        var item = PlcPayloadContract.Project(Tags(), WorkerCallResult.Ok(payload));

        Assert.Equal(OperationBatchStatus.Failed, item.Status);
        Assert.Null(item.Result);
        Assert.Equal(WorkerFailureCategories.ProtocolError, item.Failure!.Category);
        Assert.DoesNotContain("leak-me", item.Failure.Message);
        Assert.DoesNotContain("secret", item.Failure.Message);
    }

    private static PlcOperationRequest OpcUa() =>
        new()
        {
            OperationId = "u",
            Operation = "list_opcua_server_interfaces",
            ExportDirectory = @"C:\TiaMcpTests\opcua-export",
        };

    [Fact]
    public void OpcUaServerInterfaceInventoryDecodesTyped()
    {
        var inventory = new PlcOpcUaServerInterfaceInventoryInfo
        {
            IsComplete = true,
            Plcs =
            {
                new PlcOpcUaServerInterfacePlcInfo
                {
                    PlcName = "PLC_1",
                    DeviceName = "PLC_1_Device",
                    HasOpcUaProvider = true,
                    SimaticInterfaces =
                    {
                        new PlcOpcUaServerInterfaceExportInfo
                        {
                            Name = "MIS_PLC_1",
                            FilePath = @"C:\TiaMcpTests\opcua-export\MIS_PLC_1.xml",
                        },
                    },
                },
            },
        };

        var item = PlcPayloadContract.Project(
            OpcUa(),
            WorkerCallResult.Ok(WorkerJson.SerializePayload(inventory))
        );

        Assert.Equal(OperationBatchStatus.Succeeded, item.Status);
        var result = item.Result!.Value;
        Assert.True(result.GetProperty("isComplete").GetBoolean());
        var plc = result.GetProperty("plcs")[0];
        Assert.Equal("PLC_1", plc.GetProperty("plcName").GetString());
        Assert.True(plc.GetProperty("hasOpcUaProvider").GetBoolean());
        Assert.Equal(
            "MIS_PLC_1",
            plc.GetProperty("simaticInterfaces")[0].GetProperty("name").GetString()
        );
    }

    [Theory]
    [InlineData("""{"isComplete":true,"messages":null,"exportDirectory":"C:\\x","plcs":[]}""")]
    [InlineData(
        """{"isComplete":true,"messages":[],"exportDirectory":"C:\\x","plcs":[{"plcName":"P","deviceName":"D","hasOpcUaProvider":false,"referenceNamespaces":null,"simaticInterfaces":[],"serverInterfaces":[]}]}"""
    )]
    public void MalformedOpcUaInventoryIsProtocolErrorWithoutEcho(string payload)
    {
        var item = PlcPayloadContract.Project(OpcUa(), WorkerCallResult.Ok(payload));

        Assert.Equal(OperationBatchStatus.Failed, item.Status);
        Assert.Null(item.Result);
        Assert.Equal(WorkerFailureCategories.ProtocolError, item.Failure!.Category);
    }

    private static string OpcUaPlc(
        string referenceNamespaces = "[]",
        string simaticInterfaces = "[]",
        string serverInterfaces = "[]"
    ) =>
        $$"""{"plcName":"P","deviceName":"D","hasOpcUaProvider":true,"referenceNamespaces":{{referenceNamespaces}},"simaticInterfaces":{{simaticInterfaces}},"serverInterfaces":{{serverInterfaces}}}""";

    private static string OpcUaInventoryPayload(
        string messages = "[]",
        string plcs = "[]",
        string exportDirectory = "\"C:\\\\x\""
    ) =>
        $$"""{"isComplete":true,"messages":{{messages}},"exportDirectory":{{exportDirectory}},"plcs":{{plcs}}}""";

    private static string OpcUaInterface(
        string name = "\"I\"",
        string filePath = "\"C:\\\\x\\\\I.xml\""
    ) => $$"""{"name":{{name}},"enabled":null,"lastModified":null,"filePath":{{filePath}}}""";

    public static IEnumerable<object[]> NullElementOpcUaInventories() =>
        new[]
        {
            new object[] { OpcUaInventoryPayload(exportDirectory: "null") },
            new object[]
            {
                OpcUaInventoryPayload(
                    plcs: $"[{OpcUaPlc(simaticInterfaces: $"[{OpcUaInterface(name: "null")}]")}]"
                ),
            },
            new object[]
            {
                OpcUaInventoryPayload(
                    plcs: $"[{OpcUaPlc(serverInterfaces: $"[{OpcUaInterface(name: "null")}]")}]"
                ),
            },
            new object[] { OpcUaInventoryPayload(plcs: "null") },
            new object[] { OpcUaInventoryPayload(plcs: "[null]") },
            new object[] { OpcUaInventoryPayload(messages: "null") },
            new object[] { OpcUaInventoryPayload(messages: "[null]") },
            new object[]
            {
                OpcUaInventoryPayload(plcs: $"[{OpcUaPlc(referenceNamespaces: "null")}]"),
            },
            new object[]
            {
                OpcUaInventoryPayload(plcs: $"[{OpcUaPlc(referenceNamespaces: "[null]")}]"),
            },
            new object[]
            {
                OpcUaInventoryPayload(plcs: $"[{OpcUaPlc(simaticInterfaces: "null")}]"),
            },
            new object[]
            {
                OpcUaInventoryPayload(plcs: $"[{OpcUaPlc(simaticInterfaces: "[null]")}]"),
            },
            new object[] { OpcUaInventoryPayload(plcs: $"[{OpcUaPlc(serverInterfaces: "null")}]") },
            new object[]
            {
                OpcUaInventoryPayload(plcs: $"[{OpcUaPlc(serverInterfaces: "[null]")}]"),
            },
        };

    [Theory]
    [MemberData(nameof(NullElementOpcUaInventories))]
    public void NullOpcUaInventoryElementsAreProtocolErrorWithoutEcho(string payload)
    {
        var item = PlcPayloadContract.Project(OpcUa(), WorkerCallResult.Ok(payload));

        Assert.Equal(OperationBatchStatus.Failed, item.Status);
        Assert.Null(item.Result);
        Assert.Equal(WorkerFailureCategories.ProtocolError, item.Failure!.Category);
        Assert.DoesNotContain("null", item.Failure.Message);
    }

    [Fact]
    public void OpcUaInventoryFixtureIsValid()
    {
        var item = PlcPayloadContract.Project(
            OpcUa(),
            WorkerCallResult.Ok(OpcUaInventoryPayload(plcs: $"[{OpcUaPlc()}]"))
        );
        Assert.True(
            item.Status == OperationBatchStatus.Succeeded,
            item.Failure?.Message ?? "no failure"
        );
    }

    [Fact]
    public void FailedOpcUaExportWithNullFilePathStillSucceeds()
    {
        var item = PlcPayloadContract.Project(
            OpcUa(),
            WorkerCallResult.Ok(
                OpcUaInventoryPayload(
                    messages: "[\"export failed\"]",
                    plcs: $"[{OpcUaPlc(simaticInterfaces: $"[{OpcUaInterface(filePath: "null")}]")}]"
                )
            )
        );

        Assert.Equal(OperationBatchStatus.Succeeded, item.Status);
        var exported = item.Result!.Value.GetProperty("plcs")[0].GetProperty("simaticInterfaces")[
            0
        ];
        Assert.Equal(JsonValueKind.Null, exported.GetProperty("filePath").ValueKind);
    }

    private const string ValidTag =
        """{"name":"A","dataType":"Bool","logicalAddress":"%I0.0","externalAccessible":null,"externalVisible":null,"externalWritable":null}""";

    private static string Inventory(string messages = "[]", string tables = "[]") =>
        $$"""{"isComplete":true,"messages":{{messages}},"plcs":[{"plcName":"P","deviceName":null,"tables":{{tables}}}]}""";

    private static string Table(string tags = "[" + ValidTag + "]", string constants = "[]") =>
        $$"""[{"name":"T","folderPath":"/","isDefault":false,"tags":{{tags}},"userConstants":{{constants}}}]""";

    public static IEnumerable<object[]> NullElementInventories() =>
        new[]
        {
            new object[] { """{"isComplete":true,"messages":[],"plcs":[null]}""" },
            new object[] { """{"isComplete":true,"messages":[],"plcs":null}""" },
            new object[] { Inventory(messages: "null") },
            new object[] { Inventory(tables: "null") },
            new object[] { Inventory(messages: "[null]") },
            new object[] { Inventory(tables: "[null]") },
            new object[] { Inventory(tables: Table(tags: "[null]")) },
            new object[] { Inventory(tables: Table(tags: "null")) },
            new object[] { Inventory(tables: Table(constants: "[null]")) },
            new object[] { Inventory(tables: Table(constants: "null")) },
        };

    [Fact]
    public void InventoryFixtureIsValid() =>
        Assert.Equal(
            OperationBatchStatus.Succeeded,
            PlcPayloadContract
                .Project(Tags(), WorkerCallResult.Ok(Inventory(tables: Table())))
                .Status
        );

    [Theory]
    [MemberData(nameof(NullElementInventories))]
    public void NullInventoryElementsAreProtocolErrorWithoutEcho(string payload)
    {
        var item = PlcPayloadContract.Project(Tags(), WorkerCallResult.Ok(payload));

        Assert.Equal(OperationBatchStatus.Failed, item.Status);
        Assert.Null(item.Result);
        Assert.Equal(WorkerFailureCategories.ProtocolError, item.Failure!.Category);
        Assert.DoesNotContain("null", item.Failure.Message);
    }

    [Fact]
    public void ProtocolErrorWritesServerDiagnosticWithoutPayload()
    {
        var lines = new List<string>();

        _ = PlcPayloadContract.Project(Tags(), WorkerCallResult.Ok("leak-me"), lines.Add);

        var line = Assert.Single(lines);
        Assert.Contains("operation=list_tag_tables", line);
        Assert.DoesNotContain("leak-me", line);
    }

    [Fact]
    public void FormatErrorTextCarriesNoParameterSuffix()
    {
        var error = Assert.Throws<ArgumentException>(() =>
            PlcFormatNames.Normalize("get_block_content", "yaml")
        );
        Assert.DoesNotContain("(Parameter", error.Message);
        Assert.StartsWith("Invalid format 'yaml'", error.Message.Replace("'", "'"));
    }

    [Fact]
    public void WorkerFailureKeepsCategory()
    {
        var failure = WorkerCallResult.Fail(
            WorkerFailureCategories.TargetNotFound,
            "nope",
            new[] { "w" }
        );

        var item = PlcPayloadContract.Project(Block(), failure);

        Assert.Equal(OperationBatchStatus.Failed, item.Status);
        Assert.Equal(WorkerFailureCategories.TargetNotFound, item.Failure!.Category);
        Assert.Equal("nope", item.Failure.Message);
        Assert.Equal("w", Assert.Single(item.Warnings));
    }
}
