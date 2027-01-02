using System.Text.Json.Nodes;

namespace TiaMcpServer.Cli.Install;

/// <summary>
/// An AI app whose JSON configuration this program reads and edits. Apps that are registered through
/// a command of their own implement <see cref="IMcpClientInstaller"/>.
/// </summary>
/// <param name="FindConfigFiles">
/// Returns the files of the app, which may not exist yet, or nothing when the app is not installed.
/// </param>
/// <param name="NextStep">What the user has to do before the app sees the change.</param>
internal sealed record ConfigFileClient(
    string Name,
    Func<UserFolders, IReadOnlyList<string>> FindConfigFiles,
    Func<McpLaunchSpec, JsonObject> BuildEntry,
    string NextStep
)
{
    public McpConfigFormat Format { get; init; } = McpConfigFormat.Standard;

    /// <summary>
    /// True when the app reads all its files and the first one wins, so one entry is enough. Other
    /// apps read only one of them and do not say which, so each file needs the entry.
    /// </summary>
    public bool MergesFiles { get; init; }

    /// <summary>
    /// True when a command of the app adds a server. It is preferred, because it also works in a
    /// file with comments, which an edit by this program would delete.
    /// </summary>
    public bool HasAddCommand { get; init; }
}
