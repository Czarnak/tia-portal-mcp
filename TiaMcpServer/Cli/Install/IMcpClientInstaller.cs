namespace TiaMcpServer.Cli.Install;

internal interface IMcpClientInstaller
{
    ClientKind Client { get; }

    Task<ClientDetectionResult> DetectAsync(
        Func<string, ExecutableResolutionResult> resolveClientExe,
        CancellationToken cancellationToken
    );

    NativeCommand BuildInstallCommand(
        InstallOptions options,
        McpLaunchSpec spec,
        Func<string, ExecutableResolutionResult> resolveClientExe
    );

    NativeCommand? BuildVerificationCommand(InstallOptions options, McpLaunchSpec spec);

    /// <summary>
    /// Returns null when the client has no such command. It is then listed in
    /// <see cref="ConfigFileClients"/>, so that its file is edited.
    /// </summary>
    NativeCommand? BuildRemoveCommand(string serverName) => null;

    /// <summary>True when the client refuses to add a name that it already has.</summary>
    bool RefusesExistingName => false;
}
