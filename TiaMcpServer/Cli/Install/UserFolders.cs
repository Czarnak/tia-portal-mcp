namespace TiaMcpServer.Cli.Install;

/// <summary>The folders of the current user that AI apps keep their configuration in.</summary>
internal sealed record UserFolders(
    string UserProfile,
    string AppData,
    string LocalAppData,
    string? CopilotHome
)
{
    public static UserFolders FromEnvironment() =>
        new(
            Get(Environment.SpecialFolder.UserProfile),
            Get(Environment.SpecialFolder.ApplicationData),
            Get(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetEnvironmentVariable("COPILOT_HOME")
        );

    // Without DoNotVerify a missing folder comes back as "", which would become a relative path.
    private static string Get(Environment.SpecialFolder folder) =>
        Environment.GetFolderPath(folder, Environment.SpecialFolderOption.DoNotVerify);
}
