using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using TiaMcpServer.Contracts.Safety;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.Json;
using TiaMcpServer.Safety.Pipeline;
using TiaMcpServer.Tests.TestSupport;
using Xunit;

namespace TiaMcpServer.Tests.Tools;

[Collection("Mcp protocol serial")]
public sealed class WritePreviewReferenceMcpTests
{
    [Fact]
    public async Task ArchiveReferenceRestoresNullAndFalseAndAuditsTheExactResponse()
    {
        using var fixture = new LifecycleProtocolFixture();
        using var audit = new TempAuditDirectory();
        using var requests = new FakeWorkerRequestLog(fixture.Root);
        using var uiOpen = new FakeWorkerUiOpenProject(fixture.SourcePath);
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            McpAccessMode.Full,
            audit.Path,
            fixture.SourcePath
        );

        var arguments = fixture.Arguments("archive_project");
        arguments["dryRun"] = true;
        arguments["mode"] = null;
        arguments["saveBeforeArchive"] = false;
        var preview = await harness.Client.CallToolAsync("archive_project", arguments);
        var id = ReadId(preview);
        Assert.DoesNotContain("archive_project", requests.Methods());

        var applied = await harness.Client.CallToolAsync("archive_project", Ref(id));
        Assert.True(CanonicalToolDocument.Read(applied).GetProperty("success").GetBoolean());
        Assert.True(harness.WorkerClient.BindingSnapshot.IsVerified);
        Assert.Single(requests.Methods(), method => method == "archive_project");

        var auditRecords = ReadAudit(audit.Path);
        Assert.Equal(2, auditRecords.Length);
        Assert.Equal(id, auditRecords[0].PreviewReference?.PreviewId);
        Assert.Equal(
            CanonicalJson.Serialize(arguments),
            auditRecords[0].PreviewReference!.InvocationArguments.GetRawText()
        );
        var reference = Assert.IsType<WriteAuditPreviewReference>(auditRecords[1].PreviewReference);
        Assert.Equal(id, reference.PreviewId);
        Assert.Equal(CanonicalJson.Serialize(Ref(id)), reference.InvocationArguments.GetRawText());
        arguments.Remove("dryRun");
        Assert.Equal(CanonicalJson.Serialize(arguments), reference.RestoredArguments?.GetRawText());
        Assert.Equal(
            auditRecords[0].RequestedOperations?.GetRawText(),
            auditRecords[1].RequestedOperations?.GetRawText()
        );
        Assert.Equal(
            Assert.IsType<TextContentBlock>(Assert.Single(applied.Content)).Text,
            auditRecords[1].ResponseText
        );

