using TiaMcpServer.Contracts.Paths;
using Xunit;

namespace TiaMcpServer.Tests.Contracts;

/// <summary>Dispatch of <see cref="WindowsPath"/> between the BCL and the emulation.</summary>
public sealed class WindowsPathTests
{
    [Fact]
    public void WindowsShapedPaths_UseWindowsRulesOnEveryOs()
    {
        Assert.True(WindowsPath.IsPathFullyQualified(@"C:\Projects\A.ap21"));
        Assert.Equal(@"C:\Projects\A.ap21", WindowsPath.GetFullPath(@"C:/Projects/Sub/../A.ap21"));
        Assert.Equal("A.ap21", WindowsPath.GetFileName(@"C:\Projects\A.ap21"));
        Assert.Equal(@"C:\Projects", WindowsPath.GetDirectoryName(@"C:\Projects\A.ap21"));
    }

    [Fact]
    public void NativeUnixPath_UsesHostRules()
    {
        if (OperatingSystem.IsWindows()) return;
        Assert.True(WindowsPath.IsNativeUnixPath("/tmp/x/A.ap21"));
        Assert.True(WindowsPath.IsPathFullyQualified("/tmp/x/A.ap21"));
        Assert.Equal("/tmp/A.ap21", WindowsPath.GetFullPath("/tmp/x/../A.ap21"));
        Assert.Equal("A.ap21", WindowsPath.GetFileName("/tmp/x/A.ap21"));
        Assert.Equal("/tmp/x", WindowsPath.GetDirectoryName("/tmp/x/A.ap21"));
        Assert.Equal("/tmp/x/A.ap21", WindowsPath.Combine("/tmp/x", "A.ap21"));
    }

    [Fact]
    public void UncWithForwardSlashes_IsNotNative()
        => Assert.False(WindowsPath.IsNativeUnixPath("//server/share/A.ap21"));

    [Fact]
    public void SeparatorFor_MatchesPathKind()
    {
        Assert.Equal('\\', WindowsPath.SeparatorFor(@"C:\x"));
        Assert.Equal(OperatingSystem.IsWindows() ? '\\' : '/', WindowsPath.SeparatorFor("/tmp/x"));
    }

    [Fact]
    public void TrimEndingSeparators_TrimsBothKinds()
        => Assert.Equal(@"C:\Projects", WindowsPath.TrimEndingSeparators(@"C:\Projects\/"));

    [Fact]
    public void PathsEqual_IgnoresCaseTrailingSeparatorsAndDotSegments()
    {
        Assert.True(WindowsPath.PathsEqual(@"C:\Projects\", @"c:\projects\sub\.."));
        Assert.False(WindowsPath.PathsEqual(@"C:\Projects\A", @"C:\Projects\B"));
    }
}
