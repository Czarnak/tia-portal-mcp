using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using TiaMcpServer.Contracts.Project;
using TiaMcpServer.Contracts.Safety;
using TiaMcpServer.Contracts.Shared;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.Tests.TestSupport;
using TiaMcpServer.Worker;
using Xunit;

namespace TiaMcpServer.Tests.Tools;

[Collection("Mcp protocol serial")]
public sealed class LifecycleMcpProtocolTests
{
    public static IEnumerable<object[]> LifecycleTools =>
        new[]
        {
            "open_project",
            "create_project",
            "save_project",
            "save_project_as",
            "archive_project",
            "close_project",
        }.Select(tool => new object[] { tool });

    [Theory]
    [MemberData(nameof(LifecycleTools))]
    public Task ReadWrite_LifecycleAccept_Mutates(string tool) =>
        LifecycleConfirmationAsync(tool, McpAccessMode.ReadWrite, "accept", true);

    [Theory]
    [MemberData(nameof(LifecycleTools))]
    public Task ReadWrite_LifecycleDecline_NoMutation(string tool) =>
        LifecycleConfirmationAsync(tool, McpAccessMode.ReadWrite, "decline", false);

    [Theory]
    [MemberData(nameof(LifecycleTools))]
    public Task ReadWrite_LifecycleCancel_NoMutation(string tool) =>
        LifecycleConfirmationAsync(tool, McpAccessMode.ReadWrite, "cancel", false);

    [Theory]
    [MemberData(nameof(LifecycleTools))]
    public Task ReadWrite_NoElicitationCapability_AccessDenied(string tool) =>
        LifecycleConfirmationAsync(tool, McpAccessMode.ReadWrite, null, false);

    [Theory]
    [MemberData(nameof(LifecycleTools))]
    public Task Full_Lifecycle_MutatesWithoutElicitationAndVerifiesAfterMutation(string tool) =>
        LifecycleConfirmationAsync(tool, McpAccessMode.Full, "decline", true);

    [Theory]
    [InlineData("open_project", McpAccessMode.Full)]
    [InlineData("open_project", McpAccessMode.ReadWrite)]
    [InlineData("create_project", McpAccessMode.Full)]
    [InlineData("create_project", McpAccessMode.ReadWrite)]
    public Task BoundLifecycleOpener_UsesModeSpecificPreparation(string tool, McpAccessMode mode) =>
        LifecycleConfirmationAsync(tool, mode, "accept", true, bound: true);

