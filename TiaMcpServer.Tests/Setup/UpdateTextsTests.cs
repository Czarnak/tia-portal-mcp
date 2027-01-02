using TiaMcpServer.Setup;
using Xunit;

namespace TiaMcpServer.Tests.Setup;

public sealed class UpdateTextsTests
{
    [Fact]
    public void Hint_WhileTheServerRuns_SaysWhatToClose() =>
        Assert.Equal(
            "An AI app is using this program. Close your AI apps to update.",
            UpdateTexts.DescribeHint(serverRuns: true)
        );

    [Fact]
    public void Hint_WhenNothingRuns_AnnouncesTheQuestionOfTiaPortal() =>
        Assert.Contains(
            "TIA Portal may ask again",
            UpdateTexts.DescribeHint(serverRuns: false),
            StringComparison.Ordinal
        );

    [Fact]
    public void Restart_WithAnotherVersion_IsSuccessful() =>
        Assert.StartsWith(
            "TIA Portal MCP was updated to 4.9.0. Start your AI apps again.",
            UpdateTexts.DescribeRestart(["--updated-from", "4.8.0"], "4.9.0")!.Message,
            StringComparison.Ordinal
        );

    // Velopack starts the old version again when it cannot replace the files.
    [Fact]
    public void Restart_WithTheSameVersion_IsAFailure() =>
        Assert.StartsWith(
            "The update could not be installed, and version 4.8.0 is still in use.",
            UpdateTexts.DescribeRestart(["--updated-from", "4.8.0"], "4.8.0")!.Message,
            StringComparison.Ordinal
        );

    [Theory]
    [InlineData]
    [InlineData("--updated-from")]
    [InlineData("--something", "4.8.0")]
    public void AnyOtherStart_SaysNothing(params string[] arguments) =>
        Assert.Null(UpdateTexts.DescribeRestart(arguments, "4.9.0"));
}
