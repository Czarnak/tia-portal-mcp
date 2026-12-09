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
        if (OperatingSystem.IsWindows())
            return;
        Assert.True(WindowsPath.IsNativeUnixPath("/tmp/x/A.ap21"));
        Assert.True(WindowsPath.IsPathFullyQualified("/tmp/x/A.ap21"));
        Assert.Equal("/tmp/A.ap21", WindowsPath.GetFullPath("/tmp/x/../A.ap21"));
        Assert.Equal("A.ap21", WindowsPath.GetFileName("/tmp/x/A.ap21"));
        Assert.Equal("/tmp/x", WindowsPath.GetDirectoryName("/tmp/x/A.ap21"));
        Assert.Equal("/tmp/x/A.ap21", WindowsPath.Combine("/tmp/x", "A.ap21"));
    }

    [Fact]
    public void Combine_NativeRootWithWindowsRelativePart_UsesNativeSeparators()
    {
        if (OperatingSystem.IsWindows())
            return;
        Assert.Equal("/tmp/ws/missing/nested", WindowsPath.Combine("/tmp/ws", @"missing\nested"));
    }

    [Fact]
    public void GetFullPath_RelativePath_ResolvesAgainstTheWorkingDirectory()
    {
        // Windows resolves a plain relative path against the working directory; off Windows the
        // native working directory stands in, so keyword paths (FakeWorker "echo") canonicalize alike.
        Assert.Equal(Path.GetFullPath("echo"), WindowsPath.GetFullPath("echo"));
        Assert.Equal(
            Path.GetFullPath(Path.Combine("Projects", "A.ap21")),
            WindowsPath.GetFullPath(@"Projects\A.ap21")
        );
    }

    [Fact]
    public void GetFullPath_DriveRelativeOrRootedWithoutDrive_IsRejectedOffWindows()
    {
        if (OperatingSystem.IsWindows())
            return;
        Assert.Throws<ArgumentException>(() => WindowsPath.GetFullPath("C:A.ap21"));
        Assert.Throws<ArgumentException>(() => WindowsPath.GetFullPath(@"\A.ap21"));
    }

    [Fact]
    public void FullNameOf_OpennessFileInfo_KeepsItsWindowsMeaning()
    {
        // Openness hands out FileInfo/DirectoryInfo for Windows locations. On Windows this is
        // FullName; off Windows FullName would prefix the working directory to "C:\...".
        Assert.Equal(
            @"C:\Libs\Lib.al21",
            WindowsPath.FullNameOf(new FileInfo(@"C:\Libs\Lib.al21"))
        );
        Assert.Equal(@"C:\Work\Vci", WindowsPath.FullNameOf(new DirectoryInfo(@"C:\Work\Vci")));
        Assert.Null(WindowsPath.FullNameOf(null));
        var native = Path.Combine(Path.GetTempPath(), "x.al21");
        Assert.Equal(new FileInfo(native).FullName, WindowsPath.FullNameOf(new FileInfo(native)));
    }

    [Fact]
    public void RequiredFullNameOf_NullThrowsLikeTheFullNameItReplaces()
    {
        // Sites that read a non-null Openness location (workspace.RootPath.FullName) must keep
        // throwing NullReferenceException on null, as before the WindowsPath migration.
        Assert.Throws<NullReferenceException>(() => WindowsPath.RequiredFullNameOf(null!));
        Assert.Equal(
            @"C:\Work\Vci",
            WindowsPath.RequiredFullNameOf(new DirectoryInfo(@"C:\Work\Vci"))
        );
    }

    [Fact]
    public void UncWithForwardSlashes_IsNotNative() =>
        Assert.False(WindowsPath.IsNativeUnixPath("//server/share/A.ap21"));

    [Fact]
    public void SeparatorFor_MatchesPathKind()
    {
        Assert.Equal('\\', WindowsPath.SeparatorFor(@"C:\x"));
        Assert.Equal(OperatingSystem.IsWindows() ? '\\' : '/', WindowsPath.SeparatorFor("/tmp/x"));
    }

    [Fact]
    public void TrimEndingSeparators_TrimsBothKinds() =>
        Assert.Equal(@"C:\Projects", WindowsPath.TrimEndingSeparators(@"C:\Projects\/"));

    [Fact]
    public void PathsEqual_IgnoresCaseTrailingSeparatorsAndDotSegments()
    {
        Assert.True(WindowsPath.PathsEqual(@"C:\Projects\", @"c:\projects\sub\.."));
        Assert.False(WindowsPath.PathsEqual(@"C:\Projects\A", @"C:\Projects\B"));
    }
}
