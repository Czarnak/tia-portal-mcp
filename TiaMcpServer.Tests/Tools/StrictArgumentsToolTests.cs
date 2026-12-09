using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using TiaMcpServer.Contracts.Safety;
using TiaMcpServer.Safety.Pipeline;
using TiaMcpServer.Tests.TestSupport;
using TiaMcpServer.Tools;
using Xunit;

namespace TiaMcpServer.Tests.Tools;

[Collection("Mcp protocol serial")]
public sealed class StrictArgumentsToolTests
{
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record Item(int Id);

    public static class Fixture
    {
        [McpServerTool(Name = "echo"), Description("Strict argument fixture.")]
        public static string Echo(
            int[] values,
            bool flag = false,
            string? name = null,
            Item[]? items = null,
            string title = "default",
            int? count = null
        ) => "entered";

        [McpServerTool(Name = "preview_echo"), Description("Write preview argument fixture.")]
        public static string PreviewEcho(
            int[] values,
            RequestContext<CallToolRequestParams> request,
            bool dryRun = false,
            string? name = null
        ) =>
            $"{string.Join(",", values)}|{dryRun}|{name is null}|{request.Params.Arguments!.ContainsKey("name")}";
    }

    [Fact]
    public async Task UnknownRootKey_IsRejectedBeforeEntry()
    {
        var text = await RejectedAsync("""{"values":[1],"extra":true}""");
        Assert.Contains("unknown argument 'extra'", text);
        Assert.Contains("Accepted arguments: count, flag, items, name, title, values.", text);
    }

    [Theory]
    [InlineData("plc_write", 256)]
    [InlineData("plc_write", 257)]
    [InlineData("plc_write", 1_000_000)]
    [InlineData("browse_project_tree", 256)]
    [InlineData("browse_project_tree", 257)]
    [InlineData("browse_project_tree", 1_000_000)]
    public async Task ProductionUnknownRootName_IsBoundedCanonicalAndUnaudited(
        string tool,
        int nameLength
    )
    {
        using var audit = new TempAuditDirectory();
        Directory.CreateDirectory(audit.Path);
        using var requests = new FakeWorkerRequestLog(audit.Path);
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            McpAccessMode.Full,
            audit.Path
        );
        var name = new string('n', nameLength);
        var before = requests.Methods();

        var reply = await harness.Client.CallToolAsync(
            tool,
            new Dictionary<string, object?> { [name] = true }
        );

