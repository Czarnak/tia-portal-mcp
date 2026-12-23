using TiaMcpServer.Contracts.Installation;
using Xunit;

namespace TiaMcpServer.Tests.Contracts;

public class OpennessInstallCandidatesTests
{
    private const string OpennessV21Key =
        @"SOFTWARE\Siemens\Automation\Openness\21.0\PublicAPI\21.0.0.0\net48";
    private const string OpennessV211Key =
        @"SOFTWARE\Siemens\Automation\Openness\21.1\PublicAPI\21.0.0.0\net48";
    private const string InstalledAppsKey =
        @"SOFTWARE\Siemens\Automation\InstalledApps\Totally Integrated Automation Portal V21";
    private const string V21Root = @"C:\Program Files\Siemens\Automation\Portal V21";
    private const string V211Root = @"C:\Program Files\Siemens\Automation\Portal V21.1";
    private const string Suffix = @"\PublicAPI\V21\net48";

    [Fact]
    public void NoOverrideAndNoRegistry_YieldsTheDefaultFoldersV21First()
    {
        Assert.Equal(
            new[]
            {
                (V21Root + Suffix, V21Root, "default", false),
                (V211Root + Suffix, V211Root, "default:V21.1", false),
            },
            Build()
        );
    }

    [Fact]
    public void EverySource_IsOrderedOverridesThenV21ThenV211()
    {
        var candidates = Build(
            " \"D:\\api\" ",
            " \"D:\\Location\" ",
            new()
            {
                [(OpennessV21Key, "Siemens.Engineering.Base", true)] =
                    @"D:\Openness21\PublicAPI\V21\net48\Siemens.Engineering.Base.dll",
                [(InstalledAppsKey, "INSTALLPATH", true)] = @"D:\Apps64",
                [(InstalledAppsKey, "INSTALLPATH", false)] = @"D:\Apps32",
                [(OpennessV211Key, "Siemens.Engineering.Base", true)] =
                    @"D:\Openness211\PublicAPI\V21\net48\Siemens.Engineering.Base.dll",
            }
        );

        Assert.Equal(
            new[]
            {
                (@"D:\api", @"D:\api", "env:TiaPortalV21Dir", true),
                (@"D:\Location" + Suffix, @"D:\Location", "env:TiaPortalLocation", true),
                (@"D:\Openness21" + Suffix, @"D:\Openness21", @"registry:Openness\21.0", false),
                (@"D:\Apps64" + Suffix, @"D:\Apps64", "registry:Registry64", false),
                (@"D:\Apps32" + Suffix, @"D:\Apps32", "registry:Registry32", false),
                (V21Root + Suffix, V21Root, "default", false),
                (@"D:\Openness211" + Suffix, @"D:\Openness211", @"registry:Openness\21.1", false),
                (V211Root + Suffix, V211Root, "default:V21.1", false),
            },
            candidates
        );
    }

    [Fact]
    public void SamePathFromLaterSources_KeepsTheFirstSource()
    {
        var candidates = Build(
            tiaPortalLocation: V21Root.ToUpperInvariant() + @"\",
            registry: new()
            {
                [(InstalledAppsKey, "INSTALLPATH", true)] = V21Root,
                [(OpennessV211Key, "Siemens.Engineering.Base", true)] =
                    V211Root + Suffix + @"\Siemens.Engineering.Base.dll",
            }
        );

        Assert.Equal(
            new[] { "env:TiaPortalLocation", @"registry:Openness\21.1" },
            candidates.Select(candidate => candidate.Source)
        );
    }

    [Fact]
    public void OpennessRegistryValueOutsidePublicApi_UsesItsFolderAsInstallationRoot()
    {
        var candidates = Build(
            registry: new()
            {
                [(OpennessV21Key, "Siemens.Engineering.Base", true)] =
                    @"D:\custom\Siemens.Engineering.Base.dll",
            }
        );

        Assert.Equal((@"D:\custom", @"D:\custom", @"registry:Openness\21.0", false), candidates[0]);
    }

    [Fact]
    public void UnusableOverridePath_DoesNotBreakDiscovery()
    {
        // The full path of this value cannot be computed on any platform.
        Assert.Equal(3, Build("D:\\bad\0path").Count);
    }

    [Theory]
    [InlineData(typeof(System.Security.SecurityException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(ArgumentException))]
    public void UnreadableRegistry_KeepsTheOtherSources(Type exceptionType)
    {
        var candidates = OpennessInstallCandidates.Build(@"D:\api", null, (_, _, _) =>
            throw (Exception)Activator.CreateInstance(exceptionType)!
        );

        Assert.Equal(
            new[] { "env:TiaPortalV21Dir", "default", "default:V21.1" },
            candidates.Select(candidate => candidate.Source)
        );
    }

    [Fact]
    public void ValuesWithNothingInsideTheQuotes_AreIgnored()
    {
        var candidates = Build(
            "\"\"",
            " \" \" ",
            new()
            {
                [(OpennessV21Key, "Siemens.Engineering.Base", true)] = "\"\"",
                [(InstalledAppsKey, "INSTALLPATH", true)] = "\"\"",
            }
        );

        Assert.Equal(
            new[] { "default", "default:V21.1" },
            candidates.Select(candidate => candidate.Source)
        );
    }

    private static List<(
        string ApiPath,
        string InstallationPath,
        string Source,
        bool IsExplicit
    )> Build(
        string? tiaPortalV21Dir = null,
        string? tiaPortalLocation = null,
        Dictionary<(string SubKey, string ValueName, bool View64), string>? registry = null
    ) =>
        OpennessInstallCandidates
            .Build(tiaPortalV21Dir, tiaPortalLocation, (subKey, valueName, view64) =>
                registry?.GetValueOrDefault((subKey, valueName, view64))
            )
            .Select(candidate =>
                (
                    candidate.ApiPath,
                    candidate.InstallationPath,
                    candidate.Source,
                    candidate.IsExplicit
                )
            )
            .ToList();
}
