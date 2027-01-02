using System.Text.Json.Nodes;
using Tomlyn;
using Tomlyn.Model;

namespace TiaMcpServer.Cli.Install;

/// <summary>
/// Reads the servers of Codex from its TOML file. <c>codex mcp get</c> would return them too, but it
/// fails in the same way for a missing entry and for a Codex that cannot start or read its settings.
/// </summary>
internal static class CodexConfigFile
{
    public static IReadOnlyList<McpServerEntry> ReadServers(string path)
    {
        if (!File.Exists(path))
        {
            return [];
        }

        try
        {
            var root = TomlSerializer.Deserialize<TomlTable>(File.ReadAllText(path));
            return
                root is not null
                && root.TryGetValue("mcp_servers", out var servers)
                && ToJson(servers) is JsonObject entries
                ? [.. McpServerEntry.ReadAll(entries)]
                : [];
        }
        catch (TomlException ex)
        {
            throw new McpConfigFileException(path, $"It is not valid TOML. {ex.Message}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new McpConfigFileException(path, ex.Message);
        }
    }

    // An entry needs only texts, lists and tables. Anything else, such as a number, is left out.
    private static JsonNode? ToJson(object? value) =>
        value switch
        {
            TomlTable table => new JsonObject(
                table.Select(member => KeyValuePair.Create(member.Key, ToJson(member.Value)))
            ),
            TomlArray array => new JsonArray([.. array.Select(ToJson)]),
            string text => JsonValue.Create(text),
            _ => null,
        };
}
