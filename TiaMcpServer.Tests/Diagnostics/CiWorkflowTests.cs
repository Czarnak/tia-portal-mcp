using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using TiaMcpServer.Tests.TestSupport;
using Xunit;

namespace TiaMcpServer.Tests.Diagnostics;

public class CiWorkflowTests
{
    private static readonly Regex RepositoryScriptReferencePattern = new(
        @"[\w./\\-]+\.(?:ps1|cmd|bat)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled
    );

    /// <summary>
    /// Matches the "-m:1" MSBuild node-count flag only as a whole, standalone token —
    /// i.e. not as a prefix of a longer flag such as "-m:10" or "-m:12". A plain
    /// substring check (e.g. <c>command.Contains("-m:1")</c>) would incorrectly accept
    /// those longer flags too, since "-m:10" literally contains the substring "-m:1".
    /// </summary>
    private static readonly Regex SingleNodeBuildFlagPattern = new(
        @"(?<=^|\s)-m:1(?=\s|$)",
        RegexOptions.Compiled
    );

    [Fact]
    public void EverySolutionBuild_IsSerialized()
    {
        var solutionBuildCommands = EnumerateWorkflowFiles()
            .SelectMany(ReadRunCommandBlocks)
            .SelectMany(ExpandRepositoryBuildScripts)
            .Where(command => command.Contains("dotnet build", StringComparison.OrdinalIgnoreCase))
            .Where(command =>
                command.Contains("TiaMcpServer.slnx", StringComparison.OrdinalIgnoreCase)
            )
            .ToArray();

        Assert.NotEmpty(solutionBuildCommands);
        Assert.All(
            solutionBuildCommands,
            command =>
                Assert.True(
                    SingleNodeBuildFlagPattern.IsMatch(command),
                    $"Expected solution build command to contain the exact '-m:1' flag as a standalone token, but it did not: {command}"
                )
        );
    }

    [Fact]
    public void LinuxWorkflow_BuildsWithStubsAndRunsTheDefaultSuiteWithoutCoverage()
    {
        var linuxWorkflowPath = Path.Combine(
            RepositoryFiles.Root,
            ".github",
            "workflows",
            "linux.yml"
        );
        Assert.True(
            File.Exists(linuxWorkflowPath),
            $"Expected the Linux workflow to exist at {linuxWorkflowPath}"
        );

        var workflowText = File.ReadAllText(linuxWorkflowPath);
        Assert.Contains("runs-on: ubuntu-latest", workflowText, StringComparison.Ordinal);
        Assert.Contains("10.0.x", workflowText, StringComparison.Ordinal);
        var commands = ReadRunCommandBlocks(linuxWorkflowPath)
            .SelectMany(block => block.Split('\n'))
            .Select(command => command.Trim())
            .ToArray();
        var build = Assert.Single(
            commands,
            command =>
                command.StartsWith("dotnet build TiaMcpServer.slnx", StringComparison.Ordinal)
        );
        Assert.Matches(SingleNodeBuildFlagPattern, build);
        Assert.Contains("/p:UseTiaPortalReferenceStubs=true", build, StringComparison.Ordinal);
        var test = Assert.Single(
            commands,
            command => command.StartsWith("dotnet test", StringComparison.Ordinal)
        );
        Assert.Contains("--filter \"Category!=Packaging\"", test, StringComparison.Ordinal);
        Assert.DoesNotContain("--collect", test, StringComparison.Ordinal);
    }

