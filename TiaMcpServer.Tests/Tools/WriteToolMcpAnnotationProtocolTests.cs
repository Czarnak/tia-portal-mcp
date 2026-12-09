using TiaMcpServer.Contracts.Safety;
using TiaMcpServer.Tests.TestSupport;
using Xunit;

namespace TiaMcpServer.Tests.Tools;

public class WriteToolMcpAnnotationProtocolTests
{
    private static readonly string[] ReadOnlyToolNames =
    {
        "bind_project",
        "browse_project_tree",
        "get_project_status",
        "hmi_read",
        "library_read",
        "network_read",
        "plc_read",
        "read_cross_references",
        "vci_read",
    };

    private static readonly string[] FullToolNames =
    {
        "archive_project",
        "bind_project",
        "browse_project_tree",
        "close_project",
        "compile_check",
        "create_project",
        "get_project_status",
        "hmi_read",
        "hmi_write",
        "library_read",
        "library_write",
        "network_read",
        "network_write",
        "open_project",
        "plc_read",
        "plc_write",
        "read_cross_references",
        "save_project",
        "save_project_as",
        "vci_read",
        "vci_write",
    };

    private static readonly (
        string Name,
        bool ReadOnly,
        bool Destructive,
        bool? Idempotent,
        bool OpenWorld
    )[] ExpectedWriteToolAnnotations =
    {
        ("bind_project", false, false, true, true),
        ("open_project", false, true, null, true),
        ("create_project", false, true, null, false),
        ("save_project", false, true, null, false),
        ("save_project_as", false, true, null, false),
        ("archive_project", false, true, null, false),
        ("close_project", false, true, null, false),
        ("plc_write", false, true, null, false),
        ("hmi_write", false, true, null, false),
        ("vci_write", false, true, null, false),
        ("library_write", false, true, null, false),
    };

    [Fact]
    public async Task ToolsList_FullProductionSurface_ExposesExactNamesCountsAnnotations_AndRepresentativeSchemas()
    {
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            McpAccessMode.Full
        );
        var tools = (await harness.Client.ListToolsAsync()).OrderBy(tool => tool.Name).ToArray();
        var byName = tools.ToDictionary(tool => tool.Name, StringComparer.Ordinal);

        Assert.Equal(FullToolNames, tools.Select(tool => tool.Name));
        Assert.Equal(21, tools.Length);
        Assert.All(
            tools,
            tool =>
                Assert.Equal(
                    System.Text.Json.JsonValueKind.Object,
                    tool.ProtocolTool.InputSchema.ValueKind
                )
        );

        foreach (var expected in ExpectedWriteToolAnnotations)
        {
            var annotations = byName[expected.Name].ProtocolTool.Annotations;
            Assert.NotNull(annotations);
            Assert.Equal(expected.ReadOnly, annotations!.ReadOnlyHint);
            Assert.Equal(expected.Destructive, annotations.DestructiveHint);
            Assert.Equal(expected.Idempotent, annotations.IdempotentHint);
            Assert.Equal(expected.OpenWorld, annotations.OpenWorldHint);
        }

        Assert.Contains(
            "\"operations\"",
            byName["plc_write"].ProtocolTool.InputSchema.GetRawText(),
            StringComparison.Ordinal
        );
        Assert.Contains(
            "\"projectPath\"",
            byName["open_project"].ProtocolTool.InputSchema.GetRawText(),
            StringComparison.Ordinal
        );
        var libraryProperties = byName["library_write"]
            .ProtocolTool.InputSchema.GetProperty("properties");
        Assert.Equal(
            new[] { "dryRun", "operations", "previewId" },
            libraryProperties.EnumerateObject().Select(p => p.Name).Order()
        );
        Assert.NotNull(byName["library_write"].ProtocolTool.OutputSchema);
        foreach (
            var name in new[]
            {
                "open_project",
                "create_project",
                "save_project",
                "save_project_as",
                "archive_project",
                "close_project",
            }
        )
        {
            var properties = byName[name].ProtocolTool.InputSchema.GetProperty("properties");
            Assert.True(properties.TryGetProperty("dryRun", out _));
            Assert.False(properties.TryGetProperty("acknowledge", out _));
            Assert.False(properties.TryGetProperty("confirm", out _));
            Assert.False(properties.TryGetProperty("server", out _));
            Assert.False(properties.TryGetProperty("options", out _));
            Assert.False(properties.TryGetProperty("execution", out _));
            Assert.NotNull(byName[name].ProtocolTool.OutputSchema);
        }
    }

    [Fact]
    public async Task ToolsList_ReadOnlyProductionSurface_ExposesExactReadOnlyTools_AndNoWriteTools()
    {
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            McpAccessMode.ReadOnly
        );
        var tools = (await harness.Client.ListToolsAsync()).OrderBy(tool => tool.Name).ToArray();
        var toolNames = tools.Select(tool => tool.Name).ToArray();

        Assert.Equal(ReadOnlyToolNames, toolNames);
        Assert.Equal(9, tools.Length);

        foreach (
            var writeToolName in FullToolNames.Except(ReadOnlyToolNames, StringComparer.Ordinal)
        )
        {
            Assert.DoesNotContain(writeToolName, toolNames);
        }
    }
}
