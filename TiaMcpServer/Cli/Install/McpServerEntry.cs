using System.Text.Json.Nodes;

namespace TiaMcpServer.Cli.Install;

/// <summary>One server in the settings of an AI app, whatever the format of these settings is.</summary>
/// <param name="Command">Null for a server that the app reaches through an address.</param>
internal sealed record McpServerEntry(
    string Name,
    string? Command,
    IReadOnlyList<string> Arguments,
    JsonObject? Environment
)
{
    public const string UsualName = "tia-portal";

    private static readonly string[] Launchers = ["cmd", "dotnet", "dnx"];

    /// <summary>
    /// The program that matters to the user: for <c>cmd /c tia-mcp</c> it is <c>tia-mcp</c>.
    /// </summary>
    public string? Program =>
        Launchers.Contains(ServerProgram.GetName(Command))
            ? Arguments.FirstOrDefault(ServerProgram.IsServer) ?? Command
            : Command;

    /// <summary>
    /// Finds this server in the settings. Users who made the entry by hand may have chosen any name,
    /// so the program decides when the usual name is missing.
    /// </summary>
    public static McpServerEntry? FindThisServer(IEnumerable<McpServerEntry> entries)
    {
        var all = entries.ToList();
        return all.FirstOrDefault(entry => entry.Name == UsualName)
            ?? all.FirstOrDefault(entry => ServerProgram.IsServer(entry.Program));
    }

    public static IEnumerable<McpServerEntry> ReadAll(JsonObject servers) =>
        servers
            .Where(server => server.Value is JsonObject)
            .Select(server => Read(server.Key, (JsonObject)server.Value!));

    // OpenCode and MiMoCode keep the program and its arguments in one list.
    private static McpServerEntry Read(string name, JsonObject settings)
    {
        var environment = (settings["env"] ?? settings["environment"]) as JsonObject;
        if (settings["command"] is JsonArray parts)
        {
            var words = ReadStrings(parts);
            return new(name, words.FirstOrDefault(), [.. words.Skip(1)], environment);
        }

        var arguments = settings["args"] as JsonArray;
        return new(
            name,
            ReadString(settings["command"]),
            arguments is null ? [] : ReadStrings(arguments),
            environment
        );
    }

    public static string? ReadString(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static string[] ReadStrings(JsonArray array) =>
        [.. array.Select(ReadString).OfType<string>()];
}