    [Fact]
    public void ReferenceStubVerificationRunsAfterRestoreAndBeforeBuild()
    {
        var ciWorkflowPath = Path.Combine(RepositoryFiles.Root, ".github", "workflows", "ci.yml");
        var commands = ReadRunCommandBlocks(ciWorkflowPath)
            .SelectMany(block => block.Split('\n'))
            .Select(command => command.Trim())
            .ToArray();

        var mainRestore = Assert.Single(
            commands,
            command =>
                command.StartsWith("dotnet restore TiaMcpServer.slnx", StringComparison.Ordinal)
        );
        var referenceRestore = Assert.Single(
            commands,
            command =>
                command.StartsWith(
                    "dotnet restore reference-stubs/TiaMcpServer.ReferenceStubs.sln",
                    StringComparison.Ordinal
                )
        );
        var verifier = Assert.Single(
            commands,
            command =>
                command.Contains("scripts/verify-reference-stubs.ps1", StringComparison.Ordinal)
        );
        var releaseBuild = Assert.Single(
            commands,
            command =>
                command.StartsWith("dotnet build TiaMcpServer.slnx", StringComparison.Ordinal)
                && command.Contains("--configuration Release", StringComparison.Ordinal)
        );

        Assert.Matches(SingleNodeBuildFlagPattern, mainRestore);
        Assert.Matches(SingleNodeBuildFlagPattern, referenceRestore);
        Assert.Contains(
            "pwsh -NoProfile -File scripts/verify-reference-stubs.ps1",
            verifier,
            StringComparison.Ordinal
        );
        Assert.Matches(@"(?<=^|\s)-Configuration\s+Release(?=\s|$)", verifier);
        Assert.Matches(@"(?<=^|\s)-NoRestore(?=\s|$)", verifier);
        Assert.DoesNotMatch(@"(?i)(?<=^|\s)-Update(?=\s|:|$)", verifier);

        Assert.True(
            Array.IndexOf(commands, mainRestore) < Array.IndexOf(commands, referenceRestore),
            "Expected the main restore to precede the dedicated reference-stub restore."
        );
        Assert.True(
            Array.IndexOf(commands, referenceRestore) < Array.IndexOf(commands, verifier),
            "Expected the dedicated reference-stub restore to precede verification."
        );
        Assert.True(
            Array.IndexOf(commands, verifier) < Array.IndexOf(commands, releaseBuild),
            "Expected reference-stub verification to precede the Release solution build."
        );
    }

    [Theory]
    [InlineData("dotnet build TiaMcpServer.slnx -m:1", true)]
    [InlineData("dotnet build TiaMcpServer.slnx -m:1 /p:UseTiaPortalReferenceStubs=true", true)]
    [InlineData("dotnet build TiaMcpServer.slnx -m:10", false)]
    [InlineData("dotnet build TiaMcpServer.slnx -m:12", false)]
    [InlineData("dotnet build TiaMcpServer.slnx -m:100", false)]
    public void SingleNodeBuildFlagPattern_MatchesOnlyExactToken(string command, bool expectedMatch)
    {
        Assert.Equal(expectedMatch, SingleNodeBuildFlagPattern.IsMatch(command));
    }

    [Fact]
    public void SingleNodeBuildFlagPattern_RejectsFalsePositive_ThatOldSubstringCheckWouldHaveAccepted()
    {
        const string lookalikeCommand = "dotnet build TiaMcpServer.slnx -m:10";

        // This demonstrates the exact gap the old assertion had: "-m:10" contains the
        // literal substring "-m:1", so `Assert.Contains("-m:1", command, ...)` passed here.
        Assert.Contains("-m:1", lookalikeCommand, StringComparison.Ordinal);

        // The corrected token-boundary check must reject this false positive.
        Assert.DoesNotMatch(SingleNodeBuildFlagPattern, lookalikeCommand);
    }

    [Fact]
    public void CoverageRunsettings_UsesApprovedScope()
    {
        var runsettingsPath = Path.Combine(
            RepositoryFiles.Root,
            "TiaMcpServer.Tests",
            "coverage.runsettings"
        );

        Assert.True(
            File.Exists(runsettingsPath),
            $"Expected coverage.runsettings to exist at {runsettingsPath}"
        );

        var doc = XDocument.Load(runsettingsPath);
        var config = doc
            .Root?.Element("DataCollectionRunSettings")
            ?.Element("DataCollectors")
            ?.Element("DataCollector")
            ?.Element("Configuration");

        Assert.NotNull(config);

        string Value(string elementName) => config.Element(elementName)?.Value ?? string.Empty;

        Assert.Equal("cobertura", Value("Format"));
        Assert.Equal(
            "[TiaMcpServer]*,[TiaMcpServer.Contracts]*,[TiaMcpServer.Tests]TiaMcpServer.*",
            Value("Include")
        );
        Assert.Equal(
            "[TiaMcpServer.Tests]TiaMcpServer.Tests.*,[TiaMcpServer.Tests]TiaMcpServer.OpennessWorker.*,[TiaMcpServer.FakeWorker]*,[TiaMcpServer.OpennessWorker]*",
            Value("Exclude")
        );
        Assert.Equal("true", Value("IncludeTestAssembly"));
        Assert.Contains(
            "GeneratedCodeAttribute",
            Value("ExcludeByAttribute"),
            StringComparison.Ordinal
        );
        Assert.Contains(
            "CompilerGeneratedAttribute",
            Value("ExcludeByAttribute"),
            StringComparison.Ordinal
        );
        Assert.Contains("**/*.g.cs", Value("ExcludeByFile"), StringComparison.Ordinal);
        Assert.Contains("**/*.Designer.cs", Value("ExcludeByFile"), StringComparison.Ordinal);
    }

