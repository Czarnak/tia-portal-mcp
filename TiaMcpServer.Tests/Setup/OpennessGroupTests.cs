using TiaMcpServer.Setup;
using Xunit;

namespace TiaMcpServer.Tests.Setup;

public sealed class OpennessGroupTests
{
    [Fact]
    public void BuildAddCommand_AsksWindowsForAdministratorRights()
    {
        var command = OpennessGroup.BuildAddCommand("S-1-5-21-1-2-3-1001");

        Assert.Equal("runas", command.Verb);
        Assert.True(command.UseShellExecute);
        Assert.EndsWith("powershell.exe", command.FileName);
        Assert.Contains("'Siemens TIA Openness'", command.Arguments);
        Assert.Contains("'S-1-5-21-1-2-3-1001'", command.Arguments);
    }

    // The text becomes part of a command that runs with administrator rights.
    [Theory]
    [InlineData("")]
    [InlineData("S-1-5'; Remove-Item C:\\ #")]
    [InlineData("PC\\user")]
    public void BuildAddCommand_RefusesAnythingButAnAccountId(string sid) =>
        Assert.Throws<ArgumentException>(() => OpennessGroup.BuildAddCommand(sid));
}
