using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace TiaMcpServer.Cli.Install;

/// <summary>
/// Changes one server in an AI app's JSON configuration. The file belongs to the user, so a change
/// is planned first (which also reads and checks the file) and written only by
/// <see cref="McpConfigEdit.Apply"/>, and a file that cannot be read without losing anything is refused.
/// </summary>
internal static class McpConfigFile
{
    private const string ServersKey = "mcpServers";

    // These say how the app starts the server. Any other member, such as env, is the user's.
    private static readonly string[] LaunchKeys = ["type", "command", "args"];

    // Comments and duplicate names stay errors: rewriting the file would silently drop them.
    private static readonly JsonDocumentOptions ReadOptions = new()
    {
        AllowDuplicateProperties = false,
    };

    // The default encoder writes "Ł" as "\u0141", which is valid but unreadable in a path.
    internal static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Returns the entry of a server, or null when the file has none or does not exist.</summary>
    public static JsonObject? FindServer(string path, string serverName)
    {
        var root = Read(path);
        return root[ServersKey] is null ? null : GetServers(root, path)[serverName] as JsonObject;
    }

    public static McpConfigEdit PlanSet(string path, string serverName, JsonObject entry)
    {
        var root = Read(path);
        var before = root.DeepClone();
        if (root[ServersKey] is null)
        {
            root[ServersKey] = new JsonObject();
        }

        var servers = GetServers(root, path);
        if (servers[serverName] is JsonObject existing && existing.ContainsKey("command"))
        {
            foreach (var (key, value) in entry)
            {
                if (LaunchKeys.Contains(key) || !existing.ContainsKey(key))
                {
                    existing[key] = value?.DeepClone();
                }
            }
        }
        else
        {
            servers[serverName] = entry.DeepClone();
        }

        return Plan(path, before, root);
    }

    public static McpConfigEdit PlanRemove(string path, string serverName)
    {
        var root = Read(path);
        var before = root.DeepClone();
        if (root[ServersKey] is not null)
        {
            GetServers(root, path).Remove(serverName);
        }

        return Plan(path, before, root);
    }

    private static McpConfigEdit Plan(string path, JsonNode before, JsonNode after) =>
        new(path, JsonNode.DeepEquals(before, after) ? null : after.ToJsonString(WriteOptions));

    private static JsonObject Read(string path)
    {
        if (!File.Exists(path))
        {
            return new JsonObject();
        }

        try
        {
            var text = File.ReadAllText(path);
            if (string.IsNullOrWhiteSpace(text))
            {
                return new JsonObject();
            }

            return JsonNode.Parse(text, documentOptions: ReadOptions) as JsonObject
                ?? throw new McpConfigFileException(path, "The content is not a JSON object.");
        }
        catch (JsonException ex)
        {
            throw new McpConfigFileException(path, $"It is not valid JSON. {ex.Message}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new McpConfigFileException(path, ex.Message);
        }
    }

    private static JsonObject GetServers(JsonObject root, string path) =>
        root[ServersKey] as JsonObject
        ?? throw new McpConfigFileException(path, $"\"{ServersKey}\" is not a JSON object.");
}

/// <param name="NewText">The whole new content, or null when nothing has to change.</param>
internal sealed record McpConfigEdit(string Path, string? NewText)
{
    public bool Changed => NewText is not null;

    /// <summary>Writes the change and returns the backup path, or null if no file was replaced.</summary>
    public string? Apply()
    {
        if (NewText is null)
        {
            return null;
        }

        // Write beside the file and swap, so the app never sees a half-written configuration.
        var temporary = $"{Path}.{Guid.NewGuid():N}.tmp";
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
            File.WriteAllText(temporary, NewText);
            if (!File.Exists(Path))
            {
                File.Move(temporary, Path);
                return null;
            }

            var backup = $"{Path}.{DateTime.Now:yyyyMMdd-HHmmss-fff}.bak";
            File.Replace(temporary, Path, backup, ignoreMetadataErrors: true);
            return backup;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // File.Delete ignores a missing file, but not a missing folder.
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }

            throw new McpConfigFileException(Path, ex.Message);
        }
    }
}

/// <summary>
/// The one error of this file. It always names the configuration file, because several Windows
/// errors, such as a lock held by another app, do not.
/// </summary>
internal sealed class McpConfigFileException(string path, string reason)
    : Exception($"The configuration file was not changed.\n  File: {path}\n  Reason: {reason}")
{
    public string Reason => reason;
}
