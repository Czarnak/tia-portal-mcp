using TiaMcpServer.Contracts.Network;
using TiaMcpServer.Contracts.Safety;
using TiaMcpServer.Network;
using TiaMcpServer.Tests.TestSupport;
using Xunit;

namespace TiaMcpServer.Tests.Network;

[Collection(RealWorkerProcessCollection.Name)]
public sealed class NetworkGuardedWriteDomainTests
{
    [Fact]
    public async Task DryRun_ReportsBlocksWithoutMutation()
    {
        using var audit = new TempAuditDirectory();
        using var requests = new FakeWorkerRequestLog(audit.Path);
        using var fixture = await NetworkGuardedWriteFixture.CreateAsync(
            audit,
            "network-guarded-incomplete"
        );
        var response = await fixture.RunAsync(true, NetworkGuardedWriteFixture.Delete());
        Assert.Equal("preview", response.Phase);
        Assert.True(response.Success);
        Assert.Contains(
            response.Guards,
            g => g.Id == "network_state_unverifiable" && g.Severity == "block"
        );
        Assert.Null(response.Batch);
        var state = await NetworkWritePlanner.ReadCurrentStateAsync(fixture.Client);
        Assert.Single(state.State!.Subnets);
        Assert.DoesNotContain("delete_subnet", requests.Methods());
    }

    [Theory]
    [InlineData(McpAccessMode.ReadWrite)]
    [InlineData(McpAccessMode.Full)]
    public async Task ConnectedDelete_IsInformationalInPreviewAndAppliesWithoutInventory(
        McpAccessMode mode
    )
    {
        using var audit = new TempAuditDirectory();
        using var fixture = await NetworkGuardedWriteFixture.CreateAsync(
            audit,
            "network-guarded",
            mode
        );
        var preview = await fixture.RunAsync(true, NetworkGuardedWriteFixture.Delete());
        var guard = Assert.Single(preview.Guards);
        Assert.Equal("network_delete_connected_subnet", guard.Id);
        Assert.Equal("info", guard.Severity);
        Assert.Null(guard.Acknowledged);
        Assert.True(preview.Success);
        Assert.Equal(2, preview.Effects[0].Effect!.AffectedNodes.Count);
        var response = await fixture.RunAsync(false, NetworkGuardedWriteFixture.Delete());
        Assert.True(response.Success);
        Assert.Empty(response.Guards);
        Assert.Empty(response.Effects);
        Assert.Equal("trusted", Assert.Single(response.Verification!.Operations).Check);
    }

    [Theory]
    [InlineData(McpAccessMode.ReadWrite)]
    [InlineData(McpAccessMode.Full)]
    public async Task IncompleteConsequenceInventory_AffectsPreviewOnly(McpAccessMode mode)
    {
        using var audit = new TempAuditDirectory();
        using var fixture = await NetworkGuardedWriteFixture.CreateAsync(
            audit,
            "network-guarded-incomplete",
            mode
        );
        var operation = NetworkGuardedWriteFixture.Delete();
        var preview = await fixture.RunAsync(true, operation);
        Assert.Contains(
            preview.Guards,
            guard => guard.Id == "network_state_unverifiable" && guard.Severity == "block"
        );
        var response = await fixture.RunAsync(false, operation);
        Assert.Equal("applied", response.Phase);
        Assert.True(response.Success);
        Assert.Empty(response.Effects);
        Assert.Empty(response.Guards);
    }

    public static IEnumerable<object[]> RelationshipCases()
    {
        foreach (var mode in new[] { McpAccessMode.ReadWrite, McpAccessMode.Full })
        foreach (var dryRun in new[] { false, true })
        foreach (var kind in new[] { "subnet", "selector" })
            yield return new object[] { mode, dryRun, kind };
    }

    [Theory]
    [MemberData(nameof(RelationshipCases))]
    public async Task ProducerScopedDegradation_PreservesGuardAndIndependentDiscoveryRefusal(
        McpAccessMode mode,
        bool dryRun,
        string kind
    )
    {
        var scenario = "network-guarded-incomplete" + (kind == "subnet" ? "" : "-" + kind);
        using var audit = new TempAuditDirectory();
        using var requests = new FakeWorkerRequestLog(audit.Path);
        using var fixture = await NetworkGuardedWriteFixture.CreateAsync(audit, scenario, mode);
        var operation = NetworkGuardedWriteFixture.Delete();
        var response = await fixture.RunAsync(dryRun, operation);
        var missingIdentity = kind == "selector";
        Assert.Equal(
            dryRun
                ? missingIdentity
                    ? "error"
                    : "preview"
                : "applied",
            response.Phase
        );
        if (dryRun)
        {
            Assert.Null(response.Batch);
            if (missingIdentity)
                Assert.Equal("target_not_found", response.Error!.Category);
            else
            {
                Assert.Contains(
                    response.Guards,
                    guard => guard.Id == "network_state_unverifiable" && guard.Severity == "block"
                );
                Assert.False(response.Effects[0].Effect!.ConnectionsComplete);
            }
        }
        else
        {
            Assert.Empty(response.Effects);
            Assert.Null(response.Error);
            Assert.Equal(!missingIdentity, response.Success);
            if (missingIdentity)
                Assert.NotNull(Assert.Single(response.Batch!.Operations).Failure);
        }
        Assert.DoesNotContain("configure_network_device", requests.Methods());
        Assert.Equal(!dryRun, requests.Methods().Contains("delete_subnet"));
        using var record = System.Text.Json.JsonDocument.Parse(
            Assert.Single(NetworkGuardedWriteMcpTests.AuditLines(audit.Path))
        );
        Assert.Equal(
            !dryRun && mode == McpAccessMode.Full ? "policy" : "none",
            record.RootElement.GetProperty("confirmation").GetProperty("by").GetString()
        );
        Assert.All(
            record.RootElement.GetProperty("guards").EnumerateArray(),
            guard =>
                Assert.Equal(
                    System.Text.Json.JsonValueKind.Null,
                    guard.GetProperty("satisfiedBy").ValueKind
                )
        );
        var read = await NetworkWritePlanner.ReadCurrentStateAsync(fixture.Client);
        if (dryRun || missingIdentity)
            Assert.NotEmpty(Assert.Single(read.State!.Subnets).ConnectionEvidence!.Messages);
        else
            Assert.Empty(read.State!.Subnets);
        Assert.Empty(read.State.Messages);
    }

