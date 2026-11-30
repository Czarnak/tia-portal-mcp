using TiaMcpServer.Contracts.Hmi;
using TiaMcpServer.Contracts.Project;
using TiaMcpServer.Contracts.Safety;
using TiaMcpServer.Hmi;
using TiaMcpServer.Json;
using TiaMcpServer.Worker;
using TiaMcpServer.Safety;
using Xunit;

namespace TiaMcpServer.Tests.Hmi;

public class HmiGuardedWriteDomainTests
{
    [Fact]
    public void FailedCreatePreservesTypedPartialOutcomeAlongsideFailure()
    {
        var outcome = new HmiWriteOutcomeInfo { ObjectName = "T", AppliedProperties = ["Name", "Connection"], FailedProperty = "PlcTag", Cleanup = "failed", CleanupMessage = "identity changed" };
        var item = HmiWritePayloadContract.Project(Item(), new WorkerCallResult(false, "", "setter rejected", "worker_operation_failed", []) { HmiWriteOutcome = outcome });
        Assert.Equal("failed", item.Status);
        Assert.Equal("setter rejected", item.Failure!.Message);
        Assert.Equal(CanonicalJson.Serialize(outcome), item.Result!.Value.GetRawText());
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"objectName\":\"secret\",\"appliedProperties\":null,\"failedProperty\":null,\"cleanup\":null,\"cleanupMessage\":null}")]
    [InlineData("null")]
    public void MalformedSuccessIsProtocolErrorWithoutPayloadEcho(string payload)
    {
        var item = HmiWritePayloadContract.Project(Item(), new WorkerCallResult(true, payload, null, null, []));
        Assert.Equal("protocol_error", item.Failure!.Category);
        Assert.Null(item.Result);
        Assert.DoesNotContain("secret", CanonicalJson.Serialize(item));
    }

    [Fact]
    public void SuccessUsesStrictTypedOutcome()
    {
        var outcome = new HmiWriteOutcomeInfo { ObjectName = "T", AppliedProperties = ["Name"] };
        var item = HmiWritePayloadContract.Project(Item(), new WorkerCallResult(true, CanonicalJson.Serialize(outcome), null, null, []));
        Assert.Equal("succeeded", item.Status);
        Assert.Equal("T", item.Result!.Value.GetProperty("objectName").GetString());
    }

    [Theory]
    [InlineData("nullName")]
    [InlineData("emptyName")]
    [InlineData("nullProperties")]
    [InlineData("nullProperty")]
    public void MalformedFailureIsProtocolErrorWithoutOutcomeEcho(string malformed)
    {
        var outcome = new HmiWriteOutcomeInfo
        {
            ObjectName = malformed == "nullName" ? null! : malformed == "emptyName" ? "" : "secret",
            AppliedProperties = malformed == "nullProperties" ? null! : malformed == "nullProperty" ? [null!] : ["Name"],
            CleanupMessage = "secret"
        };
        var item = HmiWritePayloadContract.Project(Item(), new WorkerCallResult(false, "", "secret", "worker_operation_failed", []) { HmiWriteOutcome = outcome });
        Assert.Equal("protocol_error", item.Failure!.Category);
        Assert.Null(item.Result);
        Assert.DoesNotContain("secret", CanonicalJson.Serialize(item));
    }

    [Fact]
    public void FailureWithoutOptionalOutcomeRemainsSupported()
    {
        var item = HmiWritePayloadContract.Project(Item(), new WorkerCallResult(false, "", "setter rejected", "worker_operation_failed", []));
        Assert.Equal("worker_operation_failed", item.Failure!.Category);
        Assert.Null(item.Result);
    }

    [Fact]
    public void ReadOnlyDomainDeniesBeforeAnyWorkerIsStarted()
    {
        using var client = new OpennessWorkerClient(new ProjectSessionBinding(null), logger: null,
            accessPolicy: new OperationAccessPolicy(McpAccessMode.ReadOnly));
        var domain = new HmiWriteDomain(client);
        Assert.False(domain.ConfirmsEveryCall);
        Assert.Equal("access_denied", domain.Validate([Item()], McpAccessMode.ReadOnly).Error!.Category);
        Assert.False(domain.VerificationSucceeded(null));
    }

    [Fact]
    public async Task ReplanAsync_Throws()
    {
        using var client = new OpennessWorkerClient(new ProjectSessionBinding(null));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => new HmiWriteDomain(client).ReplanAsync(Item()));
        Assert.Equal("hmi_write plans declare no dependencies; ReplanAsync must never be called.", error.Message);
    }

    [Fact]
    public void ActualWritesOptOutOfPlanning()
    {
        using var client = new OpennessWorkerClient(new ProjectSessionBinding(null));
        Assert.False(new HmiWriteDomain(client).PlansBeforeApply([Item()]));
    }

    internal static HmiWriteOperationRequest Item(string id = "a") => new() { OperationId = id, Operation = "create_tag_table", TableName = "T" };
}
