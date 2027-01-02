using TiaMcpServer.Setup;
using Xunit;

namespace TiaMcpServer.Tests.Setup;

public sealed class ServerProgramTests
{
    [Fact]
    public void JoinArguments_QuotesAPathWithSpaces() =>
        Assert.Equal(
            """install codex --tia-project "C:\My Projects\Line.ap21" --json""",
            ServerProgram.JoinArguments([
                "install",
                "codex",
                "--tia-project",
                @"C:\My Projects\Line.ap21",
                "--json",
            ])
        );

    [Fact]
    public void Parse_TextThatIsNotJson_ReturnsNull()
    {
        Assert.Null(ServerReply.Parse<DoctorReply>("Unhandled exception"));
        Assert.Null(ServerReply.Parse<DoctorReply>(""));
    }
}
