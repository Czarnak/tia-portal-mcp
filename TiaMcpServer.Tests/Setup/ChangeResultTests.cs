using TiaMcpServer.Setup;
using Xunit;

namespace TiaMcpServer.Tests.Setup;

public sealed class ChangeResultTests
{
    private static ServerAnswer Answer(int exitCode, string output, string error = "") =>
        new(exitCode, output, error);

    [Fact]
    public void Connected_ShowsTheNextStepOfTheApp() =>
        Assert.Equal(
            "Claude Desktop is connected. Quit it, then start it again.",
            ChangeResult
                .DescribeConnect(
                    "Claude Desktop",
                    Answer(0, """{"success":true,"nextStep":"Quit it, then start it again."}""")
                )
                .Message
        );

    [Fact]
    public void ConnectedWithoutNextStep_SaysToRestart() =>
        Assert.Equal(
            "Codex is connected. Restart Codex.",
            ChangeResult.DescribeConnect("Codex", Answer(0, """{"success":true}""")).Message
        );

    [Fact]
    public void Disconnected_SaysToRestart() =>
        Assert.Equal(
            "Codex is disconnected. Restart Codex.",
            ChangeResult.DescribeDisconnect("Codex", Answer(0, """{"success":true}""")).Message
        );

    [Theory]
    [InlineData("""{"success":false,"message":"The file was not changed."}""")]
    [InlineData("""{"success":false,"error":"The file was not changed."}""")]
    public void Refused_ShowsTheReason(string output)
    {
        Assert.Equal(
            "Codex was not connected. The file was not changed.",
            ChangeResult.DescribeConnect("Codex", Answer(9, output)).Message
        );
        Assert.Equal(
            "Codex was not disconnected. The file was not changed.",
            ChangeResult.DescribeDisconnect("Codex", Answer(9, output)).Message
        );
    }

    // `install` reports success in JSON, but exit code 7, when the client does not confirm the entry.
    [Fact]
    public void NotConfirmedByTheClient_IsNotReportedAsConnected() =>
        Assert.Equal(
            "Codex was not connected. TiaMcpServer.exe stopped with exit code 7.",
            ChangeResult.DescribeConnect("Codex", Answer(7, """{"success":true}""")).Message
        );

    [Fact]
    public void AnswerIsNotJson_ShowsWhatTheProgramSaid() =>
        Assert.Equal(
            "Codex was not connected. Unhandled exception",
            ChangeResult.DescribeConnect("Codex", Answer(134, "", "Unhandled exception\n")).Message
        );
}
