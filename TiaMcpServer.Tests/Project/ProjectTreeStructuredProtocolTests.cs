using System.Text.Json;
using ModelContextProtocol.Protocol;
using TiaMcpServer.Contracts.Project;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.Tests.TestSupport;
using TiaMcpServer.Tools;
using Xunit;

namespace TiaMcpServer.Tests.Project;

/// <summary>Public MCP protocol coverage for the atomic project-tree v3 cutover.</summary>
[Collection("Mcp protocol serial")]
public sealed class ProjectTreeStructuredProtocolTests
{
    [Fact]
    public async Task BrowseProjectTree_InputSchemaMatchesSelectorNullabilityValidation()
    {
        await using var harness = await McpProtocolTestHarness.StartAsync<ProjectReadTools>();
        var tool = Assert.Single(await harness.Client.ListToolsAsync(), candidate =>
            candidate.Name == "browse_project_tree"
        );
        var selector = tool
            .ProtocolTool.InputSchema.GetProperty("properties")
            .GetProperty("startSelector");

        Assert.Equal(new[] { "array", "null" }, SchemaTypes(selector));

        var selectorItems = selector.GetProperty("items");
        Assert.Equal(new[] { "object" }, SchemaTypes(selectorItems));
        Assert.Equal(
            new[] { "string" },
            SchemaTypes(selectorItems.GetProperty("properties").GetProperty("nodeType"))
        );
        Assert.Equal(
            new[] { "string" },
            SchemaTypes(selectorItems.GetProperty("properties").GetProperty("name"))
        );
    }

    [Fact]
    public async Task BrowseProjectTree_AdvertisesOutputSchemaAndUsesOneCanonicalDocument()
    {
        await using var harness = await McpProtocolTestHarness.StartAsync<ProjectReadTools>(
            startupProjectPath: "project-tree-v3-small"
        );
        var tool = Assert.Single(await harness.Client.ListToolsAsync(), candidate =>
            candidate.Name == "browse_project_tree"
        );
        Assert.NotNull(tool.ProtocolTool.OutputSchema);
        var inputSchema = tool.ProtocolTool.InputSchema;
        Assert.False(inputSchema.GetProperty("additionalProperties").GetBoolean());
        var selectorItems = inputSchema
            .GetProperty("properties")
            .GetProperty("startSelector")
            .GetProperty("items");
        Assert.False(selectorItems.GetProperty("additionalProperties").GetBoolean());
        Assert.Equal(
            new[] { "name", "nodeType" },
            selectorItems
                .GetProperty("required")
                .EnumerateArray()
                .Select(item => item.GetString())
                .Order()
                .ToArray()
        );

        var result = await CallAsync(harness, new Dictionary<string, object?> { ["pageSize"] = 4 });

        var structured = CanonicalToolDocument.Read(result);
        Assert.False(result.IsError, structured.GetRawText());
        Assert.Equal(JsonValueKind.Object, structured.GetProperty("result").ValueKind);
        Assert.Equal(JsonValueKind.Null, structured.GetProperty("failure").ValueKind);
        Assert.Equal(
            JsonValueKind.Array,
            structured.GetProperty("result").GetProperty("nodes").ValueKind
        );
        var nodes = structured.GetProperty("result").GetProperty("nodes");
        var block = Assert.Single(nodes.EnumerateArray(), node =>
            node.GetProperty("nodeType").GetString() == ProjectTreeNodeTypes.Fb
        );
        Assert.Equal("Main", block.GetProperty("name").GetString());
        var details = block.GetProperty("details");
        Assert.Equal("Fake Vendor", details.GetProperty("HeaderAuthor").GetString());
        Assert.Equal("2.3", details.GetProperty("HeaderVersion").GetString());
        Assert.Equal("Motion", details.GetProperty("HeaderFamily").GetString());
        Assert.Equal("Reusable main cycle", details.GetProperty("HeaderName").GetString());
        Assert.False(details.TryGetProperty("ModifiedDate", out _));
        Assert.False(details.TryGetProperty("IsConsistent", out _));
        Assert.False(details.TryGetProperty("IsKnowHowProtected", out _));
        Assert.False(
            structured
                .GetProperty("result")
                .GetProperty("query")
                .GetProperty("includeChangeState")
                .GetBoolean()
        );
    }

