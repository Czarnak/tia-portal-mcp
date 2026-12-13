using TiaMcpServer.Contracts.Safety;
using TiaMcpServer.Tests.TestSupport;
using Xunit;

namespace TiaMcpServer.Tests.Tools;

/// <summary>
/// The Anthropic API rejects a tool whose input_schema has oneOf, allOf or anyOf at the top
/// level, and Claude Code then drops the tool from the list without a warning (issue #288).
/// </summary>
[Collection("Mcp protocol serial")]
public sealed class ToolInputSchemaClientCompatibilityTests
{
    private static readonly string[] TopLevelCombinators = ["oneOf", "allOf", "anyOf"];

    [Theory]
    [InlineData(McpAccessMode.ReadOnly)]
    [InlineData(McpAccessMode.ReadWrite)]
    [InlineData(McpAccessMode.Full)]
    public async Task EveryExposedInputSchema_IsAPlainObjectAtTheTopLevel(McpAccessMode mode)
    {
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(mode);
        var tools = await harness.Client.ListToolsAsync();
        Assert.NotEmpty(tools);

        var offenders = tools
            .Select(tool => tool.ProtocolTool)
            .Where(tool =>
                !tool.InputSchema.TryGetProperty("type", out var type)
                || type.GetString() != "object"
                || TopLevelCombinators.Any(keyword =>
                    tool.InputSchema.TryGetProperty(keyword, out _)
                )
            )
            .Select(tool => tool.Name)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Empty(offenders);
    }
}
