using System.Reflection;
using System.Text.Json;
using TiaMcpServer.Contracts.Block;
using TiaMcpServer.Contracts.Plc;
using TiaMcpServer.Contracts.Project;
using TiaMcpServer.Contracts.Safety;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.Plc;
using TiaMcpServer.Safety;
using TiaMcpServer.Tests.TestSupport;
using TiaMcpServer.Tests.Worker;
using TiaMcpServer.Worker;
using Xunit;

namespace TiaMcpServer.Tests.Plc;

/// <summary>
/// Every field a write operation declares must reach the worker, asserted by VALUE so renaming either
/// side of the catalog-to-worker boundary cannot make it pass vacuously.
/// </summary>
[Collection(RealWorkerProcessCollection.Name)]
public sealed class PlcWriteInvokerTests
{
    private const string XmlHash =
        "xml:sha256:3333333333333333333333333333333333333333333333333333333333333333";
    private const string Hash =
        "source:sha256:2222222222222222222222222222222222222222222222222222222222222222";

    private static readonly Dictionary<string, object> ValidatedFieldValues = new(
        StringComparer.Ordinal
    )
    {
        ["blockType"] = "FB",
        ["language"] = "SCL",
        ["obEventClass"] = "CyclicInterrupt",
        ["dataType"] = "Bool",
        ["comment"] = new PlcComment[] { new("pl-PL", "__sentinel_comment__"), new("en-US", "") },
    };

    private static object SentinelFor(PropertyInfo property, string fieldName, string operation)
    {
        if (fieldName == "format")
        {
            // Defaults are xml for blocks and source for types; use the opposite valid value.
            return operation == "update_block_logic"
                ? SourceFormatNames.Source
                : SourceFormatNames.Xml;
        }

        if (fieldName == "expectedContentHash")
        {
            // The hash text must not contain another sentinel: block updates use format=source here.
            return operation == "update_block_logic" ? XmlHash : Hash;
        }

        if (ValidatedFieldValues.TryGetValue(fieldName, out var known))
        {
            return known;
        }

        var type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
        return type == typeof(bool) ? true : $"__sentinel_{fieldName}__";
    }

    private static PropertyInfo PropertyFor(string fieldName) =>
        typeof(PlcOperationRequest).GetProperty(
            char.ToUpperInvariant(fieldName[0]) + fieldName.Substring(1)
        )
        ?? throw new InvalidOperationException(
            $"No PlcOperationRequest property for '{fieldName}'."
        );

    private static (PlcOperationRequest Request, List<object> Expected) Build(string operation)
    {
        Assert.True(
            PlcOperationCatalog.TryGetWriteFields(operation, out var required, out var optional)
        );
        var request = new PlcOperationRequest { OperationId = "item-1", Operation = operation };
        var expected = new List<object>();
        foreach (var field in required.Concat(optional))
        {
            var property = PropertyFor(field);
            var value = SentinelFor(property, field, operation);
            property.SetValue(request, value);
            expected.Add(value);
        }

        return (request, expected);
    }

    private static string Render(object value) =>
        value switch
        {
            bool b => b ? "true" : "false",
            PlcComment[] comments => JsonSerializer.Serialize(comments, JsonSerializerOptions.Web),
            _ => JsonSerializer.Serialize(value).Trim('"'),
        };

    private static int Count(string value, string needle)
    {
        var count = 0;
        for (
            var i = value.IndexOf(needle, StringComparison.Ordinal);
            i >= 0;
            i = value.IndexOf(needle, i + needle.Length, StringComparison.Ordinal)
        )
        {
            count++;
        }

        return count;
    }

    public static TheoryData<string> AllWriteOperations()
    {
        var data = new TheoryData<string>();
        // Patches resolve to update_block_logic in the domain; no patch worker method exists.
        foreach (
            var name in PlcOperationCatalog.WriteOperationNames.Where(name =>
                name != "patch_block_logic"
            )
        )
        {
            data.Add(name);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(AllWriteOperations))]
    public async Task WriteSendsTheBoundPath(string operation)
    {
        var (request, _) = Build(operation);
        var binding = new ProjectSessionBinding(null);
        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);
        await FakeWorkerBinding.BindVerifiedAsync(client, binding, "echo");

        // Isolate request forwarding; domain execution-evidence admission is covered by PlcDirectApplyTests.
        var result = await PlcWorkerInvoker.InvokeWriteAsync(client, request);

