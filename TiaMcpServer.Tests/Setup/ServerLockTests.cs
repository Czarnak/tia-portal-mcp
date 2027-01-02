using System.Diagnostics;
using TiaMcpServer.Setup;
using Xunit;

namespace TiaMcpServer.Tests.Setup;

public sealed class ServerLockTests : IDisposable
{
    private readonly string _folder = Directory
        .CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")))
        .FullName;

    private string HostPath => Path.Combine(_folder, ServerProgram.FileName);

    private string WorkerPath =>
        Path.Combine(_folder, "openness-worker", "TiaMcpServer.OpennessWorker.exe");

    public ServerLockTests()
    {
        // Any program that runs for a while can stand in for the two programs of the server.
        var program = OperatingSystem.IsWindows()
            ? Path.Combine(Environment.SystemDirectory, "PING.EXE")
            : "/bin/sleep";
        Directory.CreateDirectory(Path.GetDirectoryName(WorkerPath)!);
        File.Copy(program, HostPath);
        File.Copy(program, WorkerPath);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TryTake_WhileAProgramOfTheServerRuns_ReturnsNull(bool host)
    {
        using var process = Process.Start(
            host ? HostPath : WorkerPath,
            OperatingSystem.IsWindows() ? "-n 60 127.0.0.1" : "60"
        );
        try
        {
            Assert.Null(ServerLock.TryTake(_folder));
        }
        finally
        {
            process.Kill();
            process.WaitForExit();
        }

        using var taken = ServerLock.TryTake(_folder);
        Assert.NotNull(taken);
    }

    [Fact]
    public void TryTake_KeepsTheServerFromStarting()
    {
        using (ServerLock.TryTake(_folder))
        {
            Assert.ThrowsAny<Exception>(() => Process.Start(HostPath, "0"));
        }

        Process.Start(HostPath, "0").Dispose();
    }

    [Fact]
    public void TryTake_Twice_ReturnsNullUntilTheFirstIsGone()
    {
        using (ServerLock.TryTake(_folder))
        {
            Assert.Null(ServerLock.TryTake(_folder));
        }

        using var taken = ServerLock.TryTake(_folder);
        Assert.NotNull(taken);
    }

    [Fact]
    public void TryTake_WithoutTheFiles_Succeeds()
    {
        File.Delete(HostPath);
        Directory.Delete(Path.GetDirectoryName(WorkerPath)!, recursive: true);

        using var taken = ServerLock.TryTake(_folder);
        Assert.NotNull(taken);
    }
}
