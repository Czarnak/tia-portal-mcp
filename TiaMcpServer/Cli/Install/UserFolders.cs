namespace TiaMcpServer.Cli.Install;

/// <summary>The folders of the current user that AI apps keep their configuration in.</summary>
internal sealed record UserFolders(
    string UserProfile,
    string AppData,
    string LocalAppData,
    string? CopilotHome,
    string? ClaudeConfigDir = null,
    string? CodexHome = null,
    string? XdgConfigHome = null,
    string? MiMoCodeHome = null
)
{
    public static UserFolders FromEnvironment() =>
        new(
            Get(Environment.SpecialFolder.UserProfile),
            Get(Environment.SpecialFolder.ApplicationData),
            Get(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetEnvironmentVariable("COPILOT_HOME"),
            Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR"),
            Environment.GetEnvironmentVariable("CODEX_HOME"),
            Environment.GetEnvironmentVariable("XDG_CONFIG_HOME"),
            Environment.GetEnvironmentVariable("MIMOCODE_HOME")
        );

    // Without DoNotVerify a missing folder comes back as "", which would become a relative path.
    private static string Get(Environment.SpecialFolder folder) =>
        Environment.GetFolderPath(folder, Environment.SpecialFolderOption.DoNotVerify);
}
