namespace TiaMcpServer.Cli.Install;

/// <summary>Where a JSON configuration keeps its MCP servers.</summary>
/// <param name="ServersKey">The member with one entry per server.</param>
/// <param name="LaunchKeys">
/// The members of an entry that say how the app starts the server. Any other member, such as env, is
/// the user's.
/// </param>
/// <param name="AllowsComments">True when the app accepts comments and trailing commas.</param>
internal sealed record McpConfigFormat(
    string ServersKey,
    IReadOnlyList<string> LaunchKeys,
    bool AllowsComments = false
)
{
    public static readonly McpConfigFormat Standard = new(
        "mcpServers",
        ["type", "command", "args"]
    );

    /// <summary>The format of OpenCode, which MiMoCode has kept.</summary>
    public static readonly McpConfigFormat OpenCode = new(
        "mcp",
        ["type", "command", "enabled"],
        AllowsComments: true
    );
}
