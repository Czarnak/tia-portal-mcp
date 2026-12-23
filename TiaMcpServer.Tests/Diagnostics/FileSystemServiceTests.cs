using TiaMcpServer.Diagnostics;
using Xunit;

namespace TiaMcpServer.Tests.Diagnostics;

public class FileSystemServiceTests
{
    [Fact]
    public void GetAssemblyVersion_ReadsTheManifestVersion()
    {
        var assembly = typeof(FactAttribute).Assembly;

        Assert.Equal(
            assembly.GetName().Version,
            FileSystemService.Instance.GetAssemblyVersion(assembly.Location)
        );
    }

    [Fact]
    public void GetAssemblyVersion_ReturnsNullForMissingAndNonAssemblyFiles()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "not an assembly");
            Assert.Null(FileSystemService.Instance.GetAssemblyVersion(path));
        }
        finally
        {
            File.Delete(path);
        }

        Assert.Null(FileSystemService.Instance.GetAssemblyVersion(path));
    }
}
