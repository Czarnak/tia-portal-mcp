using System.Text.Json.Nodes;

namespace TiaMcpServer.Cli.Install;

internal static class ConfigFileClients
{
    private static readonly ConfigFileClient ClaudeDesktop = new(
        "Claude Desktop",
        FindClaudeDesktopFiles,
        BuildPlainEntry,
        "Quit Claude Desktop completely (right-click its icon next to the clock and choose Quit), then start it again.\n"
            + "If the change is missing afterwards, connect it once more while Claude Desktop is closed."
    );

    private static readonly ConfigFileClient Copilot = new(
        "GitHub Copilot in VS Code",
        FindCopilotFiles,
        BuildCopilotEntry,
        "Restart VS Code and start a new Copilot chat."
    );

    private static readonly ConfigFileClient Antigravity = new(
        "Antigravity",
        FindAntigravityFiles,
        BuildPlainEntry,
        "Restart Antigravity."
    );

    private static readonly ConfigFileClient OpenCode = new(
        "OpenCode",
        folders => FindMergedFiles(Path.Combine(GetConfigHome(folders), "opencode"), "opencode"),
        BuildOpenCodeEntry,
        "Restart OpenCode."
    )
    {
        Format = McpConfigFormat.OpenCode,
        MergesFiles = true,
        HasAddCommand = true,
    };

    // `mimo mcp add` only works with questions in a terminal, so the file is edited.
    private static readonly ConfigFileClient MiMoCode = new(
        "MiMoCode",
        folders =>
            FindMergedFiles(
                string.IsNullOrWhiteSpace(folders.MiMoCodeHome)
                    ? Path.Combine(GetConfigHome(folders), "mimocode")
                    : Path.Combine(folders.MiMoCodeHome, "config"),
                "mimocode"
            ),
        BuildOpenCodeEntry,
        "Restart MiMoCode."
    )
    {
        Format = McpConfigFormat.OpenCode,
        MergesFiles = true,
    };

    /// <summary>Returns null for a client whose configuration is not a JSON file of this kind.</summary>
    public static ConfigFileClient? Find(ClientKind client) =>
        client switch
        {
            ClientKind.ClaudeDesktop => ClaudeDesktop,
            ClientKind.Copilot => Copilot,
            ClientKind.Antigravity => Antigravity,
            ClientKind.OpenCode => OpenCode,
            ClientKind.MiMoCode => MiMoCode,
            _ => null,
        };

    // The folder depends on the version and on whether the app came from the Microsoft Store.
    // The app reads one of them and does not say which, so every existing one gets the entry.
    private static string[] FindClaudeDesktopFiles(UserFolders folders) =>
        new[]
        {
            Path.Combine(folders.AppData, "Claude"),
            Path.Combine(
                folders.LocalAppData,
                "Packages",
                "Claude_pzs8sxrjxfjjc",
                "LocalCache",
                "Roaming",
                "Claude"
            ),
            Path.Combine(folders.LocalAppData, "Claude-Data", "claude_pzs8sxrjxfjjc"),
        }
            .Where(Directory.Exists)
            .Select(folder => Path.Combine(folder, "claude_desktop_config.json"))
            .ToArray();

    // VS Code's own mcp.json has another format and is deprecated for Copilot. This file is the
    // one that Copilot reads itself, in VS Code and in the terminal.
    private static string[] FindCopilotFiles(UserFolders folders)
    {
        var copilotHome = string.IsNullOrWhiteSpace(folders.CopilotHome)
            ? Path.Combine(folders.UserProfile, ".copilot")
            : folders.CopilotHome;
        return AnyExists(
            copilotHome,
            Path.Combine(folders.AppData, "Code"),
            Path.Combine(folders.AppData, "Code - Insiders")
        )
            ? [Path.Combine(copilotHome, "mcp-config.json")]
            : [];
    }

    // Older versions read the file in the "antigravity" folder, so it is kept in step if it exists.
    private static string[] FindAntigravityFiles(UserFolders folders)
    {
        var gemini = Path.Combine(folders.UserProfile, ".gemini");
        var current = Path.Combine(gemini, "config");
        var older = Path.Combine(gemini, "antigravity");
        if (!AnyExists(current, older, Path.Combine(folders.AppData, "Antigravity")))
        {
            return [];
        }

        var olderFile = Path.Combine(older, "mcp_config.json");
        var currentFile = Path.Combine(current, "mcp_config.json");
        return File.Exists(olderFile) ? [currentFile, olderFile] : [currentFile];
    }

    private static string GetConfigHome(UserFolders folders) =>
        string.IsNullOrWhiteSpace(folders.XdgConfigHome)
            ? Path.Combine(folders.UserProfile, ".config")
            : folders.XdgConfigHome;

    // The app creates the folder when it starts for the first time, but no file in it.
    private static string[] FindMergedFiles(string folder, string app)
    {
        if (!Directory.Exists(folder))
        {
            return [];
        }

        var usualFile = Path.Combine(folder, $"{app}.json");
        string[] strongestFirst =
        [
            Path.Combine(folder, $"{app}.jsonc"),
            usualFile,
            Path.Combine(folder, "config.json"),
        ];
        var existing = strongestFirst.Where(File.Exists).ToArray();
        return existing.Length > 0 ? existing : [usualFile];
    }

    private static bool AnyExists(params string[] folders) => folders.Any(Directory.Exists);

    private static JsonObject BuildPlainEntry(McpLaunchSpec spec) =>
        new()
        {
            ["command"] = spec.ExecutablePath,
            ["args"] = new JsonArray([.. spec.Arguments.Select(argument => (JsonNode)argument)]),
        };

    // The same members that `opencode mcp add` writes, and "enabled", which the user may have set to
    // false in an older entry.
    private static JsonObject BuildOpenCodeEntry(McpLaunchSpec spec) =>
        new()
        {
            ["type"] = "local",
            ["command"] = new JsonArray([
                spec.ExecutablePath,
                .. spec.Arguments.Select(argument => (JsonNode)argument),
            ]),
            ["enabled"] = true,
        };

    // The same members that `copilot mcp add` writes. Copilot offers no tools without "tools".
    private static JsonObject BuildCopilotEntry(McpLaunchSpec spec)
    {
        var entry = BuildPlainEntry(spec);
        entry["type"] = "local";
        entry["tools"] = new JsonArray("*");
        return entry;
    }
}