    [Theory]
    [InlineData("network-guarded-incomplete-node", false)]
    [InlineData("network-guarded-incomplete-root", true)]
    public async Task IncompleteOptionalEvidence_DoesNotBlockUnrelatedWrites(
        string scenario,
        bool delete
    )
    {
        using var audit = new TempAuditDirectory();
        using var requests = new FakeWorkerRequestLog(audit.Path);
        using var fixture = await NetworkGuardedWriteFixture.CreateAsync(audit, scenario);
        var operation = delete
            ? NetworkGuardedWriteFixture.Delete()
            : NetworkGuardedWriteFixture.Configure("connect", connect: true);
        var response = await fixture.RunAsync(false, operation);
        Assert.DoesNotContain(response.Guards, guard => guard.Id == "network_state_unverifiable");
        Assert.Equal("applied", response.Phase);
        Assert.True(response.Success);
        Assert.Contains(operation.Operation, requests.Methods());
    }

    [Fact]
    public async Task Readonly_DeniesBeforeGate()
    {
        using var audit = new TempAuditDirectory();
        using var requests = new FakeWorkerRequestLog(audit.Path);
        using var fixture = await NetworkGuardedWriteFixture.CreateAsync(
            audit,
            "network-guarded",
            McpAccessMode.ReadOnly
        );
        var before = requests.Methods().Length;
        fixture.Binding.Clear(null, out _);
        var response = await fixture.RunAsync(false, NetworkGuardedWriteFixture.Delete());
        Assert.Equal("access_denied", response.Error!.Category);
        Assert.Equal(before, requests.Methods().Length);
    }

    [Fact]
    public async Task BindingChange_PreventsDispatch()
    {
        using var audit = new TempAuditDirectory();
        using var fixture = await NetworkGuardedWriteFixture.CreateAsync(audit, "network-guarded");
        fixture.Binding.Clear(null, out _);
        var response = await fixture.RunAsync(false, NetworkGuardedWriteFixture.Delete());
        Assert.Equal("binding_conflict", response.Error!.Category);
        Assert.Null(response.Batch);
    }

    [Fact]
    public async Task DomainValidation_RejectsMixedProjectsAndOversizedCallsBeforeWorker()
    {
        using var audit = new TempAuditDirectory();
        using var requests = new FakeWorkerRequestLog(audit.Path);
        using var fixture = await NetworkGuardedWriteFixture.CreateAsync(audit, "network-guarded");
        var before = requests.Methods().Length;
        Assert.Equal(
            "validation_error",
            (
                await fixture.RunAsync(
                    false,
                    Enumerable
                        .Range(0, 51)
                        .Select(i => NetworkGuardedWriteFixture.Delete(i.ToString()))
                        .ToArray()
                )
            )
                .Error!
                .Category
        );
        Assert.Equal(before, requests.Methods().Length);
    }

    [Theory]
    [InlineData("device")]
    [InlineData("node")]
    [InlineData("subnet")]
    [InlineData("diagnostic")]
    public void PartialDiscoveryCannotEstablishUniqueness(string degraded)
    {
        var state = new HardwareConfigInfo
        {
            RootDeviceCount = 1,
            Devices = new() { new() { Name = "known" } },
            Subnets = new() { new() { SubnetId = "known" } },
        };
        if (degraded == "device")
            state.Devices.Add(new());
        if (degraded == "subnet")
            state.Subnets.Add(new());
        if (degraded == "node")
            state
                .Devices[0]
                .Items.Add(
                    new() { NetworkInterfaces = new() { new() { Nodes = new() { new() } } } }
                );
        if (degraded == "diagnostic")
            state.Messages.Add("Some device groups could not be enumerated.");
        Assert.False(NetworkWritePlanner.DiscoveryComplete(state));
    }
}
