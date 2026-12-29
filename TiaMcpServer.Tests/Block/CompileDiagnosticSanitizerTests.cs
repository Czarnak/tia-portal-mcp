using TiaMcpServer.OpennessWorker.Openness.Block;
using Xunit;

namespace TiaMcpServer.Tests.Block;

public class CompileDiagnosticSanitizerTests
{
    [Theory]
    [InlineData("Source tia-mcp-import-0123abcd not found.", "Source [removed] not found.")]
    [InlineData("tia-mcp-source-ff00.scl", "[removed]")]
    [InlineData("Node TIA-MCP-Source-1 failed", "Node [removed] failed")]
    public void SanitizerRemovesStagingNames(string input, string expected)
    {
        // Catches: worker staging/temp names reaching a caller through compiler text.
        var sanitized = CompileDiagnosticSanitizer.Sanitize(input, out var removed);

        Assert.Equal(expected, sanitized);
        Assert.True(removed);
    }

    [Theory]
    [InlineData(@"File C:\Users\me\tmp\a.xml is locked.", "File [removed] is locked.")]
    [InlineData("File c:/Users/me/a.xml is locked.", "File [removed] is locked.")]
    [InlineData(@"Share \\server\share\dir\x.scl missing", "Share [removed] missing")]
    [InlineData(@"Cannot open C:\Users\Jane Doe\CustomerA\Plant.ap21", "Cannot open [removed]")]
    [InlineData(@"Share \\host\Team Share\Line 1\My Block.scl missing", "Share [removed] missing")]
    [InlineData("File c:/My Jobs/Line 1/Plant A.ap21 is locked.", "File [removed] is locked.")]
    [InlineData(
        @"Folder D:\Customer Jobs\Plant A: access denied",
        "Folder [removed]: access denied"
    )]
    [InlineData(
        @"Folder D:\Jobs\Line 1.0 ClientA: access denied",
        "Folder [removed]: access denied"
    )]
    [InlineData(@"Folder \\host\Jobs\Line 1.0 ClientA", "Folder [removed]")]
    [InlineData(
        @"Compare C:\Job A\a.xml and \\host\Share B\b.xml.",
        "Compare [removed] and [removed]."
    )]
    [InlineData(@"Quoted 'D:\My Docs\a b.xml' here", "Quoted '[removed]' here")]
    [InlineData("Quoted \"E:\\x y\\z\" here", "Quoted \"[removed]\" here")]
    public void SanitizerRemovesDriveAndUncPaths(string input, string expected)
    {
        // Catches: local filesystem paths (both slash styles, UNC, quoted with spaces) leaking.
        var sanitized = CompileDiagnosticSanitizer.Sanitize(input, out var removed);

        Assert.Equal(expected, sanitized);
        Assert.True(removed);
    }

    [Theory]
    [InlineData("Main (FC1)")]
    [InlineData("Group/Sub")]
    [InlineData("Tag #X not defined.")]
    [InlineData("Network 3: A:=B; ratio 1:2")]
    [InlineData("Expression expected.")]
    [InlineData("")]
    public void SanitizerKeepsProjectLabels(string input)
    {
        // Catches: over-eager removal of ordinary project-relative compiler text.
        var sanitized = CompileDiagnosticSanitizer.Sanitize(input, out var removed);

        Assert.Same(input, sanitized);
        Assert.False(removed);
    }

    [Fact]
    public void SanitizerReplacesControlCharactersWithoutReportingRemoval()
    {
        var sanitized = CompileDiagnosticSanitizer.Sanitize("a\r\nb\tc", out var removed);

        Assert.Equal("a  b c", sanitized);
        Assert.False(removed);
    }
}
