using Velopack;
using Velopack.Locators;
using Velopack.Sources;

namespace TiaMcpServer.Setup;

/// <summary>
/// The copy that the installer made. Only such a copy updates itself and appears in the list of
/// installed apps of Windows; a copy from the release zip does neither.
/// </summary>
/// <remarks>
/// This is the only class that uses Velopack, so that the window also opens when somebody starts it
/// without the other files of the release.
/// </remarks>
internal sealed class InstalledProgram
{
    private readonly UpdateManager _updates;
    private UpdateInfo? _found;

    private InstalledProgram(SemanticVersion version)
    {
        Version = version.ToString();
        _updates = new UpdateManager(
            new GithubSource(UpdateSource, accessToken: null, prerelease: version.IsPrerelease)
        );
    }

    public string Version { get; }

    // The Windows test builds the window with the address of its own server.
    private static string UpdateSource =>
        typeof(InstalledProgram)
            .Assembly.GetCustomAttributes(
                typeof(System.Reflection.AssemblyMetadataAttribute),
                false
            )
            .Cast<System.Reflection.AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "UpdateSource")
            .Value;

    /// <summary>
    /// Has to run before anything else. While the installer, the updater or the uninstaller works, it
    /// starts this program without a window, and this method ends it.
    /// </summary>
    public static InstalledProgram? Start(ServerProgram server)
    {
        VelopackApp
            .Build()
            // Otherwise a downloaded update is installed at the next start, even while an AI app uses
            // the server.
            .SetAutoApplyOnStartup(false)
            .OnBeforeUninstallFastCallback(_ =>
                OwnConnections
                    .RemoveAsync(server.FilePath, server.RunAsync)
                    .Wait(TimeSpan.FromSeconds(25))
            )
            .Run();
        return VelopackLocator.Current.CurrentlyInstalledVersion is { } version
            ? new InstalledProgram(version)
            : null;
    }

    /// <summary>Returns the newer version, or null when this is the newest one.</summary>
    public async Task<string?> FindUpdateAsync()
    {
        _found = await _updates.CheckForUpdatesAsync();
        return _found?.TargetFullRelease.Version.ToString();
    }

    public Task DownloadUpdateAsync(Action<int> showPercent) =>
        _updates.DownloadUpdatesAsync(_found!, showPercent);

    /// <summary>Ends this program. The updater replaces the files and starts the new version.</summary>
    public void RestartWithUpdate() =>
        _updates.ApplyUpdatesAndRestart(
            _found!.TargetFullRelease,
            UpdateTexts.RestartArguments(Version)
        );
}
