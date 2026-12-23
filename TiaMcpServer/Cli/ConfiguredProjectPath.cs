using TiaMcpServer.Contracts.Paths;
using TiaMcpServer.Contracts.Project;

namespace TiaMcpServer.Cli;

/// <summary>
/// The one rule for a configured project path: the startup <c>--project</c> option or
/// <see cref="EnvVar"/>, and the path <c>bind_project</c> asserts.
/// </summary>
internal static class ConfiguredProjectPath
{
    public const string EnvVar = "TIA_MCP_PROJECT_PATH";

    /// <summary>Returns null when valid, otherwise an error to prefix with the value's source.</summary>
    public static string? Validate(string? path) =>
        !string.IsNullOrWhiteSpace(path)
        && WindowsPath.IsPathFullyQualified(path)
        && (TiaFileExtensions.IsProject(path) || TiaFileExtensions.IsMultiuserProject(path))
            ? null
            : "must be an absolute .ap21, .ap21_1, .amc21 or .amc21_1 engineering path.";
}
