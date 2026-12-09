using TiaMcpServer.Contracts.Paths;
using Xunit;

namespace TiaMcpServer.Tests.Contracts;

/// <summary>Windows path rules asserted on every OS, against the OS-independent emulation.</summary>
public sealed class WindowsPathEmulationTests
{
    [Theory]
    [MemberData(nameof(WindowsPathCases.FullPaths), MemberType = typeof(WindowsPathCases))]
    public void GetFullPath(string input, string expected) =>
        Assert.Equal(expected, WindowsPathEmulation.GetFullPath(input));

    [Theory]
    [MemberData(nameof(WindowsPathCases.FullyQualified), MemberType = typeof(WindowsPathCases))]
    public void IsPathFullyQualified(string input, bool expected) =>
        Assert.Equal(expected, WindowsPathEmulation.IsPathFullyQualified(input));

    [Theory]
    [MemberData(nameof(WindowsPathCases.Rooted), MemberType = typeof(WindowsPathCases))]
    public void IsPathRooted(string? input, bool expected) =>
        Assert.Equal(expected, WindowsPathEmulation.IsPathRooted(input));

    [Theory]
    [MemberData(nameof(WindowsPathCases.PathRoots), MemberType = typeof(WindowsPathCases))]
    public void GetPathRoot(string? input, string? expected) =>
        Assert.Equal(expected, WindowsPathEmulation.GetPathRoot(input));

    [Theory]
    [MemberData(nameof(WindowsPathCases.DirectoryNames), MemberType = typeof(WindowsPathCases))]
    public void GetDirectoryName(string input, string? expected) =>
        Assert.Equal(expected, WindowsPathEmulation.GetDirectoryName(input));

    [Theory]
    [MemberData(nameof(WindowsPathCases.FileNames), MemberType = typeof(WindowsPathCases))]
    public void GetFileName(string input, string expected) =>
        Assert.Equal(expected, WindowsPathEmulation.GetFileName(input));

    [Theory]
    [MemberData(nameof(WindowsPathCases.Extensions), MemberType = typeof(WindowsPathCases))]
    public void GetExtension(string input, string expected) =>
        Assert.Equal(expected, WindowsPathEmulation.GetExtension(input));

    [Theory]
    [MemberData(
        nameof(WindowsPathCases.FileNamesWithoutExtension),
        MemberType = typeof(WindowsPathCases)
    )]
    public void GetFileNameWithoutExtension(string input, string expected) =>
        Assert.Equal(expected, WindowsPathEmulation.GetFileNameWithoutExtension(input));

    [Theory]
    [MemberData(nameof(WindowsPathCases.Combinations), MemberType = typeof(WindowsPathCases))]
    public void Combine(string left, string right, string expected) =>
        Assert.Equal(expected, WindowsPathEmulation.Combine(left, right));

    [Fact]
    public void NullInputs_ReturnNull()
    {
        Assert.Null(WindowsPathEmulation.GetDirectoryName(null));
        Assert.Null(WindowsPathEmulation.GetFileName(null));
        Assert.Null(WindowsPathEmulation.GetExtension(null));
        Assert.Null(WindowsPathEmulation.GetFileNameWithoutExtension(null));
    }

    [Theory]
    [MemberData(
        nameof(WindowsPathCases.WorkingDirectoryDependent),
        MemberType = typeof(WindowsPathCases)
    )]
    public void Emulated_GetFullPath_RejectsPathsNeedingWorkingDirectory(string input) =>
        Assert.Throws<ArgumentException>(() => WindowsPathEmulation.GetFullPath(input));

    [Fact]
    public void Emulated_InvalidChars_MatchWindowsSets()
    {
        var control = Enumerable.Range(0, 32).Select(c => (char)c);
        Assert.Equal(
            new[] { '"', '<', '>', '|', ':', '*', '?', '\\', '/' }.Concat(control).OrderBy(c => c),
            WindowsPathEmulation.GetInvalidFileNameChars().OrderBy(c => c)
        );
        Assert.Equal(
            new[] { '|' }.Concat(control).OrderBy(c => c),
            WindowsPathEmulation.GetInvalidPathChars().OrderBy(c => c)
        );
    }
}