    [Fact]
    public void Toolchain_UsesServicedDotNet10WithoutCrossMajorRollForward()
    {
        var repositoryRoot = RepositoryFiles.Root;
        using var globalJson = JsonDocument.Parse(
            File.ReadAllText(Path.Combine(repositoryRoot, "global.json"))
        );
        var sdk = globalJson.RootElement.GetProperty("sdk");

        Assert.Equal("10.0.400", sdk.GetProperty("version").GetString());
        Assert.Equal("latestFeature", sdk.GetProperty("rollForward").GetString());
        Assert.False(sdk.GetProperty("allowPrerelease").GetBoolean());

        foreach (var workflow in new[] { "ci.yml", "publish.yml" })
        {
            var text = File.ReadAllText(
                Path.Combine(repositoryRoot, ".github", "workflows", workflow)
            );
            Assert.Contains("10.0.x", text, StringComparison.Ordinal);
            Assert.DoesNotContain("8.0.x", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void TestProject_DeclaresExplicitTestProjectMarkerForSdk10()
    {
        var projectPath = Path.Combine(
            RepositoryFiles.Root,
            "TiaMcpServer.Tests",
            "TiaMcpServer.Tests.csproj"
        );
        var project = XDocument.Load(projectPath);
        var marker = project
            .Root?.Elements("PropertyGroup")
            .Elements("IsTestProject")
            .SingleOrDefault();

        Assert.NotNull(marker);
        Assert.Equal("true", marker!.Value, ignoreCase: true);
    }

    [Fact]
    public void CiCoverage_CollectsThenEnforcesBeforeUpload()
    {
        var ciWorkflowPath = Path.Combine(RepositoryFiles.Root, ".github", "workflows", "ci.yml");
        Assert.True(
            File.Exists(ciWorkflowPath),
            $"Expected CI workflow to exist at {ciWorkflowPath}"
        );

        var workflowText = File.ReadAllText(ciWorkflowPath);
        var coverageCommand = Assert.Single(
            ReadRunCommandBlocks(ciWorkflowPath),
            command =>
                command.Contains("dotnet test", StringComparison.Ordinal)
                && command.Contains("--collect:\"XPlat Code Coverage\"", StringComparison.Ordinal)
        );
        // The coverage run uses xUnit's default parallelism; no serializing runsettings overrides.
        Assert.DoesNotContain("xUnit.", coverageCommand, StringComparison.Ordinal);
        Assert.DoesNotContain("RunConfiguration.", coverageCommand, StringComparison.Ordinal);
        Assert.Contains(
            "--filter \"Category!=Packaging\"",
            coverageCommand,
            StringComparison.Ordinal
        );

        var runsettingsIndex = workflowText.IndexOf(
            "--settings TiaMcpServer.Tests/coverage.runsettings",
            StringComparison.Ordinal
        );
        var thresholdScriptIndex = workflowText.IndexOf(
            "verify-coverage-threshold.ps1",
            StringComparison.Ordinal
        );
        var minimumLineRateIndex = workflowText.IndexOf(
            "-MinimumLineRate 0.80",
            StringComparison.Ordinal
        );
        var codecovIndex = workflowText.IndexOf("codecov/codecov-action", StringComparison.Ordinal);

        Assert.True(
            runsettingsIndex >= 0,
            "Expected the CI workflow to collect coverage using coverage.runsettings."
        );
        Assert.True(
            thresholdScriptIndex >= 0,
            "Expected the CI workflow to invoke verify-coverage-threshold.ps1."
        );
        Assert.True(
            minimumLineRateIndex >= 0,
            "Expected the CI workflow to pass -MinimumLineRate 0.80."
        );
        Assert.True(codecovIndex >= 0, "Expected the CI workflow to upload to Codecov.");

        Assert.True(
            runsettingsIndex < thresholdScriptIndex,
            "Expected scoped coverage collection to precede the threshold script."
        );
        Assert.True(
            thresholdScriptIndex < minimumLineRateIndex,
            "Expected the threshold script invocation to precede its -MinimumLineRate argument."
        );
        Assert.True(
            minimumLineRateIndex < codecovIndex,
            "Expected the threshold enforcement to precede the Codecov upload."
        );
    }

    /// <summary>
    /// Packaging tests add no coverage and are slow, so they leave the coverage run and run in
    /// their own workflow, only when a pull request or push touches packaging files.
    /// </summary>
    [Fact]
    public void PackagingTests_RunOnlyInPathFilteredWorkflowWithoutCoverage()
    {
        var packagingWorkflowPath = Path.Combine(
            RepositoryFiles.Root,
            ".github",
            "workflows",
            "packaging.yml"
        );
        Assert.True(
            File.Exists(packagingWorkflowPath),
            $"Expected packaging workflow to exist at {packagingWorkflowPath}"
        );

        var testCommand = Assert.Single(
            ReadRunCommandBlocks(packagingWorkflowPath),
            command => command.Contains("dotnet test", StringComparison.Ordinal)
        );
        Assert.Contains("--filter \"Category=Packaging\"", testCommand, StringComparison.Ordinal);
        Assert.DoesNotContain("--collect", testCommand, StringComparison.Ordinal);

        var triggers = File.ReadAllText(packagingWorkflowPath).Split("\njobs:")[0];
        Assert.Matches(@"push:\s+branches:\s*\[""main""\]\s+paths:", triggers);
        Assert.Matches(@"pull_request:\s+branches:\s*\[""main""\]\s+paths:", triggers);
    }

    /// <summary>
    /// The docs checker is plain Python: its workflow is path-filtered, runs the checker script
    /// and never builds or tests the .NET solution.
    /// </summary>
    [Fact]
    public void DocsWorkflow_IsPathFilteredAndRunsTheChecker()
    {
        var docsWorkflowPath = Path.Combine(
            RepositoryFiles.Root,
            ".github",
            "workflows",
            "docs.yml"
        );
        Assert.True(
            File.Exists(docsWorkflowPath),
            $"Expected docs workflow to exist at {docsWorkflowPath}"
        );

        var workflow = File.ReadAllText(docsWorkflowPath);
        Assert.Contains("paths:", workflow, StringComparison.Ordinal);
        Assert.Contains("scripts/verify-docs.py", workflow, StringComparison.Ordinal);
        Assert.Contains(
            "--archive-tag docs-archive-2026-10-30",
            workflow,
            StringComparison.Ordinal
        );
        Assert.Contains("scripts/tests/test_verify_docs.py", workflow, StringComparison.Ordinal);
        Assert.Contains(
            "scripts/timing/test_measure_write_timing.py",
            workflow,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain("dotnet", workflow, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Documentation-side counterpart to <see cref="EverySolutionBuild_IsSerialized"/>: the "Build
    /// From Source" section is a human-facing copy of the same command and can drift independently
    /// of the CI workflow files. Reuses <see cref="SingleNodeBuildFlagPattern"/> so both surfaces
    /// are held to the exact same token-boundary standard (no false-positive match on "-m:10").
    /// </summary>
    [Fact]
    public void BuildingDoc_BuildFromSourceCommand_ContainsSingleNodeBuildFlag()
    {
        var readmePath = Path.Combine(RepositoryFiles.Root, "docs", "development", "building.md");
        Assert.True(File.Exists(readmePath), $"Expected building.md to exist at {readmePath}");

        var readmeText = File.ReadAllText(readmePath);
        var headingIndex = readmeText.IndexOf("## Build From Source", StringComparison.Ordinal);
        Assert.True(
            headingIndex >= 0,
            "Expected docs/development/building.md to contain a 'Build From Source' section."
        );

        var nextHeadingIndex = readmeText.IndexOf(
            "\n## ",
            headingIndex + 1,
            StringComparison.Ordinal
        );
        var sectionLength =
            nextHeadingIndex >= 0
                ? nextHeadingIndex - headingIndex
                : readmeText.Length - headingIndex;
        var section = readmeText.Substring(headingIndex, sectionLength);

        var solutionBuildLine = section
            .Split('\n')
            .FirstOrDefault(line =>
                line.Contains("dotnet build", StringComparison.OrdinalIgnoreCase)
                && line.Contains("TiaMcpServer.slnx", StringComparison.OrdinalIgnoreCase)
            );

        Assert.True(
            solutionBuildLine is not null,
            "Expected README.md 'Build From Source' section to contain a 'dotnet build TiaMcpServer.slnx' command."
        );
        Assert.True(
            SingleNodeBuildFlagPattern.IsMatch(solutionBuildLine!),
            $"Expected the README 'Build From Source' solution build command to contain the exact '-m:1' flag as a standalone token, but it did not: {solutionBuildLine}"
        );
    }

    private static IEnumerable<string> EnumerateWorkflowFiles()
    {
        var workflowsDirectory = Path.Combine(RepositoryFiles.Root, ".github", "workflows");

        return Directory
            .EnumerateFiles(workflowsDirectory, "*.yml")
            .Concat(Directory.EnumerateFiles(workflowsDirectory, "*.yaml"))
            .OrderBy(path => path, StringComparer.Ordinal);
    }

    /// <summary>
    /// Extracts the full text of every "run:" step in a workflow file, including
    /// multi-line block-scalar ("|" / ">") continuations, as one string per step.
    /// </summary>
    private static IEnumerable<string> ReadRunCommandBlocks(string workflowPath)
    {
        var lines = File.ReadAllLines(workflowPath);
        var blocks = new List<string>();

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var runKeywordIndex = line.IndexOf("run:", StringComparison.Ordinal);
            if (runKeywordIndex < 0)
            {
                continue;
            }

            var keyIndent = line[..runKeywordIndex];
            if (keyIndent.Trim().Length > 0)
            {
                // "run:" is not the mapping key at this position (e.g. trailing in a comment or value).
                continue;
            }

            var indentLength = keyIndent.Length;
            var afterKeyword = line[(runKeywordIndex + "run:".Length)..].Trim();
            var isBlockScalarHeader =
                afterKeyword is "" or "|" or ">" or "|-" or ">-" or "|+" or ">+";

            if (!isBlockScalarHeader)
            {
                // Single-line "run: <command>".
                blocks.Add(afterKeyword);
                continue;
            }

            var blockLines = new List<string>();
            var next = i + 1;
            while (next < lines.Length)
            {
                var candidate = lines[next];
                if (candidate.Trim().Length == 0)
                {
                    blockLines.Add(string.Empty);
                    next++;
                    continue;
                }

                var candidateIndent = candidate.Length - candidate.TrimStart().Length;
                if (candidateIndent <= indentLength)
                {
                    break;
                }

                blockLines.Add(candidate.Trim());
                next++;
            }

            blocks.Add(string.Join('\n', blockLines));
            i = next - 1;
        }

        return blocks;
    }

    /// <summary>
    /// Returns the original command plus the contents of every repository-local
    /// ".ps1"/".cmd"/".bat" script it references, so build commands hidden behind
    /// script indirection are still visible to the assertion. References that
    /// resolve outside the repository are rejected and skipped.
    /// </summary>
    private static IEnumerable<string> ExpandRepositoryBuildScripts(string command)
    {
        yield return command;

        var repositoryRoot = RepositoryFiles.Root;

        foreach (Match match in RepositoryScriptReferencePattern.Matches(command))
        {
            var referencedPath = match.Value.Replace('/', Path.DirectorySeparatorChar);
            var resolvedPath = Path.GetFullPath(Path.Combine(repositoryRoot, referencedPath));

            var isInsideRepository = resolvedPath.StartsWith(
                repositoryRoot + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase
            );
            if (!isInsideRepository)
            {
                continue;
            }

            if (File.Exists(resolvedPath))
            {
                yield return File.ReadAllText(resolvedPath);
            }
        }
    }
}
