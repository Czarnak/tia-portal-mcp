using System.Diagnostics;
using System.Text.Json;
using TiaMcpServer.Tests.TestSupport;
using Xunit;

namespace TiaMcpServer.Tests.Diagnostics;

// Runs the repository's Directory.Build.targets in a small project with a Git history of its own, so
// the result does not depend on the tags of this checkout.
[Trait("Category", "Packaging")]
[Collection(RealWorkerProcessCollection.Name)]
public sealed class BuildVersionTests : IDisposable
{
    private readonly string _folder = Directory
        .CreateTempSubdirectory("tia-build-version-")
        .FullName;

    public BuildVersionTests()
    {
        File.Copy(
            RepositoryFiles.Path("Directory.Build.targets"),
            Path.Combine(_folder, "Directory.Build.targets")
        );
        File.WriteAllText(
            Path.Combine(_folder, "App.csproj"),
            """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
              </PropertyGroup>
            </Project>
            """
        );
    }

    public void Dispose()
    {
        // Git makes its object files read-only, and Windows does not delete such files.
        foreach (var file in Directory.EnumerateFiles(_folder, "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(_folder, recursive: true);
    }

    [Theory]
    [InlineData("v4.8.0", "4.8.0-local.1.g")]
    [InlineData("v4.9.0-beta.1", "4.9.0-beta.1-local.1.g")]
    public void BuildFromSource_IsNamedAfterTheLatestRelease(string releaseTag, string expected)
    {
        StartHistory();
        Git("tag", releaseTag);
        Commit();
        // The repository also has tags that are not releases.
        Git("tag", "docs-archive-2026-10-30");

        var version = expected + Git("rev-parse", "--short", "HEAD").Trim();

        Assert.Equal(
            new BuildVersions(version, version, version, releaseTag[1..6] + ".0"),
            ReadVersions()
        );
    }

    // The release workflow and scripts/install-local-tool.ps1 pass the version themselves.
    [Fact]
    public void BuildWithAGivenVersion_KeepsIt()
    {
        StartHistory();
        Git("tag", "v4.8.0");
        Commit();

        Assert.Equal(
            new BuildVersions("5.0.0", "5.0.0", "5.0.0", "5.0.0.0"),
            ReadVersions(
                "/p:Version=5.0.0",
                "/p:PackageVersion=5.0.0",
                "/p:InformationalVersion=5.0.0",
                "/p:IncludeSourceRevisionInInformationalVersion=false"
            )
        );
    }

    // 1.0.0, the default of the SDK, looks like the release of that name.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BuildWithoutReleaseTags_DoesNotLookLikeARelease(bool hasHistory)
    {
        if (hasHistory)
            StartHistory();

        var versions = ReadVersions();

        Assert.Equal("0.0.0-local", versions.Version);
        Assert.Equal("0.0.0-local", versions.PackageVersion);
        Assert.StartsWith("0.0.0-local", versions.InformationalVersion, StringComparison.Ordinal);
        Assert.Equal("0.0.0.0", versions.FileVersion);
    }

    private void StartHistory()
    {
        Git("init", "--quiet");
        Commit();
    }

    private void Commit() =>
        Git(
            "-c",
            "user.name=Test",
            "-c",
            "user.email=test@example.invalid",
            "-c",
            "commit.gpgSign=false",
            "commit",
            "--quiet",
            "--allow-empty",
            "--message=Test"
        );

    private string Git(params string[] arguments) => Run("git", arguments);

    private BuildVersions ReadVersions(params string[] properties)
    {
        var output = Run(
            "dotnet",
            [
                "msbuild",
                "App.csproj",
                "-target:GetAssemblyVersion;AddSourceRevisionToInformationalVersion",
                "-getProperty:Version,PackageVersion,InformationalVersion,FileVersion",
                .. properties,
            ]
        );
        using var document = JsonDocument.Parse(output);
        return document.RootElement.GetProperty("Properties").Deserialize<BuildVersions>()!;
    }

    private string Run(string program, string[] arguments)
    {
        var startInfo = new ProcessStartInfo(program, arguments)
        {
            WorkingDirectory = _folder,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        using var process = Process.Start(startInfo)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(60_000))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"{program} did not end within a minute.");
        }

        Assert.True(process.ExitCode == 0, $"{program} failed: {output.Result}{error.Result}");
        return output.Result;
    }

    private sealed record BuildVersions(
        string Version,
        string PackageVersion,
        string InformationalVersion,
        string FileVersion
    );
}
