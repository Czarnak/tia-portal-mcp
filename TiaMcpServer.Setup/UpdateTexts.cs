namespace TiaMcpServer.Setup;

/// <summary>What the window says about a new version.</summary>
internal static class UpdateTexts
{
    public const string NotChecked =
        "New versions could not be looked up, because GitHub did not answer";

    private const string UpdatedFrom = "--updated-from";

    public static string DescribeAvailable(string version) => $"Version {version} is available";

    public static string DescribeHint(bool serverRuns) =>
        serverRuns
            ? "An AI app is using this program. Close your AI apps to update."
            : "Keep your AI apps closed until the new version opens. TIA Portal may ask again whether to allow the access.";

    public static string DescribeDownload(int percent) => $"Downloading the update... {percent} %";

    public const string StartedMeanwhile =
        "The update was not installed, because an AI app started this program again. Close your AI apps, then select Update once more.";

    public static ActionResult DescribeFailure(Exception error) =>
        new($"The update was not installed. {error.Message}", $"update: {error.GetType().Name}");

    /// <summary>The arguments that tell the next window which version it replaces.</summary>
    public static string[] RestartArguments(string currentVersion) => [UpdatedFrom, currentVersion];

    /// <summary>Returns null when this window was not started by an update.</summary>
    public static ActionResult? DescribeRestart(string[] arguments, string currentVersion)
    {
        if (arguments.Length != 2 || arguments[0] != UpdatedFrom)
        {
            return null;
        }

        // The old version starts again when its files could not be replaced.
        return arguments[1] == currentVersion
            ? new(
                $"The update could not be installed, and version {currentVersion} is still in use. Close your AI apps and try again. If that does not help, restart Windows first.",
                "update: old version started again"
            )
            : new(
                $"TIA Portal MCP was updated to {currentVersion}. Start your AI apps again. TIA Portal may ask again whether to allow the access. Choose \"Yes to all\".",
                "update: installed"
            );
    }
}