        var unavailable = await harness.Client.CallToolAsync("archive_project", Ref(id));
        AssertUnavailable(unavailable);
        Assert.True(harness.WorkerClient.BindingSnapshot.IsVerified);
        Assert.Single(requests.Methods(), method => method == "archive_project");
        var denied = ReadAudit(audit.Path)[^1];
        Assert.Equal("error", denied.Phase);
        Assert.Null(denied.RequestedOperations);
        Assert.Equal(id, denied.PreviewReference?.PreviewId);
        Assert.Null(denied.PreviewReference?.RestoredArguments);
    }

    [Fact]
    public async Task BlockedCreatePreviewKeepsItsGuardWithoutPublishingAnId()
    {
        using var fixture = new LifecycleProtocolFixture();
        using var audit = new TempAuditDirectory();
        using var requests = new FakeWorkerRequestLog(fixture.Root);
        using var uiOpen = new FakeWorkerUiOpenProject(null);
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            McpAccessMode.Full,
            audit.Path
        );

        var arguments = fixture.Arguments("create_project");
        Directory.CreateDirectory(Path.Combine(fixture.Root, (string)arguments["projectName"]!));
        arguments["dryRun"] = true;

        var preview = CanonicalToolDocument.Read(
            await harness.Client.CallToolAsync("create_project", arguments)
        );
        Assert.Equal("preview", preview.GetProperty("phase").GetString());
        Assert.Contains(
            preview.GetProperty("guards").EnumerateArray(),
            guard => guard.GetProperty("severity").GetString() == "block"
        );
        Assert.False(preview.TryGetProperty("previewId", out _));
        Assert.DoesNotContain("create_project", requests.Methods());
        Assert.Null(Assert.Single(ReadAudit(audit.Path)).PreviewReference);
    }

    [Fact]
    public async Task WrongToolCannotConsumeAnUnboundReferenceAndBindingChangeInvalidatesIt()
    {
        using var fixture = new LifecycleProtocolFixture();
        using var audit = new TempAuditDirectory();
        using var requests = new FakeWorkerRequestLog(fixture.Root);
        using var uiOpen = new FakeWorkerUiOpenProject(null);
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            McpAccessMode.Full,
            audit.Path
        );

        var arguments = fixture.Arguments("create_project");
        arguments["dryRun"] = true;
        var firstId = ReadId(await harness.Client.CallToolAsync("create_project", arguments));
        arguments["projectName"] = "Other";
        var secondId = ReadId(await harness.Client.CallToolAsync("create_project", arguments));

        AssertUnavailable(await harness.Client.CallToolAsync("open_project", Ref(secondId)));
        Assert.DoesNotContain("create_project", requests.Methods());

        var applied = CanonicalToolDocument.Read(
            await harness.Client.CallToolAsync("create_project", Ref(secondId))
        );
        Assert.True(applied.GetProperty("success").GetBoolean());
        AssertUnavailable(await harness.Client.CallToolAsync("create_project", Ref(firstId)));
        Assert.Single(requests.Methods(), method => method == "create_project");
    }

    [Fact]
    public async Task PreDispatchDeclineDoesNotResetTheZeroChangeFailureCount()
    {
        using var fixture = new LifecycleProtocolFixture();
        using var audit = new TempAuditDirectory();
        using var requests = new FakeWorkerRequestLog(fixture.Root);
        using var uiOpen = new FakeWorkerUiOpenProject(null);
        var prompts = 0;
        var options = new McpClientOptions
        {
            Capabilities = new ClientCapabilities
            {
                Elicitation = new ElicitationCapability { Form = new FormElicitationCapability() },
            },
            Handlers = new McpClientHandlers
            {
                ElicitationHandler = (_, _) =>
                {
                    prompts++;
                    return ValueTask.FromResult(new ElicitResult { Action = "decline" });
                },
            },
        };
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            McpAccessMode.ReadWrite,
            audit.Path,
            clientOptions: options
        );

        var arguments = fixture.Arguments("create_project");
        arguments["dryRun"] = true;
        var id = ReadId(await harness.Client.CallToolAsync("create_project", arguments));
        var destination = Path.Combine(fixture.Root, (string)arguments["projectName"]!);

        Directory.CreateDirectory(destination);
        var firstFailure = await harness.Client.CallToolAsync("create_project", Ref(id));
        Assert.Equal("guard_blocked", ErrorCategory(firstFailure));

        Directory.Delete(destination);
        var decline = await harness.Client.CallToolAsync("create_project", Ref(id));
        Assert.Equal("access_denied", ErrorCategory(decline));
        Assert.Equal(1, prompts);

        Directory.CreateDirectory(destination);
        var secondFailure = await harness.Client.CallToolAsync("create_project", Ref(id));
        Assert.Equal("guard_blocked", ErrorCategory(secondFailure));

        AssertUnavailable(await harness.Client.CallToolAsync("create_project", Ref(id)));
        Assert.DoesNotContain("create_project", requests.Methods());
    }

    [Fact]
    public async Task DeclinedBoundArchiveKeepsReferenceForAnAcceptedRetry()
    {
        using var fixture = new LifecycleProtocolFixture();
        using var audit = new TempAuditDirectory();
        using var requests = new FakeWorkerRequestLog(fixture.Root);
        using var uiOpen = new FakeWorkerUiOpenProject(fixture.SourcePath);
        var prompts = 0;
        var options = new McpClientOptions
        {
            Capabilities = new ClientCapabilities
            {
                Elicitation = new ElicitationCapability { Form = new FormElicitationCapability() },
            },
            Handlers = new McpClientHandlers
            {
                ElicitationHandler = (_, _) =>
                    ValueTask.FromResult(
                        ++prompts == 1
                            ? new ElicitResult { Action = "decline" }
                            : new ElicitResult
                            {
                                Action = "accept",
                                Content = new Dictionary<string, JsonElement>
                                {
                                    ["confirm"] = JsonSerializer.SerializeToElement(true),
                                },
                            }
                    ),
            },
        };
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            McpAccessMode.ReadWrite,
            audit.Path,
            fixture.SourcePath,
            clientOptions: options
        );

        var arguments = fixture.Arguments("archive_project");
        arguments["dryRun"] = true;
        arguments["saveBeforeArchive"] = false;
        var id = ReadId(await harness.Client.CallToolAsync("archive_project", arguments));

        var beforeDecline = requests.Methods().Length;
        var decline = await harness.Client.CallToolAsync("archive_project", Ref(id));
        Assert.Equal(WorkerFailureCategories.AccessDenied, ErrorCategory(decline));
        Assert.Equal(
            new[] { "probe_project_status_for_lifecycle" },
            requests.Methods().Skip(beforeDecline)
        );

        var applied = CanonicalToolDocument.Read(
            await harness.Client.CallToolAsync("archive_project", Ref(id))
        );
        Assert.True(applied.GetProperty("success").GetBoolean(), applied.GetRawText());
        Assert.Equal(2, prompts);
        Assert.Single(requests.Methods(), method => method == "archive_project");
        AssertUnavailable(await harness.Client.CallToolAsync("archive_project", Ref(id)));
    }

    private static Dictionary<string, object?> Ref(string id) => new() { ["previewId"] = id };

    private static string ReadId(CallToolResult result)
    {
        var preview = CanonicalToolDocument.Read(result);
        Assert.Equal("preview", preview.GetProperty("phase").GetString());
        var id = preview.GetProperty("previewId").GetString();
        Assert.NotNull(id);
        return id;
    }

    private static void AssertUnavailable(CallToolResult result) =>
        Assert.Equal(WorkerFailureCategories.ValidationError, ErrorCategory(result));

    private static string? ErrorCategory(CallToolResult result)
    {
        Assert.True(result.IsError);
        return CanonicalToolDocument
            .Read(result)
            .GetProperty("error")
            .GetProperty("category")
            .GetString();
    }

    private static WriteAuditRecord[] ReadAudit(string path) =>
        Directory
            .EnumerateFiles(path, "writes-*.jsonl")
            .SelectMany(File.ReadLines)
            .Select(CanonicalJson.Deserialize<WriteAuditRecord>)
            .ToArray();
}