        Assert.True(result.Success, result.Error);
        if (operation == "update_block_logic")
        {
            // The echo fixture supplies a real-shaped import outcome, still validated by the client.
            Assert.NotNull(result.BlockImportOutcome);
            Assert.Equal("success", result.BlockImportOutcome.ImportResultState);
            Assert.True(result.BlockImportOutcome.TargetMutationCommitted);
        }
        using var echoed = JsonDocument.Parse(result.Payload);
        Assert.Equal(
            Path.GetFullPath("echo"),
            echoed.RootElement.GetProperty("projectPath").GetString()
        );
    }

    [Theory]
    [MemberData(nameof(AllWriteOperations))]
    public async Task ForwardsEveryFieldToItsWorkerMethod(string operation)
    {
        var (request, expected) = Build(operation);
        var binding = new ProjectSessionBinding(null);
        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);
        await FakeWorkerBinding.BindVerifiedAsync(client, binding, "echo");

        var result = await PlcWorkerInvoker.InvokeWriteAsync(client, request);
        Assert.True(result.Success, result.Error);
        var baseline = await PlcWorkerInvoker.InvokeWriteAsync(
            client,
            new PlcOperationRequest { OperationId = "baseline", Operation = operation }
        );
        Assert.True(baseline.Success, baseline.Error);

        foreach (var group in expected.Select(Render).GroupBy(v => v, StringComparer.Ordinal))
        {
            var actual = Count(result.Payload, group.Key) - Count(baseline.Payload, group.Key);
            Assert.True(
                actual == group.Count(),
                $"'{operation}' expected {group.Count()} occurrences of '{group.Key}' but saw {actual}. Echo: {result.Payload}"
            );
        }
    }

    [Theory]
    [InlineData("update_block_logic")]
    [InlineData("update_type_content")]
    public async Task ForwardsExpectedContentHash(string operation)
    {
        var (request, _) = Build(operation);
        request.Format = operation == "update_block_logic" ? "source" : null;
        var binding = new ProjectSessionBinding(null);
        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);
        await FakeWorkerBinding.BindVerifiedAsync(client, binding, "echo");

        var result = await PlcWorkerInvoker.InvokeWriteAsync(client, request);

        Assert.True(result.Success, result.Error);
        using var echoed = JsonDocument.Parse(result.Payload);
        Assert.Equal(
            request.ExpectedContentHash,
            echoed.RootElement.GetProperty("expectedContentHash").GetString()
        );
        Assert.Equal("__sentinel_content__", echoed.RootElement.GetProperty("content").GetString());
    }

    [Theory]
    [InlineData("create_type")]
    [InlineData("delete_type")]
    [InlineData("create_type_group")]
    [InlineData("delete_type_group")]
    public async Task DispatchesTypeMutationToMatchingWorkerMethod(string operation)
    {
        const string typePath = "PLC/Types/UDT";
        var binding = new ProjectSessionBinding(null);
        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);
        await FakeWorkerBinding.BindVerifiedAsync(client, binding, "echo");

        var result = await PlcWorkerInvoker.InvokeWriteAsync(
            client,
            new()
            {
                OperationId = "type",
                Operation = operation,
                TypePath = typePath,
                Content = operation == "create_type" ? "TYPE UDT" : null,
            }
        );

        Assert.True(result.Success, result.Error);
        using var echoed = JsonDocument.Parse(result.Payload);
        Assert.Equal(operation, echoed.RootElement.GetProperty("method").GetString());
        Assert.Equal(typePath, echoed.RootElement.GetProperty("typePath").GetString());
        if (operation == "create_type")
        {
            Assert.Equal("source", echoed.RootElement.GetProperty("format").GetString());
            Assert.NotNull(result.BlockImportOutcome);
        }
    }

    [Fact]
    public async Task InvalidFormatIsValidationErrorWithNotSentOutcome()
    {
        using var client = FakeWorkerClients.Create(
            McpAccessMode.Full,
            workerPath: Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".exe")
        );

        var result = await PlcWorkerInvoker.InvokeWriteAsync(
            client,
            new PlcOperationRequest
            {
                OperationId = "invalid-format",
                Operation = "update_block_logic",
                BlockPath = "PLC/Blocks/Main",
                Content = "secret submitted content",
                ExpectedContentHash = Hash,
                Format = "not-a-format",
            }
        );

        Assert.False(result.Success);
        Assert.Equal(WorkerFailureCategories.ValidationError, result.FailureCategory);
        Assert.Equal(WorkerDispatchState.NotSent, result.DispatchState);
        var outcome = result.BlockImportOutcome;
        Assert.NotNull(outcome);
        Assert.Equal("not_started", outcome.ImportStage);
        Assert.False(outcome.TargetMutationCommitted);
        Assert.Equal("unknown", outcome.TemporarySourceState);
    }

    [Fact]
    public async Task InvalidTypeFormatIsValidationErrorWithNotSentOutcome()
    {
        using var client = FakeWorkerClients.Create(
            McpAccessMode.Full,
            workerPath: Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".exe")
        );

        var result = await PlcWorkerInvoker.InvokeWriteAsync(
            client,
            new PlcOperationRequest
            {
                OperationId = "invalid-format",
                Operation = "update_type_content",
                TypePath = "PLC/Types/T",
                Content = "x",
                ExpectedContentHash = Hash,
                Format = "nope",
            }
        );

        Assert.Equal(WorkerFailureCategories.ValidationError, result.FailureCategory);
        Assert.Equal(WorkerDispatchState.NotSent, result.DispatchState);
        var outcome = result.BlockImportOutcome;
        Assert.NotNull(outcome);
        Assert.Equal("not_started", outcome.ImportStage);
        Assert.False(outcome.TargetMutationCommitted);
    }

    [Fact]
    public async Task UnsupportedOperationIsValidationError()
    {
        using var client = FakeWorkerClients.Create(
            McpAccessMode.Full,
            workerPath: Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".exe")
        );

        var result = await PlcWorkerInvoker.InvokeWriteAsync(
            client,
            new PlcOperationRequest
            {
                OperationId = "x",
                Operation = "get_block_content",
                BlockPath = "a/b",
            }
        );

        Assert.Equal(WorkerFailureCategories.ValidationError, result.FailureCategory);
    }
}
