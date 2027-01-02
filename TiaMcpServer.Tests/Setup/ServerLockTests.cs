using System.Diagnostics;
using TiaMcpServer.Setup;
using TiaMcpServer.Tests.TestSupport;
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
        RunDuring(host ? HostPath : WorkerPath, () => Assert.Null(ServerLock.TryTake(_folder)));

        using var taken = ServerLock.TryTake(_folder);
        Assert.NotNull(taken);
    }

    [Fact]
    public void TryTake_KeepsTheServerFromStarting()
    {
        using (ServerLock.TryTake(_folder))
        {
            Assert.ThrowsAny<Exception>(() => RunDuring(HostPath, () => { }));
        }

        RunDuring(HostPath, () => { });
    }

    [Fact]
    public void TryTake_WhileAnotherProgramReadsTheFiles_Succeeds()
    {
        // For example a virus scanner, which allows others to write meanwhile.
        using var reader = new FileStream(
            HostPath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite
        );

        using var taken = ServerLock.TryTake(_folder);
        Assert.NotNull(taken);
    }

    [WindowsFact("mandatory file locks")]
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

    /// <summary>Waits for the end of the program, because Windows keeps its file until then.</summary>
    private static void RunDuring(string program, Action action)
    {
        using var process = Process.Start(
            program,
            OperatingSystem.IsWindows() ? "-n 60 127.0.0.1" : "60"
        );
        try
        {
            action();
        }
        finally
        {
            process.Kill();
            process.WaitForExit();
        }
    }
}
