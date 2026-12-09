namespace TiaMcpServer.Tests.TestSupport;

/// <summary>
/// Locates the built FakeWorker in the running test assembly's configuration.
/// </summary>
internal static class FakeWorkerLocator
{
    public static string Locate()
    {
        var configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        var fileName = ExecutableName.For("TiaMcpServer.FakeWorker");
        var candidate = RepositoryFiles.Path(
            "TiaMcpServer.FakeWorker",
            "bin",
            configuration,
            "net10.0",
            fileName
        );
        if (File.Exists(candidate))
            return candidate;

        throw new FileNotFoundException($"{fileName} not found; build the solution first.");
    }
}
