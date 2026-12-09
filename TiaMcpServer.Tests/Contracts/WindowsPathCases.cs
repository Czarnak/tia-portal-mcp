using Xunit;

namespace TiaMcpServer.Tests.Contracts;

/// <summary>
/// One input table for <c>WindowsPathEmulation</c>. The expected values are what Windows
/// <see cref="System.IO.Path"/> returns on .NET 10; <see cref="WindowsPathEmulationTests"/>
/// asserts them on every OS and <see cref="WindowsPathParityTests"/> re-derives them from the
/// real BCL on Windows, so a wrong literal here turns Windows CI red.
/// </summary>
public static class WindowsPathCases
{
    public static TheoryData<string, string> FullPaths =>
        new()
        {
            { @"C:\Projects\A.ap21", @"C:\Projects\A.ap21" },
            { @"C:/Projects/Sub/../A.ap21", @"C:\Projects\A.ap21" },
            { @"C:\Projects\.\A.ap21", @"C:\Projects\A.ap21" },
            { @"C:\Projects\\A.ap21", @"C:\Projects\A.ap21" },
            { @"C:\..\A.ap21", @"C:\A.ap21" },
            { @"\\server\share\dir\..\A.ap21", @"\\server\share\A.ap21" },
            { @"\\server\share\..\A.ap21", @"\\server\share\A.ap21" },
            { @"C:\Projects\", @"C:\Projects\" },
            { @"c:\x", @"c:\x" },
        };

    public static TheoryData<string, bool> FullyQualified =>
        new()
        {
            { @"C:\x", true },
            { "C:/x", true },
            { @"\\s\sh\x", true },
            { "//s/sh/x", true },
            { "C:x", false },
            { @"\x", false },
            { @"x\y", false },
            { "", false },
        };

    public static TheoryData<string?, bool> Rooted =>
        new()
        {
            { @"C:\x", true },
            { "C:x", true },
            { "C:", true },
            { @"\x", true },
            { "x", false },
            { null, false },
        };

    public static TheoryData<string?, string?> PathRoots =>
        new()
        {
            { @"C:\Projects\A.ap21", @"C:\" },
            { @"\\server\share\dir", @"\\server\share" },
            { "C:x", "C:" },
            { @"\x", @"\" },
            { @"x\y", "" },
            { null, null },
        };

    public static TheoryData<string, string?> DirectoryNames =>
        new()
        {
            { @"C:\Projects\A.ap21", @"C:\Projects" },
            { "C:/Projects/A.ap21", @"C:\Projects" },
            { @"C:\A.ap21", @"C:\" },
            { @"C:\", null },
            { @"\\server\share\A.ap21", @"\\server\share" },
        };

    public static TheoryData<string, string> FileNames =>
        new()
        {
            { @"C:\Projects\A.ap21", "A.ap21" },
            { "C:/Projects/A.ap21", "A.ap21" },
            { "C:A.ap21", "A.ap21" },
            { @"C:\Projects\", "" },
        };

    public static TheoryData<string, string> Extensions =>
        new()
        {
            { @"C:\x\A.AP21", ".AP21" },
            { @"C:\Pro.jects\A", "" },
            { @"C:\x\A.", "" },
        };

    public static TheoryData<string, string> FileNamesWithoutExtension =>
        new() { { @"C:\x\A.ap21", "A" } };

    public static TheoryData<string, string, string> Combinations =>
        new()
        {
            { @"C:\Projects", "A.ap21", @"C:\Projects\A.ap21" },
            { @"C:\Projects\", "A.ap21", @"C:\Projects\A.ap21" },
            { @"C:\Projects", @"D:\B.ap21", @"D:\B.ap21" },
            {
                @"C:\Program Files\Siemens\Automation\Portal V21",
                @"PublicAPI\V21\net48",
                @"C:\Program Files\Siemens\Automation\Portal V21\PublicAPI\V21\net48"
            },
        };

    /// <summary>Paths that need the Windows working directory or drive state to resolve.</summary>
    public static TheoryData<string> WorkingDirectoryDependent =>
        new() { @"Projects\A.ap21", "C:A.ap21", @"\A.ap21" };

    /// <summary>Edge cases with no literal here: Windows CI compares them with the BCL directly.</summary>
    public static TheoryData<string> ParityOnly =>
        new()
        {
            @"C:\Projects\A.ap21.",
            @"C:\Projects\A.ap21 ",
            @"C:\dir.\A.ap21",
            @"C:\x/y\z",
            @"\\server\share",
            "//server/share/dir",
            @"C:\Projects\..\..\A.ap21",
        };
}
