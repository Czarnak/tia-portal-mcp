namespace TiaMcpServer.Cli.Install;

/// <summary>
/// The names of this program: <c>tia-mcp</c> as a .NET tool and <c>TiaMcpServer</c> in the release zip
/// and as a package.
/// </summary>
internal static class ServerProgram
{
    public static bool IsServer(string? path) => GetName(path) is "tia-mcp" or "tiamcpserver";

    /// <summary>Returns the file name in lower case, without its folder and extension.</summary>
    public static string? GetName(string? path) =>
        // Windows paths are also read on other systems, where \ does not separate folders.
        Path.GetFileNameWithoutExtension(path?.Replace('\\', '/'))?.ToLowerInvariant();
}
