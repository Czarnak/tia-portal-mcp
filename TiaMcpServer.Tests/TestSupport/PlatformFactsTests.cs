using Xunit;

namespace TiaMcpServer.Tests.TestSupport;

public sealed class PlatformFactsTests
{
    [Fact]
    public void WindowsFact_SkipsOnlyOffWindows() =>
        Assert.Equal(
            OperatingSystem.IsWindows() ? null : "Windows-only: registry",
            new WindowsFactAttribute("registry").Skip
        );

    [Fact]
    public void WindowsTheory_SkipsOnlyOffWindows() =>
        Assert.Equal(
            OperatingSystem.IsWindows() ? null : "Windows-only: registry",
            new WindowsTheoryAttribute("registry").Skip
        );

    [Fact]
    public void RequiresPwsh_SkipsOnlyWithoutPwsh() =>
        Assert.Equal(
            PlatformFacts.PwshAvailable ? null : "Requires pwsh: coverage script",
            new RequiresPwshFactAttribute("coverage script").Skip
        );

    [Fact]
    public void RequiresPwshTheory_SkipsOnlyWithoutPwsh() =>
        Assert.Equal(
            PlatformFacts.PwshAvailable ? null : "Requires pwsh: coverage script",
            new RequiresPwshTheoryAttribute("coverage script").Skip
        );
}