        var text = Text(reply);
        Assert.True(
            text.Length < 2_048,
            $"Rejection exceeded its fixed diagnostic bound: {text.Length} characters."
        );
        ArgumentRejectionAssert.IsCanonicalValidationError(reply, tool);
        var failure = reply.StructuredContent!.Value.GetProperty(
            tool == "browse_project_tree" ? "failure" : "error"
        );
        var message = failure.GetProperty("message").GetString()!;
        Assert.Contains("unknown argument", message);
        Assert.Contains(
            tool == "browse_project_tree"
                ? "Accepted arguments: cursor, depth, pageSize, startSelector."
                : "Accepted arguments: dryRun, operations.",
            message
        );
        if (nameLength <= 256)
            Assert.Contains($"unknown argument '{name}'", message);
        else
            Assert.DoesNotContain(new string('n', 32), text);
        Assert.Equal(before, requests.Methods());
        Assert.Empty(Network.NetworkGuardedWriteMcpTests.AuditLines(audit.Path));
    }

    [Fact]
    public async Task MissingRequiredArgument_IsRejected() =>
        Assert.Contains("missing required argument 'values'", await RejectedAsync("{}"));

    [Fact]
    public async Task WrongRootKind_IsRejected() =>
        await RejectedAsync("""{"values":[1],"flag":"true"}""");

    [Fact]
    public async Task NullForNonNullableBoolean_IsRejected() =>
        await RejectedAsync("""{"values":[1],"flag":null}""");

    [Fact]
    public async Task NullForNonNullableArray_IsRejected() =>
        await RejectedAsync("""{"values":null}""");

    [Fact]
    public async Task NullForOptionalNonNullableString_IsRejected() =>
        await RejectedAsync("""{"values":[1],"title":null}""");

    [Fact]
    public async Task NullForNullableString_Enters() =>
        await EntersAsync("""{"values":[1],"name":null}""");

    [Fact]
    public async Task NullForNullableArray_Enters() =>
        await EntersAsync("""{"values":[1],"items":null}""");

    [Fact]
    public async Task NullForNullableValueType_Enters() =>
        await EntersAsync("""{"values":[1],"count":null}""");

    [Fact]
    public async Task NumberFromString_EntersLikeTheSdk() =>
        await EntersAsync("""{"values":["1"]}""");

    [Fact]
    public async Task NestedUnmappedMember_IsRejectedWithPath() =>
        Assert.Contains("$[0]", await RejectedAsync("""{"values":[1],"items":[{"bogus":1}]}"""));

    [Fact]
    public async Task MalformedValue_IsNotEchoed() =>
        Assert.DoesNotContain(
            "secret-token-xyz",
            await RejectedAsync("""{"values":["secret-token-xyz"]}""")
        );

    [Fact]
    public async Task OverlongPath_IsOmitted()
    {
        var name = new string('n', 300);
        var text = await RejectedAsync("{\"values\":[1],\"items\":[{\"" + name + "\":1}]}");
        Assert.DoesNotContain(" at ", text);
        Assert.DoesNotContain(name, text);
    }

    [Fact]
    public async Task RetiredItemMember_IsRejectedWithHint()
    {
        var retired = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["old"] = "use 'new'",
        };
        var text = await RejectedAsync("""{"values":[1],"items":[{"old":1}]}""", retired);
        Assert.Contains("use 'new'", text);
    }

    [Fact]
    public async Task ValidCall_Enters() => await EntersAsync("""{"values":[1]}""");

    [Fact]
    public async Task InputSchemaRootIsClosed()
    {
        await using var harness = await StartAsync(null);
        var tool = Assert.Single(await harness.Client.ListToolsAsync()).ProtocolTool;
        Assert.False(tool.InputSchema.GetProperty("additionalProperties").GetBoolean());
    }

    [Theory]
    [InlineData("\"previewId\":null")]
    [InlineData("\"previewId\":42")]
    [InlineData("\"previewId\":\"invalid\"")]
    [InlineData("\"previewId\":\"{ID}\",\"dryRun\":true")]
    [InlineData("\"previewId\":\"{ID}\",\"dryRun\":null")]
    [InlineData("\"previewId\":\"{ID}\",\"dryRun\":\"false\"")]
    [InlineData("\"previewId\":\"{ID}\",\"values\":[]")]
    [InlineData("\"previewId\":\"{ID}\",\"name\":null")]
    [InlineData("\"previewId\":\"{ID}\",\"DryRun\":false")]
    [InlineData("\"PreviewId\":\"{ID}\"")]
    public async Task MalformedReference_DoesNotEnterTheInvocationScope(string fields)
    {
        var invocation = new PreviewInvocationFixture();
        await using var harness = await StartPreviewAsync(invocation);
        var result = await CallPreviewAsync(
            harness,
            "{" + fields.Replace("{ID}", PreviewId, StringComparison.Ordinal) + "}"
        );

        Assert.True(result.IsError);
        Assert.StartsWith("REJECT:validation_error:", Text(result));
        Assert.DoesNotContain(PreviewId, Text(result));
        Assert.Empty(invocation.Requests);
    }

    [Theory]
    [InlineData("")]
    [InlineData(",\"dryRun\":false")]
    public async Task Reference_ReentersTheOriginalMcpToolWithRestoredArguments(string dryRunMember)
    {
        var invocation = new PreviewInvocationFixture();
        await using var harness = await StartPreviewAsync(invocation);
        var result = await CallPreviewAsync(
            harness,
            "{\"previewId\":\"" + PreviewId + "\"" + dryRunMember + "}"
        );

        Assert.Equal("2,1|False|True|True", Text(result));
        var (toolName, previewId, rawArguments) = Assert.Single(invocation.Requests);
        Assert.Equal("preview_echo", toolName);
        Assert.Equal(PreviewId, previewId);
        Assert.DoesNotContain("values", rawArguments.Keys);
        Assert.Equal(dryRunMember.Length != 0, rawArguments.ContainsKey("dryRun"));
    }

    [Fact]
    public async Task DirectPreview_PreservesExplicitNullAndDirectApplyUsesTheOriginalPath()
    {
        var invocation = new PreviewInvocationFixture();
        await using var harness = await StartPreviewAsync(invocation);
        var apply = await CallPreviewAsync(harness, """{"values":[3]}""");
        var preview = await CallPreviewAsync(
            harness,
            """{"values":[3],"name":null,"dryRun":true}"""
        );

        Assert.Equal("3|False|True|False", Text(apply));
        Assert.Equal("3|True|True|True", Text(preview));
        var (_, previewId, rawArguments) = Assert.Single(invocation.Requests);
        Assert.Null(previewId);
        Assert.Equal(JsonValueKind.Null, rawArguments["name"].ValueKind);
        Assert.True(rawArguments["dryRun"].GetBoolean());
    }

    [Fact]
    public async Task ProductionSchema_AdvertisesTheTwoFormsOnAllElevenWriteToolsOnly()
    {
        var invocation = new PreviewInvocationFixture();
        await using var harness = await McpProtocolTestHarness.StartAsync(
            McpAccessMode.Full,
            builder =>
            {
                builder.Services.AddSingleton<IWritePreviewInvocation>(invocation);
                builder.WithAccessModeTools(McpAccessMode.Full);
            }
        );
        var exposed = (await harness.Client.ListToolsAsync())
            .Select(tool => tool.ProtocolTool)
            .Where(tool =>
                tool.InputSchema.TryGetProperty("properties", out var properties)
                && properties.TryGetProperty("previewId", out _)
            )
            .OrderBy(tool => tool.Name, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(
            new[]
            {
                "archive_project",
                "close_project",
                "create_project",
                "hmi_write",
                "library_write",
                "network_write",
                "open_project",
                "plc_write",
                "save_project",
                "save_project_as",
                "vci_write",
            },
            exposed.Select(tool => tool.Name)
        );
        foreach (var tool in exposed)
        {
            var schema = tool.InputSchema;
            Assert.False(schema.GetProperty("additionalProperties").GetBoolean());
            Assert.False(schema.TryGetProperty("required", out _));
            var alternatives = schema.GetProperty("oneOf").EnumerateArray().ToArray();
            Assert.Equal(2, alternatives.Length);
            var direct = alternatives[0];
            Assert.Equal(
                "previewId",
                Assert
                    .Single(direct.GetProperty("not").GetProperty("required").EnumerateArray())
                    .GetString()
            );
            if (tool.Name.EndsWith("_write", StringComparison.Ordinal))
                Assert.Equal(
                    "operations",
                    Assert.Single(direct.GetProperty("required").EnumerateArray()).GetString()
                );
            if (tool.Name == "open_project")
                Assert.Equal(
                    "projectPath",
                    Assert.Single(direct.GetProperty("required").EnumerateArray()).GetString()
                );
            if (tool.Name is "save_project" or "close_project")
                Assert.False(direct.TryGetProperty("required", out _));
            var reference = alternatives[1];
            Assert.False(reference.GetProperty("additionalProperties").GetBoolean());
            Assert.Equal(
                "previewId",
                Assert.Single(reference.GetProperty("required").EnumerateArray()).GetString()
            );
            var properties = reference.GetProperty("properties");
            Assert.False(properties.GetProperty("dryRun").GetProperty("const").GetBoolean());
            Assert.Equal(2, properties.EnumerateObject().Count());
        }
    }

    private const string PreviewId = "wp1_0123456789abcdefghijklmnopqrstuvwxyzABCDEF_";

    private static Task<McpProtocolTestHarness> StartPreviewAsync(
        PreviewInvocationFixture invocation
    ) =>
        McpProtocolTestHarness.StartAsync(
            McpAccessMode.Full,
            builder =>
                builder.Services.AddSingleton<McpServerTool>(
                    services => new WritePreviewArgumentsTool(
                        StrictArgumentsTool.CreateClosedTool(
                            typeof(Fixture).GetMethod(nameof(Fixture.PreviewEcho))!,
                            services,
                            message => Reject("validation_error:" + message),
                            closeNestedSchemas: true
                        ),
                        invocation,
                        error => Reject(error.Category + ":" + error.Message)
                    )
                )
        );

    private static ValueTask<CallToolResult> CallPreviewAsync(
        McpProtocolTestHarness harness,
        string arguments
    ) =>
        harness.Client.CallToolAsync(
            "preview_echo",
            JsonSerializer.Deserialize<Dictionary<string, object?>>(arguments)!
        );

    private sealed class PreviewInvocationFixture : IWritePreviewInvocation
    {
        public List<(
            string Tool,
            string? PreviewId,
            IReadOnlyDictionary<string, JsonElement> Arguments
        )> Requests { get; } = [];

        public ValueTask<CallToolResult> InvokeAsync(
            string toolName,
            IReadOnlyDictionary<string, JsonElement> arguments,
            string? previewId,
            Func<
                IDictionary<string, JsonElement>,
                CancellationToken,
                ValueTask<CallToolResult>
            > invokeWrite,
            Func<WriteToolError, CallToolResult> rejectWrite,
            CancellationToken cancellationToken
        )
        {
            Requests.Add((toolName, previewId, arguments));
            var restored = previewId is null
                ? new Dictionary<string, JsonElement>(arguments)
                : JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(
                    """{"values":[2,1],"name":null}"""
                )!;
            return invokeWrite(restored, cancellationToken);
        }
    }

    private static async Task<string> RejectedAsync(
        string arguments,
        IReadOnlyDictionary<string, string>? retired = null
    )
    {
        var reply = await CallAsync(arguments, retired);
        var text = Text(reply);
        Assert.True(reply.IsError == true, text);
        Assert.StartsWith("REJECT:", text);
        return text;
    }

    private static async Task EntersAsync(string arguments)
    {
        var reply = await CallAsync(arguments, null);
        Assert.False(reply.IsError == true, Text(reply));
        Assert.Equal("entered", Text(reply));
    }

    private static async Task<CallToolResult> CallAsync(
        string arguments,
        IReadOnlyDictionary<string, string>? retired
    )
    {
        await using var harness = await StartAsync(retired);
        var args = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(arguments)!;
        return await harness.Client.CallToolAsync(
            "echo",
            args.ToDictionary(pair => pair.Key, pair => (object?)pair.Value)
        );
    }

    private static Task<McpProtocolTestHarness> StartAsync(
        IReadOnlyDictionary<string, string>? retired
    ) =>
        McpProtocolTestHarness.StartAsync(
            McpAccessMode.ReadOnly,
            builder =>
                builder.Services.AddSingleton<McpServerTool>(services =>
                    StrictArgumentsTool.CreateClosedTool(
                        typeof(Fixture).GetMethod(nameof(Fixture.Echo))!,
                        services,
                        Reject,
                        closeNestedSchemas: true,
                        retiredItemMembers: retired
                    )
                )
        );

    private static CallToolResult Reject(string message) =>
        new() { IsError = true, Content = [new TextContentBlock { Text = "REJECT:" + message }] };

    private static string Text(CallToolResult reply) =>
        Assert.Single(reply.Content.OfType<TextContentBlock>()).Text;
}
