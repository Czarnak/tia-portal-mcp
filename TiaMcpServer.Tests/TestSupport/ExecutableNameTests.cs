using Xunit;

namespace TiaMcpServer.Tests.TestSupport;

public sealed class ExecutableNameTests
{
    [Fact]
    public void For_AppendsExeOnlyOnWindows() =>
        Assert.Equal(
            OperatingSystem.IsWindows() ? "TiaMcpServer.exe" : "TiaMcpServer",
            ExecutableName.For("TiaMcpServer")
        );
}