    [Fact]
    public async Task BrowseProjectTree_ChangeStateIsReturnedOnlyWhenRequested()
    {
        await using var harness = await McpProtocolTestHarness.StartAsync<ProjectReadTools>(
            startupProjectPath: "project-tree-v3-small"
        );
        var tool = Assert.Single(await harness.Client.ListToolsAsync(), candidate =>
            candidate.Name == "browse_project_tree"
        );
        Assert.True(
            tool.ProtocolTool.InputSchema.GetProperty("properties")
                .TryGetProperty("includeChangeState", out _)
        );

        var result = await CallAsync(
            harness,
            new Dictionary<string, object?> { ["pageSize"] = 4, ["includeChangeState"] = true }
        );

        var structured = CanonicalToolDocument.Read(result);
        Assert.False(result.IsError, structured.GetRawText());
        Assert.True(
            structured
                .GetProperty("result")
                .GetProperty("query")
                .GetProperty("includeChangeState")
                .GetBoolean()
        );
        var block = Assert.Single(
            structured.GetProperty("result").GetProperty("nodes").EnumerateArray(),
            node => node.GetProperty("nodeType").GetString() == ProjectTreeNodeTypes.Fb
        );
        var details = block.GetProperty("details");
        Assert.Equal(
            "2026-01-02T03:04:05.0000000Z",
            details.GetProperty("ModifiedDate").GetString()
        );
        Assert.Equal("true", details.GetProperty("IsConsistent").GetString());
        Assert.Equal("false", details.GetProperty("IsKnowHowProtected").GetString());
    }

    [Fact]
    public async Task BrowseProjectTree_FailureEnvelopeIsMutuallyExclusive()
    {
        await using var harness = await McpProtocolTestHarness.StartAsync<ProjectReadTools>();

        var result = await CallAsync(harness, new Dictionary<string, object?> { ["pageSize"] = 0 });

        var structured = CanonicalToolDocument.Read(result);
        Assert.True(result.IsError);
        Assert.Equal(JsonValueKind.Null, structured.GetProperty("result").ValueKind);
        Assert.Equal(JsonValueKind.Object, structured.GetProperty("failure").ValueKind);
        Assert.Equal(
            WorkerFailureCategories.ValidationError,
            structured.GetProperty("failure").GetProperty("category").GetString()
        );
    }

