using TiaMcpServer.Contracts.Paths;
using TiaMcpServer.Tests.TestSupport;
using Xunit;

namespace TiaMcpServer.Tests.Contracts;

/// <summary>
/// On Windows, every <see cref="WindowsPathEmulation"/> member must agree with the real
/// <see cref="System.IO.Path"/>. Production on Windows calls the BCL, so this is what keeps the
/// Linux results of the rest of the suite honest.
/// </summary>
public sealed class WindowsPathParityTests
{
    public static TheoryData<string> Inputs()
    {
        var inputs = new TheoryData<string>();
        foreach (var row in WindowsPathCases.FullPaths)
            inputs.Add((string)row[0]);
        foreach (var row in WindowsPathCases.FullyQualified)
            inputs.Add((string)row[0]);
        foreach (var row in WindowsPathCases.Rooted)
            if (row[0] is string s)
                inputs.Add(s);
        foreach (var row in WindowsPathCases.PathRoots)
            if (row[0] is string s)
                inputs.Add(s);
        foreach (var row in WindowsPathCases.DirectoryNames)
            inputs.Add((string)row[0]);
        foreach (var row in WindowsPathCases.FileNames)
            inputs.Add((string)row[0]);
        foreach (var row in WindowsPathCases.Extensions)
            inputs.Add((string)row[0]);
        foreach (var input in WindowsPathCases.ParityOnly)
            inputs.Add(input);
        return inputs;
    }

    [WindowsTheory("BCL parity")]
    [MemberData(nameof(Inputs))]
    public void QueriesMatchTheBcl(string input)
    {
        Assert.Equal(
            Path.IsPathFullyQualified(input),
            WindowsPathEmulation.IsPathFullyQualified(input)
        );
        Assert.Equal(Path.IsPathRooted(input), WindowsPathEmulation.IsPathRooted(input));
        Assert.Equal(Path.GetPathRoot(input), WindowsPathEmulation.GetPathRoot(input));
        Assert.Equal(Path.GetDirectoryName(input), WindowsPathEmulation.GetDirectoryName(input));
        Assert.Equal(Path.GetFileName(input), WindowsPathEmulation.GetFileName(input));
        Assert.Equal(Path.GetExtension(input), WindowsPathEmulation.GetExtension(input));
        Assert.Equal(
            Path.GetFileNameWithoutExtension(input),
            WindowsPathEmulation.GetFileNameWithoutExtension(input)
        );
    }

    [WindowsTheory("BCL parity")]
    [MemberData(nameof(Inputs))]
    public void GetFullPathMatchesTheBclForFullyQualifiedInputs(string input)
    {
        // Inputs that need the working directory are rejected by design
        // (WindowsPathEmulationTests.Emulated_GetFullPath_RejectsPathsNeedingWorkingDirectory).
        if (!Path.IsPathFullyQualified(input))
            return;
        Assert.Equal(Path.GetFullPath(input), WindowsPathEmulation.GetFullPath(input));
    }

    [WindowsTheory("BCL parity")]
    [MemberData(nameof(WindowsPathCases.Combinations), MemberType = typeof(WindowsPathCases))]
    public void CombineMatchesTheBcl(string left, string right, string _) =>
        Assert.Equal(Path.Combine(left, right), WindowsPathEmulation.Combine(left, right));

    [WindowsFact("BCL parity")]
    public void InvalidCharSetsMatchTheBcl()
    {
        Assert.Equal(
            Path.GetInvalidFileNameChars().OrderBy(c => c),
            WindowsPathEmulation.GetInvalidFileNameChars().OrderBy(c => c)
        );
        Assert.Equal(
            Path.GetInvalidPathChars().OrderBy(c => c),
            WindowsPathEmulation.GetInvalidPathChars().OrderBy(c => c)
        );
    }

    [WindowsFact("BCL parity")]
    public void DevicePathsAreReturnedUnchanged()
    {
        // Documented limitation: \\?\ and \\.\ device paths are outside the emulation. No
        // engineering-path call site produces them; the emulation passes them through.
        Assert.Equal(@"\\?\C:\x", WindowsPathEmulation.GetFullPath(@"\\?\C:\x"));
    }
}
