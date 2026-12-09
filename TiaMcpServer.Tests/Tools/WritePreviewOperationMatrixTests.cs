using System.Text.Json;
using System.Text.Json.Serialization;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using TiaMcpServer.Contracts.Library;
using TiaMcpServer.Contracts.Safety;
using TiaMcpServer.Contracts.Vci;
using TiaMcpServer.Hmi;
using TiaMcpServer.Library;
using TiaMcpServer.Network;
using TiaMcpServer.Plc;
using TiaMcpServer.Tests.Hmi;
using TiaMcpServer.Tests.Library;
using TiaMcpServer.Tests.Network;
using TiaMcpServer.Tests.Plc;
using TiaMcpServer.Tests.TestSupport;
using TiaMcpServer.Tests.Vci;
using TiaMcpServer.Vci;
using Xunit;

namespace TiaMcpServer.Tests.Tools;

[Collection("Mcp protocol serial")]
public sealed class WritePreviewOperationMatrixTests
{
    private static readonly JsonSerializerOptions RequestJson = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static IEnumerable<object[]> PlcCases =>
        PlcOperationCatalog.WriteOperationNames.Select(operation => new object[] { operation });

    public static IEnumerable<object[]> LifecycleCases =>
        from entry in LifecycleMcpProtocolTests.LifecycleTools
        from mode in new[] { McpAccessMode.ReadWrite, McpAccessMode.Full }
        select new[] { entry[0], mode };

    public static IEnumerable<object[]> PromptingLibraryCases =>
        LibraryWriteMethods.LifecycleOperations.Select(operation => new object[] { operation });

    [Theory]
    [MemberData(nameof(PlcCases))]
    public Task Plc_ReferenceMatchesDirectApply(string operation) =>
        AssertBatchFormsAsync(
            "plc_write",
            "plc-write-roundtrip",
            "3.0",
            McpAccessMode.ReadWrite,
            [operation],
            [operation == "patch_block_logic" ? "update_block_logic" : operation],
            async (harness, _) =>
            {
                var request = await PlcDirectApplyTests.RequestAsync(
                    harness.WorkerClient,
                    operation,
                    async seed =>
                    {
                        var seeded = CanonicalToolDocument.Read(
                            await harness.Client.CallToolAsync("plc_write", PlcArguments(seed))
                        );
                        Assert.True(
                            seeded.GetProperty("success").GetBoolean(),
                            seeded.GetRawText()
                        );
                    }
                );
                return PlcArguments(request);
            }
        );

    [Fact]
    public Task Network_ReferenceMatchesAllDirectWrites()
    {
        var operations = NetworkGuardedWriteMcpTests.AllFiveOperations("subnet-1");
        var names = operations.Select(item => item.Operation).ToArray();
        AssertCatalog(NetworkOperationCatalog.WriteOperationNames, names);
        return AssertBatchFormsAsync(
            "network_write",
            "network-guarded",
            "3.0",
            McpAccessMode.ReadWrite,
            names,
            names,
            (_, _) => BatchArguments(operations)
        );
    }

    [Fact]
    public Task Hmi_ReferenceMatchesAllDirectWrites()
    {
        var items = HmiGuardedWriteMcpTests.AllNineOperations();
        var names = OperationNames(items);
        AssertCatalog(HmiWriteCatalog.OperationNames, names);
        return AssertBatchFormsAsync(
            "hmi_write",
            "hmi-write-roundtrip",
            "3.0",
            McpAccessMode.ReadWrite,
            names,
            names.Select(operation => "hmi_" + operation).ToArray(),
            (_, _) => BatchArguments(items)
        );
    }

    [Fact]
    public Task Vci_ReferenceMatchesAllDirectWrites()
    {
        var items = VciGuardedWriteMcpTests.AllSixOperations(
            Path.Combine(Path.GetTempPath(), "example-vci-workspace")
        );
        var names = OperationNames(items);
        AssertCatalog(VciWriteCatalog.OperationNames, names);
        return AssertBatchFormsAsync(
            "vci_write",
            "vci-write-roundtrip",
            "3.0",
            McpAccessMode.ReadWrite,
            names,
            names.Select(VciMethods.ForOperation).ToArray(),
            (_, root) =>
                BatchArguments(
                    VciGuardedWriteMcpTests.AllSixOperations(Path.Combine(root, "workspace"))
                )
        );
    }

