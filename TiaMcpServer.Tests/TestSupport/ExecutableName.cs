namespace TiaMcpServer.Tests.TestSupport;

/// <summary>
/// File name of a built .NET apphost: the SDK emits <c>name.exe</c> on Windows and an
/// extensionless <c>name</c> elsewhere.
/// </summary>
internal static class ExecutableName
{
    public static string For(string baseName)
        => OperatingSystem.IsWindows() ? baseName + ".exe" : baseName;
}
