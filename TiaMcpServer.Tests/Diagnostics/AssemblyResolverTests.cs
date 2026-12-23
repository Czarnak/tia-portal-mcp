using System.Reflection;
using TiaMcpServer.Contracts.Installation;
using TiaMcpServer.OpennessWorker.Openness.Infrastructure;
using Xunit;

namespace TiaMcpServer.Tests.Diagnostics;

public class AssemblyResolverTests
{
    private const string V21Api =
        @"C:\Program Files\Siemens\Automation\Portal V21\PublicAPI\V21\net48";
    private const string V211Api =
        @"C:\Program Files\Siemens\Automation\Portal V21.1\PublicAPI\V21\net48";
    private const string PublicKeyToken = "Culture=neutral, PublicKeyToken=29bfe5fdf4ba5d3b";

    [Theory]
    [InlineData(new[] { V21Api, V211Api }, V21Api)]
    [InlineData(new[] { V211Api }, V211Api)]
    public void SelectInstallPath_ReturnsTheFirstCompleteCandidate(
        string[] completePaths,
        string expected
    )
    {
        Assert.Equal(
            expected,
            AssemblyResolver.SelectInstallPath(DefaultCandidates(), completePaths.Contains)
        );
    }

    [Fact]
    public void SelectInstallPath_NothingComplete_ListsEveryPathWithItsSource()
    {
        var exception = Assert.Throws<FileNotFoundException>(() =>
            AssemblyResolver.SelectInstallPath(DefaultCandidates(), _ => false)
        );

        Assert.Contains($"{V21Api} (default)", exception.Message);
        Assert.Contains($"{V211Api} (default:V21.1)", exception.Message);
        Assert.Contains("V21 or V21.1", exception.Message);
    }

    [Fact]
    public void EnsureRequestedAssembly_AnotherVersion_NamesFolderVersionsAndTheRightFolder()
    {
        const string folder = @"D:\Portal V21.1\PublicAPI\V21.1\net48";

        var exception = Assert.Throws<FileNotFoundException>(() =>
            AssemblyResolver.EnsureRequestedAssembly(
                BaseAssembly("21.0.0.0"),
                BaseAssembly("21.1.0.0"),
                folder
            )
        );

        Assert.Contains(folder, exception.Message);
        Assert.Contains("found version 21.1.0.0", exception.Message);
        Assert.Contains("required version 21.0.0.0", exception.Message);
        Assert.Contains(@"PublicAPI\V21\net48", exception.Message);
        Assert.Contains("V21.1 installation", exception.Message);
    }

    [Fact]
    public void EnsureRequestedAssembly_SameFullName_IsAccepted() =>
        AssemblyResolver.EnsureRequestedAssembly(
            BaseAssembly("21.0.0.0"),
            BaseAssembly("21.0.0.0"),
            V211Api
        );

    [Fact]
    public void EnsureRequestedAssembly_SameVersionButAnotherIdentity_IsRejected() =>
        Assert.Throws<FileNotFoundException>(() =>
            AssemblyResolver.EnsureRequestedAssembly(
                BaseAssembly("21.0.0.0"),
                new AssemblyName(
                    "Siemens.Engineering.Base, Version=21.0.0.0, Culture=neutral, PublicKeyToken=null"
                ),
                V211Api
            )
        );

    private static AssemblyName BaseAssembly(string version) =>
        new($"Siemens.Engineering.Base, Version={version}, {PublicKeyToken}");

    private static IReadOnlyList<OpennessInstallCandidate> DefaultCandidates() =>
        OpennessInstallCandidates.Build(null, null, (_, _, _) => null);
}