    [Fact]
    public async Task BrowseProjectTree_MalformedWorkerPayloadIsNeverEchoed()
    {
        await using var harness = await McpProtocolTestHarness.StartAsync<ProjectReadTools>(
            startupProjectPath: "project-tree-v3-malformed"
        );

        var result = await CallAsync(harness, new Dictionary<string, object?>());

        var text = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
        var structured = CanonicalToolDocument.Read(result);
        Assert.True(result.IsError);
        Assert.Equal(
            WorkerFailureCategories.ProtocolError,
            structured.GetProperty("failure").GetProperty("category").GetString()
        );
        Assert.DoesNotContain("PROJECT_TREE_SECRET_MARKER", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("startPath")]
    [InlineData("deviceName")]
    [InlineData("plcName")]
    [InlineData("unexpected")]
    public async Task BrowseProjectTree_UnknownTopLevelArgumentReturnsCanonicalValidationFailure(
        string unknownArgument
    )
    {
        await using var harness = await McpProtocolTestHarness.StartAsync<ProjectReadTools>();
        var arguments = new Dictionary<string, object?>
        {
            [unknownArgument] = "must-not-be-ignored",
        };

        var result = await CallAsync(harness, arguments);

        AssertValidationFailure(result);
    }

    [Fact]
    public async Task UnknownRootKey_UsesGenericValidationMessage()
    {
        await using var harness = await McpProtocolTestHarness.StartAsync<ProjectReadTools>();
        var result = await CallAsync(harness, new Dictionary<string, object?> { ["extra"] = true });

        Assert.StartsWith(
            "browse_project_tree arguments do not match its input schema: unknown argument 'extra'",
            FailureMessage(result),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task WrongRootType_UsesGenericValidationMessage()
    {
        await using var harness = await McpProtocolTestHarness.StartAsync<ProjectReadTools>();
        var result = await CallAsync(
            harness,
            new Dictionary<string, object?> { ["pageSize"] = "x" }
        );

        AssertValidationFailure(result);
        Assert.StartsWith(
            "browse_project_tree arguments do not match its input schema: argument 'pageSize' is malformed",
            FailureMessage(result),
            StringComparison.Ordinal
        );
    }

    private static string FailureMessage(CallToolResult result)
    {
        AssertValidationFailure(result);
        return CanonicalToolDocument
            .Read(result)
            .GetProperty("failure")
            .GetProperty("message")
            .GetString()!;
    }

    [Fact]
    public async Task BrowseProjectTree_UnknownSelectorMemberReturnsCanonicalSelectorFailure()
    {
        await using var harness = await McpProtocolTestHarness.StartAsync<ProjectReadTools>();
        var result = await CallAsync(
            harness,
            new Dictionary<string, object?>
            {
                ["startSelector"] = new[]
                {
                    new Dictionary<string, object?>
                    {
                        ["nodeType"] = ProjectTreeNodeTypes.Device,
                        ["name"] = "PLC_1",
                        ["unexpected"] = "must-not-be-ignored",
                    },
                },
            }
        );

        AssertValidationFailure(result, WorkerFailureCategories.InvalidSelector);
    }

    [Theory]
    [InlineData("startSelector", "{}", "invalid_selector")]
    [InlineData("startSelector", "[null]", "invalid_selector")]
    [InlineData("startSelector", "[{\"nodeType\":\"Device\"}]", "invalid_selector")]
    [InlineData("startSelector", "[{\"nodeType\":12,\"name\":\"PLC\"}]", "invalid_selector")]
    [InlineData("startSelector", "[]", "invalid_selector")]
    [InlineData("cursor", "\"\"", "invalid_cursor")]
    [InlineData("cursor", "\" \"", "invalid_cursor")]
    [InlineData("cursor", "123", "invalid_cursor")]
    [InlineData("depth", "\"two\"", "validation_error")]
    [InlineData("includeChangeState", "\"yes\"", "validation_error")]
    [InlineData("includeChangeState", "1", "validation_error")]
    public async Task BrowseProjectTree_RawArgumentDefectsKeepTheirDomainCategory(
        string argument,
        string json,
        string category
    )
    {
        await using var harness = await McpProtocolTestHarness.StartAsync<ProjectReadTools>();
        var result = await CallAsync(
            harness,
            new Dictionary<string, object?>
            {
                [argument] = JsonSerializer.Deserialize<JsonElement>(json),
            }
        );
        AssertValidationFailure(result, category);
    }

    private static ValueTask<CallToolResult> CallAsync(
        McpProtocolTestHarness harness,
        IReadOnlyDictionary<string, object?> arguments
    ) => harness.Client.CallToolAsync("browse_project_tree", arguments);

    private static string[] SchemaTypes(JsonElement schema)
    {
        var type = schema.GetProperty("type");
        return type.ValueKind == JsonValueKind.Array
            ? type.EnumerateArray().Select(item => item.GetString()!).Order().ToArray()
            : new[] { type.GetString()! };
    }

    private static void AssertValidationFailure(
        CallToolResult result,
        string category = WorkerFailureCategories.ValidationError
    )
    {
        var structured = CanonicalToolDocument.Read(result);
        Assert.True(result.IsError);
        Assert.Equal(JsonValueKind.Null, structured.GetProperty("result").ValueKind);
        Assert.Equal(
            category,
            structured.GetProperty("failure").GetProperty("category").GetString()
        );
    }
}