    private static async Task LifecycleConfirmationAsync(
        string tool,
        McpAccessMode mode,
        string? action,
        bool applies,
        bool? bound = null
    )
    {
        using var audit = new TempAuditDirectory();
        using var fixture = new LifecycleProtocolFixture();
        using var requests = new FakeWorkerRequestLog(fixture.Root);
        var prompts = 0;
        var traceStart = 0;
        string[]? methodsAtPrompt = null;
        var options = action is null
            ? null
            : ClientOptions(
                (request, _) =>
                {
                    prompts++;
                    methodsAtPrompt = requests.Methods().Skip(traceStart).ToArray();
                    Assert.Contains(tool, request.Message);
                    Assert.Contains("confirm", request.RequestedSchema!.Required!);
                    return ValueTask.FromResult(
                        new ElicitResult
                        {
                            Action = action,
                            Content = new Dictionary<string, JsonElement>
                            {
                                ["confirm"] = JsonSerializer.SerializeToElement(true),
                            },
                        }
                    );
                }
            );
        var hasSource = bound ?? tool is not ("open_project" or "create_project");
        var source = hasSource ? fixture.SourcePath : null;
        using var uiOpen = new FakeWorkerUiOpenProject(source);
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            mode,
            audit.Path,
            source,
            clientOptions: options
        );
        var before = harness.WorkerClient.BindingSnapshot;
        var arguments = fixture.Arguments(tool);
        if (hasSource && tool == "open_project")
            arguments["forceRebind"] = true;
        traceStart = requests.Methods().Length;
        var result = await harness.Client.CallToolAsync(tool, arguments);
        var document = CanonicalToolDocument.Read(result);
        Assert.Equal(mode == McpAccessMode.ReadWrite && action is not null ? 1 : 0, prompts);
        Assert.Equal(applies, document.GetProperty("success").GetBoolean());
        Assert.Equal(!applies, result.IsError == true);
        Assert.Equal(applies ? "applied" : "blocked", document.GetProperty("phase").GetString());
        Assert.Equal("2.0", document.GetProperty("contractVersion").GetString());
        Assert.Empty(StructuredContractInspector.FindViolations(result));
        var trace = requests.Methods();
        var methods = trace.Skip(traceStart).Where(method => method != "hello").ToArray();
        Assert.Equal(
            applies ? new[] { tool } : Array.Empty<string>(),
            methods.Where(IsLifecycleMutation)
        );
        var previewProbe =
            tool == "open_project"
                ? "probe_open_project_rebind"
                : "probe_project_status_for_lifecycle";
        var plannedMethods = hasSource ? new[] { previewProbe } : Array.Empty<string>();
        if (methodsAtPrompt is not null)
            Assert.Equal(plannedMethods, methodsAtPrompt);
        var preparationMethods =
            mode == McpAccessMode.ReadWrite
                ? applies
                    ? plannedMethods.Concat(plannedMethods)
                    : plannedMethods
                : hasSource && tool == "open_project"
                    ? plannedMethods
                    : Array.Empty<string>();
        Assert.Equal(preparationMethods, methods.TakeWhile(method => method != tool));
        if (applies)
        {
            Assert.Contains("hello", trace);
            Assert.Equal(
                new[] { "get_basic_project_status" },
                methods.SkipWhile(method => method != tool).Skip(1)
            );
            Assert.Equal(
                mode == McpAccessMode.Full ? JsonValueKind.Null : JsonValueKind.Object,
                document.GetProperty("effects").ValueKind
            );
            Assert.Equal(
                "succeeded",
                document.GetProperty("result").GetProperty("status").GetString()
            );
            Assert.Equal(
                "succeeded",
                document.GetProperty("verification").GetProperty("status").GetString()
            );
        }
        else
        {
            Assert.Equal(
                "access_denied",
                document.GetProperty("error").GetProperty("category").GetString()
            );
            Assert.Equal(JsonValueKind.Null, document.GetProperty("result").ValueKind);
            Assert.True(before.SameBinding(harness.WorkerClient.BindingSnapshot));
            Assert.False(Directory.Exists(Path.Combine(fixture.Root, "Created")));
            Assert.False(Directory.Exists(Path.Combine(fixture.Root, "Copy")));
            Assert.Empty(Directory.EnumerateFileSystemEntries(fixture.ArchiveDirectory));
        }
        AssertAudit(
            audit.Path,
            result,
            null,
            checkGuard: false,
            confirmationBy: mode == McpAccessMode.Full ? "policy" : "client",
            confirmationOutcome: mode == McpAccessMode.Full
                ? "not_requested"
                : action switch
                {
                    "accept" => "confirmed",
                    "decline" => "declined",
                    "cancel" => "cancelled",
                    _ => "unsupported",
                },
            checkDirectItem: mode == McpAccessMode.Full
        );
    }

    [Fact]
    public async Task ReadWrite_OpenProject_BindsAndUnblocksWrites()
    {
        using var audit = new TempAuditDirectory();
        using var fixture = new LifecycleProtocolFixture();
        var prompts = 0;
        var options = ClientOptions(
            (_, _) =>
            {
                prompts++;
                return ValueTask.FromResult(
                    new ElicitResult
                    {
                        Action = "accept",
                        Content = new Dictionary<string, JsonElement>
                        {
                            ["confirm"] = JsonSerializer.SerializeToElement(true),
                        },
                    }
                );
            }
        );
        using var uiOpen = new FakeWorkerUiOpenProject(null);
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            McpAccessMode.ReadWrite,
            audit.Path,
            clientOptions: options
        );
        var before = await harness.Client.CallToolAsync(
            "compile_check",
            new Dictionary<string, object?>()
        );
        Assert.Equal(
            "binding_conflict",
            before.StructuredContent!.Value.GetProperty("error").GetProperty("category").GetString()
        );
        var opened = await harness.Client.CallToolAsync(
            "open_project",
            fixture.Arguments("open_project")
        );
        Assert.True(CanonicalToolDocument.Read(opened).GetProperty("success").GetBoolean());
        Assert.True(harness.WorkerClient.BindingSnapshot.IsVerified);
        Assert.Equal(fixture.DestinationPath, harness.WorkerClient.BindingSnapshot.ProjectPath);
        var saved = await harness.Client.CallToolAsync(
            "save_project",
            fixture.Arguments("save_project")
        );
        Assert.True(CanonicalToolDocument.Read(saved).GetProperty("success").GetBoolean());
        Assert.Equal(2, prompts);
    }

    [Theory]
    [InlineData("false")]
    [InlineData("\"true\"")]
    [InlineData("{}")]
    public async Task ReadWrite_ConfirmationRequiresLiteralTrueBoolean(string confirmJson)
    {
        using var audit = new TempAuditDirectory();
        using var fixture = new LifecycleProtocolFixture();
        using var requests = new FakeWorkerRequestLog(fixture.Root);
        using var uiOpen = new FakeWorkerUiOpenProject(fixture.SourcePath);
        using var confirm = JsonDocument.Parse(confirmJson);
        var prompts = 0;
        var options = ClientOptions(
            (_, _) =>
            {
                prompts++;
                return ValueTask.FromResult(
                    new ElicitResult
                    {
                        Action = "accept",
                        Content = new Dictionary<string, JsonElement>
                        {
                            ["confirm"] = confirm.RootElement.Clone(),
                        },
                    }
                );
            }
        );
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            McpAccessMode.ReadWrite,
            audit.Path,
            fixture.SourcePath,
            clientOptions: options
        );
        var traceStart = requests.Methods().Length;

        var result = await harness.Client.CallToolAsync(
            "save_project",
            fixture.Arguments("save_project")
        );

        LifecycleTestCalls.Rejected(result, WorkerFailureCategories.AccessDenied);
        Assert.Equal(1, prompts);
        Assert.Equal(
            new[] { "probe_project_status_for_lifecycle" },
            requests.Methods().Skip(traceStart)
        );
        AssertAudit(
            audit.Path,
            result,
            null,
            checkGuard: false,
            confirmationBy: "client",
            confirmationOutcome: "unconfirmed"
        );
    }

    [Theory]
    [InlineData("open_project", "probe_open_project_rebind")]
    [InlineData("close_project", "probe_project_status_for_lifecycle")]
    [InlineData("save_project_as", "probe_project_status_for_lifecycle")]
    public async Task ReadWrite_AcceptedConfirmation_RefusesChangedConsequences(
        string tool,
        string probeMethod
    )
    {
        using var audit = new TempAuditDirectory();
        using var fixture = new LifecycleProtocolFixture();
        using var requests = new FakeWorkerRequestLog(fixture.Root);
        using var uiOpen = new FakeWorkerUiOpenProject(fixture.SourcePath);
        var traceStart = 0;
        var prompts = 0;
        var options = ClientOptions(
            (_, _) =>
            {
                prompts++;
                Assert.Equal(new[] { probeMethod }, requests.Methods().Skip(traceStart));
                switch (tool)
                {
                    case "open_project":
                        File.WriteAllText(
                            fixture.SourcePath + ".external-borrowed",
                            "source ownership drift"
                        );
                        break;
                    case "close_project":
                        File.WriteAllText(
                            fixture.SourcePath + ".external-dirty",
                            "unsaved source state drift"
                        );
                        break;
                    case "save_project_as":
                        File.WriteAllText(
                            Path.Combine(fixture.Root, "Copy"),
                            "occupied destination"
                        );
                        break;
                }
                return ValueTask.FromResult(
                    new ElicitResult
                    {
                        Action = "accept",
                        Content = new Dictionary<string, JsonElement>
                        {
                            ["confirm"] = JsonSerializer.SerializeToElement(true),
                        },
                    }
                );
            }
        );
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            McpAccessMode.ReadWrite,
            audit.Path,
            fixture.SourcePath,
            clientOptions: options
        );
        traceStart = requests.Methods().Length;
        var before = harness.WorkerClient.BindingSnapshot;
        var arguments = fixture.Arguments(tool);
        if (tool == "open_project")
            arguments["forceRebind"] = true;
        if (tool == "close_project")
            arguments["saveBeforeClose"] = false;

        var result = await harness.Client.CallToolAsync(tool, arguments);

        LifecycleTestCalls.Rejected(result, WorkerFailureCategories.BindingConflict);
        Assert.Equal(1, prompts);
        Assert.Equal(new[] { probeMethod, probeMethod }, requests.Methods().Skip(traceStart));
        Assert.True(before.SameBinding(harness.WorkerClient.BindingSnapshot));
        AssertAudit(
            audit.Path,
            result,
            null,
            checkGuard: false,
            confirmationBy: "client",
            confirmationOutcome: "confirmed"
        );
    }

    [Theory]
    [InlineData(true, "applied", "archive_project")]
    [InlineData(false, "error", "probe_project_status_for_lifecycle")]
    public async Task Full_StaleOwnerRefusal_ReflectsWhetherMutationWasDispatched(
        bool saveBeforeArchive,
        string phase,
        string method
    )
    {
        using var audit = new TempAuditDirectory();
        using var fixture = new LifecycleProtocolFixture("-stale-owner");
        using var requests = new FakeWorkerRequestLog(fixture.Root);
        using var uiOpen = new FakeWorkerUiOpenProject(fixture.SourcePath);
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            McpAccessMode.Full,
            audit.Path,
            fixture.SourcePath
        );
        var traceStart = requests.Methods().Length;
        var arguments = fixture.Arguments("archive_project");
        arguments["saveBeforeArchive"] = saveBeforeArchive;

        var result = await harness.Client.CallToolAsync("archive_project", arguments);

        var document = CanonicalToolDocument.Read(result);
        LifecycleTestCalls.Phase(document, phase);
        Assert.False(document.GetProperty("success").GetBoolean());
        Assert.Equal(JsonValueKind.Null, document.GetProperty("effects").ValueKind);
        Assert.Equal(JsonValueKind.Null, document.GetProperty("verification").ValueKind);
        Assert.Equal(new[] { method }, requests.Methods().Skip(traceStart));
        Assert.Equal(
            ProjectBindingSnapshot.InvalidatedState,
            harness.WorkerClient.BindingSnapshot.State
        );
        Assert.Empty(Directory.EnumerateFileSystemEntries(fixture.ArchiveDirectory));
        if (saveBeforeArchive)
        {
            Assert.False(result.IsError);
            Assert.Equal(JsonValueKind.Null, document.GetProperty("error").ValueKind);
            var failure = document.GetProperty("result").GetProperty("failure");
            Assert.Equal(
                WorkerFailureCategories.BindingConflict,
                failure.GetProperty("category").GetString()
            );
            Assert.NotEmpty(document.GetProperty("warnings").EnumerateArray());
        }
        else
        {
            LifecycleTestCalls.Rejected(result, WorkerFailureCategories.BindingConflict);
            Assert.Equal(JsonValueKind.Null, document.GetProperty("result").ValueKind);
        }
        AssertAudit(
            audit.Path,
            result,
            null,
            checkGuard: false,
            confirmationBy: saveBeforeArchive ? "policy" : "none",
            checkDirectItem: true
        );
    }

    [Theory]
    [InlineData("create_project", "Created", false)]
    [InlineData("create_project", "Created", true)]
    [InlineData("save_project_as", "Copy", false)]
    [InlineData("save_project_as", "Copy", true)]
    public async Task OccupiedLifecycleDestination_PreviewsBlockButFullApplyDoesNotDispatch(
        string tool,
        string name,
        bool directory
    )
    {
        using var audit = new TempAuditDirectory();
        using var previewAudit = new TempAuditDirectory();
        using var fixture = new LifecycleProtocolFixture();
        using var requests = new FakeWorkerRequestLog(fixture.Root);
        var source = tool == "save_project_as" ? fixture.SourcePath : null;
        using var uiOpen = new FakeWorkerUiOpenProject(source);
        var destination = Path.Combine(fixture.Root, name);
        if (directory)
            Directory.CreateDirectory(destination);
        else
            File.WriteAllText(destination, "existing file");
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            McpAccessMode.Full,
            audit.Path,
            source
        );
        var afterSetup = requests.Methods().Length;

        var apply = await harness.Client.CallToolAsync(tool, fixture.Arguments(tool));

        LifecycleTestCalls.Rejected(apply, WorkerFailureCategories.GuardBlocked);
        var rejected = CanonicalToolDocument.Read(apply);
        LifecycleTestCalls.Phase(rejected, "blocked");
        Assert.Equal(JsonValueKind.Null, rejected.GetProperty("effects").ValueKind);
        Assert.Equal(
            "target_exists",
            Assert
                .Single(rejected.GetProperty("guards").EnumerateArray())
                .GetProperty("id")
                .GetString()
        );
        Assert.Empty(requests.Methods().Skip(afterSetup));
        AssertAudit(audit.Path, apply, null, confirmationBy: "none", checkDirectItem: true);

        await using var previewHarness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            McpAccessMode.Full,
            previewAudit.Path,
            source
        );
        var arguments = fixture.Arguments(tool);
        arguments["dryRun"] = true;
        var preview = CanonicalToolDocument.Read(
            await previewHarness.Client.CallToolAsync(tool, arguments)
        );

        LifecycleTestCalls.Phase(preview, "preview");
        LifecycleTestCalls.Succeeded(preview);
        Assert.True(preview.GetProperty("effects").GetProperty("targetExists").GetBoolean());
        Assert.Equal(
            "block",
            Assert
                .Single(preview.GetProperty("guards").EnumerateArray())
                .GetProperty("severity")
                .GetString()
        );
        Assert.DoesNotContain(tool, requests.Methods());
        if (directory)
            Assert.Empty(Directory.EnumerateFileSystemEntries(destination));
        else
            Assert.Equal("existing file", File.ReadAllText(destination));
    }

    [Theory]
    [InlineData("archive_project", "saveBeforeArchive")]
    [InlineData("close_project", "saveBeforeClose")]
    public async Task Full_NoSave_UnknownDirtyStateFailsInDirectPreparation(
        string tool,
        string option
    )
    {
        using var audit = new TempAuditDirectory();
        using var fixture = new LifecycleProtocolFixture("-unknown-dirty");
        using var requests = new FakeWorkerRequestLog(fixture.Root);
        using var uiOpen = new FakeWorkerUiOpenProject(fixture.SourcePath);
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            McpAccessMode.Full,
            audit.Path,
            fixture.SourcePath
        );
        var traceStart = requests.Methods().Length;
        var arguments = fixture.Arguments(tool);
        arguments[option] = false;

        var result = await harness.Client.CallToolAsync(tool, arguments);

        LifecycleTestCalls.Rejected(result, WorkerFailureCategories.ProtocolError);
        var document = CanonicalToolDocument.Read(result);
        LifecycleTestCalls.Phase(document, "error");
        Assert.Equal(JsonValueKind.Null, document.GetProperty("effects").ValueKind);
        Assert.Equal(
            new[] { "probe_project_status_for_lifecycle" },
            requests.Methods().Skip(traceStart)
        );
        Assert.True(harness.WorkerClient.BindingSnapshot.IsVerified);
        AssertAudit(
            audit.Path,
            result,
            null,
            checkGuard: false,
            confirmationBy: "none",
            checkDirectItem: true
        );
    }

    [Fact]
    public async Task Full_ArchiveNoSave_ProbesDirtyStateWithoutDescriptiveAdvisories()
    {
        using var audit = new TempAuditDirectory();
        using var fixture = new LifecycleProtocolFixture("-modified");
        using var requests = new FakeWorkerRequestLog(fixture.Root);
        using var uiOpen = new FakeWorkerUiOpenProject(fixture.SourcePath);
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            McpAccessMode.Full,
            audit.Path,
            fixture.SourcePath
        );
        var traceStart = requests.Methods().Length;
        var arguments = fixture.Arguments("archive_project");
        arguments["saveBeforeArchive"] = false;
        arguments["mode"] = ArchiveModeNames.DiscardRestorableDataAndCompressed;

        var document = CanonicalToolDocument.Read(
            await harness.Client.CallToolAsync("archive_project", arguments)
        );

        LifecycleTestCalls.Succeeded(document);
        Assert.Equal(JsonValueKind.Null, document.GetProperty("effects").ValueKind);
        Assert.Empty(document.GetProperty("guards").EnumerateArray());
        Assert.Equal(
            new[]
            {
                "probe_project_status_for_lifecycle",
                "archive_project",
                "get_basic_project_status",
            },
            requests.Methods().Skip(traceStart)
        );
        Assert.True(
            document
                .GetProperty("verification")
                .GetProperty("value")
                .GetProperty("isModified")
                .GetBoolean()
        );
        Assert.True(File.Exists(Path.Combine(fixture.ArchiveDirectory, "Fixture.zap21")));
    }

    [Fact]
    public async Task Full_ArchiveInsideSourceFolder_BlocksBeforeSaveOrArchive()
    {
        using var audit = new TempAuditDirectory();
        using var fixture = new LifecycleProtocolFixture("-modified");
        using var requests = new FakeWorkerRequestLog(fixture.Root);
        using var uiOpen = new FakeWorkerUiOpenProject(fixture.SourcePath);
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            McpAccessMode.Full,
            audit.Path,
            fixture.SourcePath
        );
        var traceStart = requests.Methods().Length;
        var arguments = fixture.Arguments("archive_project");
        var sourceDirectory = Path.GetDirectoryName(fixture.SourcePath)!;
        arguments["archiveDirectory"] = sourceDirectory;

        var result = await harness.Client.CallToolAsync("archive_project", arguments);

        LifecycleTestCalls.Rejected(result, WorkerFailureCategories.GuardBlocked);
        var document = CanonicalToolDocument.Read(result);
        Assert.Equal(JsonValueKind.Null, document.GetProperty("effects").ValueKind);
        var guard = Assert.Single(document.GetProperty("guards").EnumerateArray());
        Assert.Equal("archive_inside_project_folder", guard.GetProperty("id").GetString());
        Assert.Empty(requests.Methods().Skip(traceStart));
        Assert.Equal(
            fixture.SourcePath,
            Assert.Single(Directory.EnumerateFileSystemEntries(sourceDirectory))
        );
        AssertAudit(audit.Path, result, null, confirmationBy: "none", checkDirectItem: true);
    }

    [Theory]
    [InlineData("read-only")]
    [InlineData("read-write")]
    [InlineData("full")]
    public async Task ReadWithoutIdentity_DeniedBeforeProjectResolution_WithoutOpeningOrChangingState(
        string mode
    )
    {
        using var fixture = new LifecycleProtocolFixture();
        using var requests = new FakeWorkerRequestLog(fixture.Root);
        using var uiOpen = new FakeWorkerUiOpenProject(null);
        using var transport = new PersistentWorkerTransport(
            FakeWorkerLocator.Locate(),
            TimeSpan.FromSeconds(5),
            workerArgs: "--access-mode " + mode
        );

        var before = await transport.SendAsync(
            new WorkerRequest { Method = "get_basic_project_status" }
        );
        Assert.True(before.Success, before.Error);
        var beforeIdentity = Assert.IsType<WorkerSessionIdentity>(before.SessionIdentity);
        Assert.Null(beforeIdentity.ProjectPath);

        var response = await transport.SendAsync(
            new WorkerRequest { Method = "read_hardware_config", ProjectPath = "ok" }
        );

        Assert.False(response.Success);
        Assert.Equal(WorkerFailureCategories.BindingConflict, response.FailureCategory);
        Assert.Equal(
            "This operation requires expected worker/Portal/project session identity.",
            response.Error
        );
        Assert.Null(response.SessionIdentity);
        var after = await transport.SendAsync(
            new WorkerRequest { Method = "get_basic_project_status" }
        );
        Assert.True(after.Success, after.Error);
        var afterIdentity = Assert.IsType<WorkerSessionIdentity>(after.SessionIdentity);
        Assert.Equal(beforeIdentity.WorkerSessionId, afterIdentity.WorkerSessionId);
        Assert.Equal(beforeIdentity.SessionGeneration, afterIdentity.SessionGeneration);
        Assert.Equal(beforeIdentity.PortalProcessId, afterIdentity.PortalProcessId);
        Assert.Equal(beforeIdentity.ProjectPath, afterIdentity.ProjectPath);
        var methods = requests.Methods();
        Assert.Contains("hello", methods);
        Assert.Contains("read_hardware_config", methods);
        Assert.DoesNotContain("open_project", methods);
    }

    [Theory]
    [InlineData("save_project", "confirm")]
    [InlineData("close_project", "saveBeforeClose")]
    [InlineData("open_project", "forceRebind")]
    [InlineData("open_project", "projectPath")]
    [InlineData("archive_project", "dryRun")]
    public async Task LifecycleArgumentShapeErrors_AreCanonicalAndUnaudited(string tool, string key)
    {
        using var audit = new TempAuditDirectory();
        Directory.CreateDirectory(audit.Path);
        using var requests = new FakeWorkerRequestLog(audit.Path);
        var prompts = 0;
        var options = ClientOptions(
            (_, _) =>
            {
                prompts++;
                return ValueTask.FromResult(
                    new ElicitResult
                    {
                        Action = "accept",
                        Content = new Dictionary<string, JsonElement>
                        {
                            ["confirm"] = JsonSerializer.SerializeToElement(true),
                        },
                    }
                );
            }
        );
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            McpAccessMode.ReadWrite,
            audit.Path,
            clientOptions: options
        );
        var before = requests.Methods();
        var arguments = tool switch
        {
            "save_project" => new Dictionary<string, object?> { ["confirm"] = true },
            "close_project" => new Dictionary<string, object?> { ["saveBeforeClose"] = null },
            "open_project" when key == "projectPath" => new Dictionary<string, object?>
            {
                ["projectPath"] = null,
            },
            "open_project" => new Dictionary<string, object?>
            {
                ["projectPath"] = "C:\\Fixture\\Project.ap21",
                ["forceRebind"] = null,
            },
            _ => new Dictionary<string, object?>
            {
                ["archiveDirectory"] = "C:\\Archive",
                ["archiveName"] = "a",
                ["dryRun"] = "true",
            },
        };
        Assert.True(arguments.ContainsKey(key));

        var result = await harness.Client.CallToolAsync(tool, arguments);

        ArgumentRejectionAssert.IsCanonicalValidationError(result, tool);
        Assert.Equal("error", result.StructuredContent!.Value.GetProperty("phase").GetString());
        Assert.Equal(tool, result.StructuredContent.Value.GetProperty("tool").GetString());
        Assert.Empty(Network.NetworkGuardedWriteMcpTests.AuditLines(audit.Path));
        Assert.Equal(before, requests.Methods());
        Assert.Equal(0, prompts);
    }

    private static bool IsLifecycleMutation(string method) =>
        method
            is "open_project"
                or "create_project"
                or "save_project"
                or "save_project_as"
                or "archive_project"
                or "close_project";

    [Theory]
    [InlineData("accept", true, true, "confirmed")]
    [InlineData("accept", false, false, "unconfirmed")]
    [InlineData("decline", true, false, "declined")]
    [InlineData("cancel", true, false, "cancelled")]
    public async Task ReadWrite_ModifiedClose_ConfirmsAndAuditsOutcome(
        string action,
        bool confirm,
        bool applied,
        string outcome
    )
    {
        using var audit = new TempAuditDirectory();
        using var fixture = new LifecycleProtocolFixture("-modified");
        var prompts = new List<string>();
        var options = ClientOptions(
            (request, _) =>
            {
                prompts.Add(request.Message);
                Assert.Contains(
                    fixture.SourcePath,
                    request.Message,
                    StringComparison.OrdinalIgnoreCase
                );
                Assert.Contains("confirm", request.RequestedSchema!.Required!);
                return ValueTask.FromResult(
                    new ElicitResult
                    {
                        Action = action,
                        Content = new Dictionary<string, JsonElement>
                        {
                            ["confirm"] = JsonSerializer.SerializeToElement(confirm),
                        },
                    }
                );
            }
        );
        using var uiOpen = new FakeWorkerUiOpenProject(fixture.SourcePath);
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            McpAccessMode.ReadWrite,
            audit.Path,
            fixture.SourcePath,
            clientOptions: options
        );

        var result = await harness.Client.CallToolAsync(
            "close_project",
            new Dictionary<string, object?> { ["saveBeforeClose"] = false }
        );

        Assert.Single(prompts);
        var document = CanonicalToolDocument.Read(result);
        Assert.Equal(applied, document.GetProperty("success").GetBoolean());
        Assert.Equal(!applied, result.IsError == true);
        Assert.Equal(applied ? "applied" : "blocked", document.GetProperty("phase").GetString());
        if (!applied)
            Assert.Equal(
                "access_denied",
                document.GetProperty("error").GetProperty("category").GetString()
            );
        Assert.Equal(
            applied ? ProjectBindingSnapshot.UnboundState : ProjectBindingSnapshot.VerifiedState,
            harness.WorkerClient.BindingSnapshot.State
        );
        Assert.Empty(StructuredContractInspector.FindViolations(result));
        if (outcome is "declined" or "unconfirmed")
        {
            var message = document.GetProperty("error").GetProperty("message").GetString()!;
            Assert.Contains($"MCP client returned '{outcome}'", message);
            Assert.Contains("does not prove that a person saw a prompt", message);
        }
        AssertAudit(
            audit.Path,
            result,
            applied ? "client" : null,
            confirmationBy: "client",
            confirmationOutcome: outcome
        );
    }

    [Fact]
    public async Task Full_ModifiedClose_UnsupportedClient_UsesPolicy()
    {
        using var audit = new TempAuditDirectory();
        using var fixture = new LifecycleProtocolFixture("-modified");
        using var uiOpen = new FakeWorkerUiOpenProject(fixture.SourcePath);
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            McpAccessMode.Full,
            audit.Path,
            fixture.SourcePath
        );
        var result = await harness.Client.CallToolAsync(
            "close_project",
            new Dictionary<string, object?> { ["saveBeforeClose"] = false }
        );

        Assert.False(result.IsError == true);
        Assert.True(CanonicalToolDocument.Read(result).GetProperty("success").GetBoolean());
        Assert.Equal(
            ProjectBindingSnapshot.UnboundState,
            harness.WorkerClient.BindingSnapshot.State
        );
        AssertAudit(audit.Path, result, "policy");
    }

    [Fact]
    public async Task ReadWrite_ModifiedClose_UrlOnlyCapability_DeniesWithoutFormOrMutation()
    {
        using var audit = new TempAuditDirectory();
        using var fixture = new LifecycleProtocolFixture("-modified");
        using var requests = new FakeWorkerRequestLog(fixture.Root);
        var prompts = 0;
        var options = new McpClientOptions
        {
            Capabilities = new ClientCapabilities
            {
                Elicitation = new ElicitationCapability { Url = new UrlElicitationCapability() },
            },
            Handlers = new McpClientHandlers
            {
                ElicitationHandler = (_, _) =>
                {
                    prompts++;
                    return ValueTask.FromResult(
                        new ElicitResult
                        {
                            Action = "accept",
                            Content = new Dictionary<string, JsonElement>
                            {
                                ["confirm"] = JsonSerializer.SerializeToElement(true),
                            },
                        }
                    );
                },
            },
        };
        using var uiOpen = new FakeWorkerUiOpenProject(fixture.SourcePath);
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            McpAccessMode.ReadWrite,
            audit.Path,
            fixture.SourcePath,
            clientOptions: options
        );
        var before = harness.WorkerClient.BindingSnapshot;

        var result = await harness.Client.CallToolAsync(
            "close_project",
            new Dictionary<string, object?> { ["saveBeforeClose"] = false }
        );

        var document = CanonicalToolDocument.Read(result);
        Assert.Equal(0, prompts);
        Assert.True(result.IsError == true);
        Assert.False(document.GetProperty("success").GetBoolean());
        Assert.Equal("blocked", document.GetProperty("phase").GetString());
        Assert.Equal(
            "access_denied",
            document.GetProperty("error").GetProperty("category").GetString()
        );
        Assert.True(before.SameBinding(harness.WorkerClient.BindingSnapshot));
        var status = await harness.WorkerClient.GetProjectStatusAsync(null);
        Assert.True(status.Success, status.Error);
        Assert.Equal(fixture.SourcePath, status.SessionIdentity!.ProjectPath);
        var methods = requests.Methods();
        Assert.Contains("hello", methods); // Prove recording is active before trusting absence.
        Assert.Contains("get_project_status", methods);
        Assert.DoesNotContain(methods, IsLifecycleMutation);
        Assert.Empty(StructuredContractInspector.FindViolations(result));
        AssertAudit(
            audit.Path,
            result,
            null,
            confirmationBy: "client",
            confirmationOutcome: "failed"
        );
    }

    [Fact]
    public async Task Full_ModifiedClose_UrlOnlyCapability_UsesPolicyWithoutSendingAForm()
    {
        using var audit = new TempAuditDirectory();
        using var fixture = new LifecycleProtocolFixture("-modified");
        var prompts = 0;
        var options = new McpClientOptions
        {
            Capabilities = new ClientCapabilities
            {
                Elicitation = new ElicitationCapability { Url = new UrlElicitationCapability() },
            },
            Handlers = new McpClientHandlers
            {
                ElicitationHandler = (_, _) =>
                {
                    prompts++;
                    return ValueTask.FromResult(
                        new ElicitResult
                        {
                            Action = "accept",
                            Content = new Dictionary<string, JsonElement>
                            {
                                ["confirm"] = JsonSerializer.SerializeToElement(true),
                            },
                        }
                    );
                },
            },
        };
        using var uiOpen = new FakeWorkerUiOpenProject(fixture.SourcePath);
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            McpAccessMode.Full,
            audit.Path,
            fixture.SourcePath,
            clientOptions: options
        );
        var result = await harness.Client.CallToolAsync(
            "close_project",
            new Dictionary<string, object?> { ["saveBeforeClose"] = false }
        );
        Assert.Equal(0, prompts);
        Assert.False(result.IsError == true);
        Assert.True(CanonicalToolDocument.Read(result).GetProperty("success").GetBoolean());
        Assert.Equal(
            ProjectBindingSnapshot.UnboundState,
            harness.WorkerClient.BindingSnapshot.State
        );
        AssertAudit(audit.Path, result, "policy");
    }

    [Fact]
    public async Task Full_DryRun_ReportsPolicyGuard_WithoutPromptOrClose()
    {
        using var audit = new TempAuditDirectory();
        using var fixture = new LifecycleProtocolFixture("-modified");
        var prompts = 0;
        var options = ClientOptions(
            (_, _) =>
            {
                prompts++;
                return ValueTask.FromResult(new ElicitResult { Action = "accept" });
            }
        );
        using var uiOpen = new FakeWorkerUiOpenProject(fixture.SourcePath);
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            McpAccessMode.Full,
            audit.Path,
            fixture.SourcePath,
            clientOptions: options
        );
        var result = await harness.Client.CallToolAsync(
            "close_project",
            new Dictionary<string, object?> { ["saveBeforeClose"] = false, ["dryRun"] = true }
        );

        var document = CanonicalToolDocument.Read(result);
        Assert.Equal(0, prompts);
        Assert.Equal("preview", document.GetProperty("phase").GetString());
        Assert.True(document.GetProperty("success").GetBoolean());
        var guard = Assert.Single(document.GetProperty("guards").EnumerateArray());
        Assert.True(guard.GetProperty("acknowledged").GetBoolean());
        Assert.Equal(JsonValueKind.Null, document.GetProperty("result").ValueKind);
        Assert.Equal(JsonValueKind.Null, document.GetProperty("verification").ValueKind);
        Assert.True(harness.WorkerClient.BindingSnapshot.IsVerified);
        AssertAudit(audit.Path, result, null);
    }

    [Fact]
    public async Task Full_CloseWithoutSaveModified_ExecutesWithPolicyGuard()
    {
        using var audit = new TempAuditDirectory();
        using var fixture = new LifecycleProtocolFixture("-modified");
        using var requests = new FakeWorkerRequestLog(fixture.Root);
        using var uiOpen = new FakeWorkerUiOpenProject(fixture.SourcePath);
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            McpAccessMode.Full,
            audit.Path,
            fixture.SourcePath
        );
        var traceStart = requests.Methods().Length;
        var result = await harness.Client.CallToolAsync(
            "close_project",
            new Dictionary<string, object?> { ["saveBeforeClose"] = false }
        );
        Assert.False(result.IsError == true);
        var document = CanonicalToolDocument.Read(result);
        LifecycleTestCalls.Succeeded(document);
        Assert.Equal(JsonValueKind.Null, document.GetProperty("effects").ValueKind);
        var guard = Assert.Single(document.GetProperty("guards").EnumerateArray());
        Assert.Equal("discards_unsaved_changes", guard.GetProperty("id").GetString());
        Assert.True(guard.GetProperty("acknowledged").GetBoolean());
        Assert.Equal(
            new[]
            {
                "probe_project_status_for_lifecycle",
                "close_project",
                "get_basic_project_status",
            },
            requests.Methods().Skip(traceStart)
        );
        AssertAudit(audit.Path, result, "policy", checkDirectItem: true);
    }

    [Theory]
    [InlineData("-worker-failure", "failed")]
    [InlineData("-malformed", "failed")]
    [InlineData("-verification-failure", "succeeded")]
    public async Task AttemptedFailures_PreserveTypedOutcome_WithoutTopLevelRejection(
        string scenario,
        string mutationStatus
    )
    {
        using var audit = new TempAuditDirectory();
        using var fixture = new LifecycleProtocolFixture(scenario);
        using var uiOpen = new FakeWorkerUiOpenProject(fixture.SourcePath);
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            McpAccessMode.Full,
            audit.Path,
            fixture.SourcePath
        );
        var result = await harness.Client.CallToolAsync(
            "save_project",
            fixture.Arguments("save_project")
        );
        var document = CanonicalToolDocument.Read(result);
        Assert.False(result.IsError == true);
        Assert.False(document.GetProperty("success").GetBoolean());
        Assert.Equal("applied", document.GetProperty("phase").GetString());
        Assert.Equal(JsonValueKind.Null, document.GetProperty("error").ValueKind);
        Assert.Equal(
            mutationStatus,
            document.GetProperty("result").GetProperty("status").GetString()
        );
        if (scenario == "-verification-failure")
        {
            Assert.Equal(
                "failed",
                document.GetProperty("verification").GetProperty("status").GetString()
            );
            Assert.NotEmpty(document.GetProperty("warnings").EnumerateArray());
        }
        Assert.Empty(StructuredContractInspector.FindViolations(result));
        AssertAudit(audit.Path, result, null, checkGuard: false);
    }

    [Theory]
    [InlineData("open_project")]
    [InlineData("create_project")]
    [InlineData("save_project")]
    [InlineData("save_project_as")]
    [InlineData("archive_project")]
    [InlineData("close_project")]
    public async Task EveryLifecycleDryRun_PreservesSourceAndFilesystem(string tool)
    {
        using var audit = new TempAuditDirectory();
        using var fixture = new LifecycleProtocolFixture();
        // Exercise create from an unbound session and the other tools from a verified source.
        var source = tool == "create_project" ? null : fixture.SourcePath;
        using var uiOpen = new FakeWorkerUiOpenProject(source);
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            McpAccessMode.Full,
            audit.Path,
            source
        );
        var before = harness.WorkerClient.BindingSnapshot;
        var arguments = fixture.Arguments(tool);
        arguments["dryRun"] = true;
        if (tool == "open_project")
            arguments["forceRebind"] = true;
        var result = await harness.Client.CallToolAsync(tool, arguments);
        var document = CanonicalToolDocument.Read(result);
        Assert.False(result.IsError == true);
        Assert.Equal("preview", document.GetProperty("phase").GetString());
        Assert.True(document.GetProperty("success").GetBoolean(), document.GetRawText());
        Assert.True(before.SameBinding(harness.WorkerClient.BindingSnapshot));
        Assert.False(Directory.Exists(Path.Combine(fixture.Root, "Created")));
        Assert.False(Directory.Exists(Path.Combine(fixture.Root, "Copy")));
        Assert.Empty(Directory.EnumerateFileSystemEntries(fixture.ArchiveDirectory));
        Assert.Empty(StructuredContractInspector.FindViolations(result));
        AssertAudit(audit.Path, result, null, checkGuard: false);
    }

    private static McpClientOptions ClientOptions(
        Func<ElicitRequestParams, CancellationToken, ValueTask<ElicitResult>> handler
    ) =>
        new()
        {
            Capabilities = new ClientCapabilities
            {
                Elicitation = new ElicitationCapability { Form = new FormElicitationCapability() },
            },
            Handlers = new McpClientHandlers
            {
                ElicitationHandler = (request, cancellationToken) =>
                    handler(
                        request
                            ?? throw new InvalidOperationException(
                                "The confirmation request is required."
                            ),
                        cancellationToken
                    ),
            },
        };

    private static void AssertAudit(
        string directory,
        CallToolResult result,
        string? satisfaction,
        bool checkGuard = true,
        string? confirmationBy = null,
        string? confirmationOutcome = null,
        bool checkDirectItem = false
    )
    {
        var lines = Directory
            .GetFiles(directory, "writes-*.jsonl")
            .SelectMany(File.ReadLines)
            .ToArray();
        var line = Assert.Single(lines);
        using var record = JsonDocument.Parse(line);
        var text = Assert.Single(result.Content.OfType<TextContentBlock>()).Text;
        Assert.Equal(text, record.RootElement.GetProperty("responseText").GetString());
        Assert.Equal(
            "sha256:" + ContentHashRules.Sha256Hex(text),
            record.RootElement.GetProperty("responseHash").GetString()
        );
        Assert.Equal(2, record.RootElement.GetProperty("recordVersion").GetInt32());
        var confirmation = record.RootElement.GetProperty("confirmation");
        Assert.Equal(
            confirmationBy
                ?? (
                    CanonicalToolDocument.Read(result).GetProperty("phase").GetString() == "preview"
                        ? "none"
                        : "policy"
                ),
            confirmation.GetProperty("by").GetString()
        );
        Assert.Equal(
            confirmationOutcome ?? "not_requested",
            confirmation.GetProperty("outcome").GetString()
        );
        if (checkGuard)
        {
            var guard = Assert.Single(record.RootElement.GetProperty("guards").EnumerateArray());
            Assert.Equal(satisfaction, guard.GetProperty("satisfiedBy").GetString());
        }
        if (checkDirectItem)
        {
            var item = Assert.Single(record.RootElement.GetProperty("items").EnumerateArray());
            Assert.Equal(JsonValueKind.Null, item.GetProperty("target").ValueKind);
            Assert.Empty(item.GetProperty("preconditions").EnumerateArray());
            Assert.False(item.TryGetProperty("resolvedOperation", out _));
            var status = item.GetProperty("status").GetString();
            var document = CanonicalToolDocument.Read(result);
            if (document.GetProperty("phase").GetString() is "blocked" or "error")
            {
                Assert.Equal("skipped", status);
                Assert.Equal(JsonValueKind.Null, item.GetProperty("durationMs").ValueKind);
            }
            else
            {
                Assert.Equal(
                    document.GetProperty("result").GetProperty("status").GetString(),
                    status
                );
            }
        }
    }
}