    [Theory]
    [InlineData(McpAccessMode.Full)]
    [InlineData(McpAccessMode.ReadWrite)]
    public Task Library_ReferenceMatchesDirectWritesForTheWholeModeCatalog(McpAccessMode mode)
    {
        var cases = LibraryWriteMcpTests.QualificationCases(mode);
        AssertCatalog(
            mode == McpAccessMode.Full
                ? LibraryWriteMethods.Operations
                : LibraryWriteMethods.Operations.Except(LibraryWriteMethods.LifecycleOperations),
            cases.Select(row => row.Item.Operation)
        );
        return AssertLibraryFormsAsync(cases, mode, expectedPrompts: 0);
    }

    [Theory]
    [MemberData(nameof(PromptingLibraryCases))]
    public Task Library_ReadWriteReferencePromptsOnceForEachLifecycleOperation(string operation)
    {
        var row = Assert.Single(
            LibraryWriteMcpTests.QualificationCases(McpAccessMode.Full),
            row => row.Item.Operation == operation
        );
        return AssertLibraryFormsAsync([row], McpAccessMode.ReadWrite, expectedPrompts: 1);
    }

    [Fact]
    public Task Library_ReadWriteReferencePromptsOnceForAMixedBatch()
    {
        var cases = LibraryWriteMcpTests
            .QualificationCases(McpAccessMode.Full)
            .Where(row => row.Item.Operation is "save_global" or "set_comments")
            .ToArray();
        Assert.Equal(2, cases.Length);
        return AssertLibraryFormsAsync(cases, McpAccessMode.ReadWrite, expectedPrompts: 1);
    }

    [Theory]
    [MemberData(nameof(LifecycleCases))]
    public async Task Lifecycle_ReferenceMatchesDirectApplyAndConfirmation(
        string tool,
        McpAccessMode mode
    )
    {
        var expectedPrompts = mode == McpAccessMode.ReadWrite ? 1 : 0;
        var direct = await RunLifecycleFormAsync(
            tool,
            mode,
            applyByReference: false,
            expectedPrompts
        );
        var reference = await RunLifecycleFormAsync(
            tool,
            mode,
            applyByReference: true,
            expectedPrompts
        );
        Assert.Equal(direct, reference);
    }

    [Fact]
    public async Task Plc_ReferencePatchRechecksHashAndRetiresAfterTwoConfirmedZeroChangeFailures()
    {
        using var audit = new TempAuditDirectory();
        Directory.CreateDirectory(audit.Path);
        using var requests = new FakeWorkerRequestLog(audit.Path);
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            McpAccessMode.ReadWrite,
            audit.Path,
            startupProjectPath: "plc-write-roundtrip"
        );
        var patch = await PlcDirectApplyTests.RequestAsync(
            harness.WorkerClient,
            "patch_block_logic",
            _ =>
                throw new InvalidOperationException(
                    "This patch fixture does not need a seed write."
                )
        );
        var previewArguments = PlcArguments(patch);
        previewArguments["dryRun"] = true;
        var preview = CanonicalToolDocument.Read(
            await harness.Client.CallToolAsync("plc_write", previewArguments)
        );
        var reference = PreviewId(preview);

        var newer = PlcGuardedWriteFixture.UpdateBlock(
            "intervening",
            patch.BlockPath!,
            patch.ExpectedContentHash!
        );
        var change = CanonicalToolDocument.Read(
            await harness.Client.CallToolAsync("plc_write", PlcArguments(newer))
        );
        Assert.True(change.GetProperty("success").GetBoolean(), change.GetRawText());

