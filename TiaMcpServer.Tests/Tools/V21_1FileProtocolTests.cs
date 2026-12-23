using System.Text.Json;
using TiaMcpServer.Contracts.Project;
using TiaMcpServer.Contracts.Safety;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.Tests.TestSupport;
using Xunit;

namespace TiaMcpServer.Tests.Tools;

/// <summary>V21.1 files through every host gate and the worker payload contracts.</summary>
[Collection("Mcp protocol serial")]
public sealed class V21_1FileProtocolTests
{
    private const string Extension = ".ap21_1";

    [Theory]
    [InlineData("C:/Projects/Line.ap21_1")]
    [InlineData("C:/Projects/Local.amc21_1")]
    public async Task BindProject_ExplicitPath_Binds(string path)
    {
        using var portals = new FakeWorkerPortals(new FakeWorkerPortals.Entry(42, path));
        using var ui = new FakeWorkerUiOpenProject(path);
        using var audit = new TempAuditDirectory();
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            McpAccessMode.ReadOnly,
            audit.Path
        );

        var document = CanonicalToolDocument.Read(
            await harness.Client.CallToolAsync(
                "bind_project",
                new Dictionary<string, object?> { ["projectPath"] = path }
            )
        );

        LifecycleTestCalls.Succeeded(document);
        Assert.Equal(
            ProjectPathNormalization.Canonicalize(path),
            harness.WorkerClient.BindingSnapshot.ProjectPath
        );
    }

    [Theory]
    [InlineData("C:/Projects/Line.ap21_2")]
    [InlineData("C:/Projects/Line.als21_1")]
    [InlineData("C:/Projects/Line.ap20")]
    public async Task BindProject_UnsupportedPath_IsRejected(string path)
    {
        using var audit = new TempAuditDirectory();
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            McpAccessMode.ReadOnly,
            audit.Path
        );

        LifecycleTestCalls.Rejected(
            await harness.Client.CallToolAsync(
                "bind_project",
                new Dictionary<string, object?> { ["projectPath"] = path }
            ),
            WorkerFailureCategories.ValidationError
        );
    }

    [Fact]
    public async Task OpenProject_OpensAndBinds()
    {
        using var audit = new TempAuditDirectory();
        using var fixture = new LifecycleProtocolFixture(extension: Extension);
        using var ui = new FakeWorkerUiOpenProject(null);
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            McpAccessMode.Full,
            audit.Path
        );

        var document = CanonicalToolDocument.Read(
            await harness.Client.CallToolAsync("open_project", fixture.Arguments("open_project"))
        );

        LifecycleTestCalls.Succeeded(document);
        Assert.Equal(fixture.DestinationPath, harness.WorkerClient.BindingSnapshot.ProjectPath);
    }

    [Theory]
    [InlineData(".ap21_2")]
    [InlineData(".ap20")]
    [InlineData(".als21_2")]
    public async Task OpenProject_UnsupportedFile_IsRejected(string extension)
    {
        using var audit = new TempAuditDirectory();
        using var fixture = new LifecycleProtocolFixture(extension: extension);
        using var ui = new FakeWorkerUiOpenProject(null);
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            McpAccessMode.Full,
            audit.Path
        );

        LifecycleTestCalls.Rejected(
            await harness.Client.CallToolAsync("open_project", fixture.Arguments("open_project")),
            WorkerFailureCategories.ValidationError
        );
    }

    [Theory]
    [InlineData("", "closes_source_project")]
    [InlineData("-modified", "discards_unsaved_source_changes")]
    public async Task OpenProject_FromAWorkerOwnedSource_FiresTheSourceGuards(
        string scenario,
        string guardId
    )
    {
        using var audit = new TempAuditDirectory();
        using var fixture = new LifecycleProtocolFixture(scenario, Extension);
        using var ui = new FakeWorkerUiOpenProject(fixture.SourcePath);
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            McpAccessMode.Full,
            audit.Path,
            fixture.SourcePath
        );
        var arguments = fixture.Arguments("open_project");
        arguments["forceRebind"] = true;
        arguments["dryRun"] = true;

        var document = CanonicalToolDocument.Read(
            await harness.Client.CallToolAsync("open_project", arguments)
        );

        LifecycleTestCalls.Phase(document, "preview");
        Assert.True(
            document.GetProperty("effects").GetProperty("willCloseSource").GetBoolean(),
            document.GetRawText()
        );
        Assert.Contains(document.GetProperty("guards").EnumerateArray(), guard =>
            guard.GetProperty("id").GetString() == guardId
        );
    }

    [Theory]
    [InlineData(".ap21_1", "Backup", "Backup.zap21_1")]
    [InlineData(".ap21_1", "Backup.zap21", "Backup.zap21_1")]
    [InlineData(".ap21_1", "Backup.zap21_1", "Backup.zap21_1")]
    [InlineData(".ap21", "Backup", "Backup.zap21")]
    [InlineData(".ap21", "Backup.zap21_1", "Backup.zap21")]
    public async Task ArchiveProject_PreviewNamesTheFileTheWorkerWrites(
        string extension,
        string name,
        string expected
    )
    {
        using var audit = new TempAuditDirectory();
        using var fixture = new LifecycleProtocolFixture(extension: extension);
        using var ui = new FakeWorkerUiOpenProject(fixture.SourcePath);
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            McpAccessMode.Full,
            audit.Path,
            fixture.SourcePath
        );
        var arguments = fixture.Arguments("archive_project");
        arguments["archiveName"] = name;
        arguments["dryRun"] = true;
        var preview = CanonicalToolDocument.Read(
            await harness.Client.CallToolAsync("archive_project", arguments)
        );
        LifecycleTestCalls.Phase(preview, "preview");
        Assert.Empty(Directory.GetFiles(fixture.ArchiveDirectory));

        arguments["dryRun"] = false;
        LifecycleTestCalls.Succeeded(
            CanonicalToolDocument.Read(
                await harness.Client.CallToolAsync("archive_project", arguments)
            )
        );

        var written = Assert.Single(Directory.GetFiles(fixture.ArchiveDirectory));
        Assert.Equal(expected, Path.GetFileName(written));
        Assert.Equal(
            written,
            preview.GetProperty("effects").GetProperty("archivePath").GetString()
        );
    }

    // The FakeWorker above stands in for the real worker, which is not linked into the tests. Both
    // real callers must pass the archived project's own path to the shared name function.
    [Fact]
    public void ArchiveName_HostAndWorkerPassTheProjectPath()
    {
        SourcePins.Contains(
            "ArchiveModeNames.EnsureArchiveExtension(archiveName, archiveMode, WindowsPath.FullNameOf(project.Path))",
            SourcePins.Read(
                "TiaMcpServer.OpennessWorker",
                "Openness",
                "Project",
                "ProjectLifecycleService.cs"
            )
        );
        SourcePins.Contains(
            "ArchiveModeNames.EnsureArchiveExtension(item.ArchiveName!, expected.ArchiveMode!, expected.SourcePath)",
            SourcePins.Read("TiaMcpServer", "ProjectLifecycle", "LifecycleWriteDomain.cs")
        );
    }
}
