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

    [Theory]
    [InlineData(0, "Your account was added", "add to group: done")]
    [InlineData(1, "Windows did not add your account", "add to group: refused by Windows")]
    [InlineData(1223, "Your account was not added", "add to group: no administrator rights")]
    public void DescribeAdd_TellsTheUserAndTheReport(int exitCode, string message, string status)
    {
        var result = OpennessGroup.DescribeAdd(exitCode);

        Assert.StartsWith(message, result.Message, StringComparison.Ordinal);
        Assert.Equal(status, result.Status);
    }

    // The text becomes part of a command that runs with administrator rights.
    [Theory]
    [InlineData("")]
    [InlineData("S-1-5'; Remove-Item C:\\ #")]
    [InlineData("PC\\user")]
    public void BuildAddCommand_RefusesAnythingButAnAccountId(string sid) =>
        Assert.Throws<ArgumentException>(() => OpennessGroup.BuildAddCommand(sid));
}