        var arguments = new Dictionary<string, object?>
        {
            ["previewId"] = reference,
            ["dryRun"] = false,
        };
        var start = requests.Methods().Length;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var stale = CanonicalToolDocument.Read(
                await harness.Client.CallToolAsync("plc_write", arguments)
            );
            Assert.Equal("applied", stale.GetProperty("phase").GetString());
            var item = Assert.Single(
                stale.GetProperty("batch").GetProperty("operations").EnumerateArray()
            );
            Assert.Equal(
                "state_changed",
                item.GetProperty("failure").GetProperty("category").GetString()
            );
        }
        Assert.Equal(
            new[] { "get_block_content", "get_block_content" },
            requests.Methods().Skip(start)
        );
        var exhausted = await harness.Client.CallToolAsync("plc_write", arguments);
        Assert.True(exhausted.IsError);
        Assert.Equal(start + 2, requests.Methods().Length);
    }

    [Fact]
    public async Task Vci_BlockGuardKeepsTheDescriptivePreviewWithoutIssuingAReference()
    {
        using var audit = new TempAuditDirectory();
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            McpAccessMode.ReadWrite,
            audit.Path,
            startupProjectPath: "vci-write-roundtrip"
        );
        var arguments = VciGuardedWriteMcpTests.Args(
            VciGuardedWriteMcpTests.Item(workspace: "Blocked")
        );
        arguments["dryRun"] = true;
        var preview = CanonicalToolDocument.Read(
            await harness.Client.CallToolAsync("vci_write", arguments)
        );
        Assert.Equal("preview", preview.GetProperty("phase").GetString());
        Assert.Contains(
            preview.GetProperty("guards").EnumerateArray(),
            guard => guard.GetProperty("severity").GetString() == "block"
        );
        Assert.False(preview.TryGetProperty("previewId", out _));
    }

    [Theory]
    [InlineData("vci-write-roundtrip", "engineering_rejected")]
    [InlineData("vci-timeout", "worker_timeout")]
    public async Task Vci_PartialBatchOrPossiblySentTimeoutRetiresReference(
        string scenario,
        string category
    )
    {
        using var audit = new TempAuditDirectory();
        Directory.CreateDirectory(audit.Path);
        using var requests = new FakeWorkerRequestLog(audit.Path);
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            McpAccessMode.ReadWrite,
            audit.Path,
            startupProjectPath: scenario,
            requestTimeout: TimeSpan.FromSeconds(2)
        );
        var previewArguments = VciGuardedWriteMcpTests.Args(
            VciGuardedWriteMcpTests.Item(id: "first", workspace: "Healthy"),
            VciGuardedWriteMcpTests.Item(id: "failed", workspace: "Rejected"),
            VciGuardedWriteMcpTests.Item(id: "skipped", workspace: "Other")
        );
        previewArguments["dryRun"] = true;
        var preview = CanonicalToolDocument.Read(
            await harness.Client.CallToolAsync("vci_write", previewArguments)
        );
        var applyArguments = new Dictionary<string, object?> { ["previewId"] = PreviewId(preview) };

        var start = requests.Methods().Length;
        var apply = CanonicalToolDocument.Read(
            await harness.Client.CallToolAsync("vci_write", applyArguments)
        );
        Assert.Equal("applied", apply.GetProperty("phase").GetString());
        var items = apply.GetProperty("batch").GetProperty("operations");
        Assert.Equal(
            new[] { "succeeded", "failed", "skipped" },
            items.EnumerateArray().Select(item => item.GetProperty("status").GetString())
        );
        Assert.Equal(category, items[1].GetProperty("failure").GetProperty("category").GetString());
        Assert.Equal(new[] { "vci_export", "vci_export" }, requests.Methods().Skip(start));
        if (category == "worker_timeout")
        {
            Assert.False(harness.WorkerClient.BindingSnapshot.IsVerified);
            Assert.Contains(
                "lastAttempted:",
                items[1].GetProperty("failure").GetProperty("message").GetString()
            );
        }
        else
        {
            Assert.True(harness.WorkerClient.BindingSnapshot.IsVerified);
            Assert.True(items[1].GetProperty("result").GetProperty("projectModified").GetBoolean());
        }

        var retry = await harness.Client.CallToolAsync("vci_write", applyArguments);
        Assert.True(retry.IsError);
        Assert.Equal(
            "validation_error",
            CanonicalToolDocument
                .Read(retry)
                .GetProperty("error")
                .GetProperty("category")
                .GetString()
        );
        Assert.Equal(start + 2, requests.Methods().Length);
    }

    private static Task AssertLibraryFormsAsync(
        (LibraryWriteItem Item, string Method)[] cases,
        McpAccessMode mode,
        int expectedPrompts
    ) =>
        AssertBatchFormsAsync(
            "library_write",
            "library-write-roundtrip",
            LibraryWriteContractVersion.Current,
            mode,
            cases.Select(row => row.Item.Operation).ToArray(),
            cases.Select(row => row.Method).ToArray(),
            (_, _) => BatchArguments(LibraryWriteMcpTests.ToWireRequests(cases)),
            expectedPrompts
        );

    private static async Task AssertBatchFormsAsync(
        string tool,
        string scenario,
        string version,
        McpAccessMode mode,
        string[] operations,
        string[] mutationMethods,
        Func<McpProtocolTestHarness, string, Task<Dictionary<string, object?>>> prepare,
        int expectedPrompts = 0
    )
    {
        var direct = await RunBatchFormAsync(applyByReference: false);
        var reference = await RunBatchFormAsync(applyByReference: true);
        Assert.Equal(direct, reference);

        async Task<string[]> RunBatchFormAsync(bool applyByReference)
        {
            using var audit = new TempAuditDirectory();
            Directory.CreateDirectory(audit.Path);
            using var requests = new FakeWorkerRequestLog(audit.Path);
            var prompts = new List<string>();
            await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
                mode,
                audit.Path,
                startupProjectPath: scenario,
                clientOptions: Confirmation(prompts)
            );
            var arguments = await prepare(harness, audit.Path);

            var applied = await PreviewAndApplyAsync(
                harness,
                tool,
                version,
                arguments,
                prompts,
                expectedPrompts,
                requests,
                audit.Path,
                applyByReference
            );
            var batch = applied
                .Document.GetProperty("batch")
                .GetProperty("operations")
                .EnumerateArray()
                .ToArray();
            Assert.Equal(
                operations,
                batch.Select(item => item.GetProperty("operation").GetString())
            );
            Assert.All(
                batch,
                item => Assert.Equal("succeeded", item.GetProperty("status").GetString())
            );
            Assert.Equal(
                mutationMethods,
                applied.Methods.Where(method =>
                    mutationMethods.Contains(method, StringComparer.Ordinal)
                )
            );
            return applied.Methods;
        }
    }

    private static async Task<string[]> RunLifecycleFormAsync(
        string tool,
        McpAccessMode mode,
        bool applyByReference,
        int expectedPrompts
    )
    {
        using var audit = new TempAuditDirectory();
        using var fixture = new LifecycleProtocolFixture();
        using var requests = new FakeWorkerRequestLog(fixture.Root);
        var source = tool is "open_project" or "create_project" ? null : fixture.SourcePath;
        using var uiOpen = new FakeWorkerUiOpenProject(source);
        var prompts = new List<string>();
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            mode,
            audit.Path,
            startupProjectPath: source,
            clientOptions: Confirmation(prompts)
        );

        var applied = await PreviewAndApplyAsync(
            harness,
            tool,
            "2.0",
            fixture.Arguments(tool),
            prompts,
            expectedPrompts,
            requests,
            audit.Path,
            applyByReference
        );
        Assert.Equal(
            "succeeded",
            applied.Document.GetProperty("result").GetProperty("status").GetString()
        );
        Assert.Equal(
            "succeeded",
            applied.Document.GetProperty("verification").GetProperty("status").GetString()
        );
        Assert.Single(applied.Methods, method => method == tool);
        return applied.Methods.Where(method => method != "hello").ToArray();
    }

    private static async Task<(JsonElement Document, string[] Methods)> PreviewAndApplyAsync(
        McpProtocolTestHarness harness,
        string tool,
        string version,
        Dictionary<string, object?> arguments,
        List<string> prompts,
        int expectedPrompts,
        FakeWorkerRequestLog requests,
        string auditDirectory,
        bool applyByReference
    )
    {
        var auditStart = NetworkGuardedWriteMcpTests.AuditLines(auditDirectory).Length;
        var previewArguments = new Dictionary<string, object?>(arguments) { ["dryRun"] = true };
        var preview = CanonicalToolDocument.Read(
            await harness.Client.CallToolAsync(tool, previewArguments)
        );
        Assert.Equal("preview", preview.GetProperty("phase").GetString());
        Assert.True(preview.GetProperty("success").GetBoolean(), preview.GetRawText());
        Assert.Equal(version, preview.GetProperty("contractVersion").GetString());
        Assert.Empty(prompts);
        var reference = PreviewId(preview);

        var start = requests.Methods().Length;
        var applyArguments = applyByReference
            ? new Dictionary<string, object?> { ["previewId"] = reference }
            : arguments;
        var reply = await harness.Client.CallToolAsync(tool, applyArguments);
        var document = CanonicalToolDocument.Read(reply);
        Assert.False(reply.IsError == true, document.GetRawText());
        Assert.True(document.GetProperty("success").GetBoolean(), document.GetRawText());
        Assert.Equal("applied", document.GetProperty("phase").GetString());
        Assert.Equal(version, document.GetProperty("contractVersion").GetString());
        Assert.Equal(expectedPrompts, prompts.Count);

        var records = NetworkGuardedWriteMcpTests
            .AuditLines(auditDirectory)
            .Skip(auditStart)
            .ToArray();
        Assert.Equal(2, records.Length);
        using var previewAudit = JsonDocument.Parse(records[0]);
        using var appliedAudit = JsonDocument.Parse(records[1]);
        Assert.Equal(
            previewAudit.RootElement.GetProperty("requestedOperations").GetRawText(),
            appliedAudit.RootElement.GetProperty("requestedOperations").GetRawText()
        );
        Assert.Equal(
            Assert.IsType<TextContentBlock>(Assert.Single(reply.Content)).Text,
            appliedAudit.RootElement.GetProperty("responseText").GetString()
        );

        return (document, requests.Methods().Skip(start).ToArray());
    }

    private static string PreviewId(JsonElement preview)
    {
        Assert.True(
            preview.TryGetProperty("previewId", out var reference)
                && reference.ValueKind == JsonValueKind.String,
            preview.GetRawText()
        );
        return reference.GetString()!;
    }

    private static McpClientOptions Confirmation(List<string> prompts) =>
        new()
        {
            Capabilities = new() { Elicitation = new() { Form = new() } },
            Handlers = new()
            {
                ElicitationHandler = (request, _) =>
                {
                    Assert.NotNull(request);
                    Assert.Contains("confirm", request.RequestedSchema!.Required!);
                    prompts.Add(request.Message);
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

    private static Dictionary<string, object?> PlcArguments(PlcOperationRequest request) =>
        new()
        {
            ["operations"] = new[] { JsonSerializer.SerializeToElement(request, RequestJson) },
        };

    private static Task<Dictionary<string, object?>> BatchArguments(object operations) =>
        Task.FromResult(new Dictionary<string, object?> { ["operations"] = operations });

    private static string[] OperationNames(IEnumerable<object> operations) =>
        operations
            .Select(operation =>
                JsonSerializer
                    .SerializeToElement(operation, RequestJson)
                    .GetProperty("operation")
                    .GetString()!
            )
            .ToArray();

    private static void AssertCatalog(IEnumerable<string> catalog, IEnumerable<string> actual) =>
        Assert.Equal(catalog.Order(StringComparer.Ordinal), actual.Order(StringComparer.Ordinal));
}
