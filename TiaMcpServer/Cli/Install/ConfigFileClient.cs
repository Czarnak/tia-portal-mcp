using System.Text.Json.Nodes;

namespace TiaMcpServer.Cli.Install;

/// <summary>
/// An AI app without a command of its own to register a server, so the installer edits the app's
/// JSON configuration. Apps that have one implement <see cref="IMcpClientInstaller"/> instead.
/// </summary>
/// <param name="FindConfigFiles">
/// Returns the files to change, which may not exist yet, or nothing when the app is not installed.
/// </param>
/// <param name="NextStep">What the user has to do before the app sees the change.</param>
internal sealed record ConfigFileClient(
    string Name,
    Func<UserFolders, IReadOnlyList<string>> FindConfigFiles,
    Func<McpLaunchSpec, JsonObject> BuildEntry,
    string NextStep
);
