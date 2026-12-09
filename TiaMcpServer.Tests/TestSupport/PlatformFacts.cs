using Xunit;

namespace TiaMcpServer.Tests.TestSupport;

/// <summary>
/// Platform facts behind the skip markers below. A skip is only for a test whose subject is
/// the platform itself (registry, SIDs, cmd.exe, mandatory file locks) or an external tool the
/// test exists to exercise; everything else must run on every OS.
/// </summary>
internal static class PlatformFacts
{
    private static readonly Lazy<bool> Pwsh = new(() =>
        IsOnPath(OperatingSystem.IsWindows() ? "pwsh.exe" : "pwsh")
    );

    public static bool PwshAvailable => Pwsh.Value;

    public static string? WindowsOnlySkip(string subject) =>
        OperatingSystem.IsWindows() ? null : $"Windows-only: {subject}";

    public static string? RequiresPwshSkip(string subject) =>
        PwshAvailable ? null : $"Requires pwsh: {subject}";

    private static bool IsOnPath(string fileName) =>
        (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Any(directory => File.Exists(Path.Combine(directory, fileName)));
}

/// <summary>A fact about Windows itself; skipped with <c>Windows-only: subject</c> elsewhere.</summary>
public sealed class WindowsFactAttribute : FactAttribute
{
    public WindowsFactAttribute(string subject) => Skip = PlatformFacts.WindowsOnlySkip(subject);
}

/// <summary>A theory about Windows itself; skipped with <c>Windows-only: subject</c> elsewhere.</summary>
public sealed class WindowsTheoryAttribute : TheoryAttribute
{
    public WindowsTheoryAttribute(string subject) => Skip = PlatformFacts.WindowsOnlySkip(subject);
}

/// <summary>A fact that runs a repository PowerShell script; skipped when <c>pwsh</c> is not on PATH.</summary>
public sealed class RequiresPwshFactAttribute : FactAttribute
{
    public RequiresPwshFactAttribute(string subject) =>
        Skip = PlatformFacts.RequiresPwshSkip(subject);
}

/// <summary>A theory that runs a repository PowerShell script; skipped when <c>pwsh</c> is not on PATH.</summary>
public sealed class RequiresPwshTheoryAttribute : TheoryAttribute
{
    public RequiresPwshTheoryAttribute(string subject) =>
        Skip = PlatformFacts.RequiresPwshSkip(subject);
}
