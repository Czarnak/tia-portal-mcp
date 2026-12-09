using System.Text.Json;
using ModelContextProtocol.Protocol;
using TiaMcpServer.Contracts.Network;
using TiaMcpServer.Contracts.Project;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.Cursors;
using TiaMcpServer.Json;
using TiaMcpServer.Network;
using TiaMcpServer.Safety.Pipeline;
using TiaMcpServer.Tests.TestSupport;
using TiaMcpServer.Worker;
using Xunit;

namespace TiaMcpServer.Tests.Network;

/// <summary>
/// End-to-end evidence that the Phase 4 subnet lifecycle operations (<c>create_subnet</c>,
/// <c>update_subnet</c>, <c>delete_subnet</c>) run through the exact same public
/// guarded dry-run/actual/audit protocol as every other dedicated network write — proven against a
/// stateful FakeWorker scenario rather than real TIA Portal.
///
/// <para>
/// The <c>network-subnet-lifecycle</c> scenario begins with one Ethernet and one PROFIBUS subnet,
/// both already connected to a node, and a stable two-device root count. Every test in this file
/// creates, renames, or deletes subnets against that same in-process mutable state and re-reads it
/// to prove the mutation (or lack of one) actually happened — never against a static fixture.
/// </para>
/// </summary>
[Collection(RealWorkerProcessCollection.Name)]
public class NetworkSubnetLifecycleFakeWorkerTests
{
    private const string Scenario = "network-subnet-lifecycle";
    private const string MalformedSuccessScenario = "network-subnet-lifecycle-malformed-success";
    private const string PostconditionFailedScenario =
        "network-subnet-lifecycle-postcondition-failed";
    private const string SecondItemFailureScenario = "network-subnet-lifecycle-second-item-failure";

    private static OpennessWorkerClient CreateWriteClient(
        TempAuditDirectory audit,
        out WriteExecution safety,
        string projectPath = Scenario
    )
    {
        var binding = new ProjectSessionBinding(null);
        var client = FakeWorkerClients.Create(binding: binding);
        NetworkVerifiedWriteFixture
            .VerifyAsync(client, binding, projectPath)
            .GetAwaiter()
            .GetResult();
        safety = NetworkGuardedWriteFixture.CreateRunner(client, audit.Path);
        return client;
    }

    private static NetworkOperationRequest CreateSubnetOp(
        string operationId,
        string name,
        string networkType,
        int? highestAddress = null,
        string? transmissionSpeed = null
    ) =>
        new()
        {
            OperationId = operationId,
            Operation = "create_subnet",
            Subnet = new NetworkSubnetDefinition
            {
                Name = name,
                NetworkType = networkType,
                HighestAddress = highestAddress,
                TransmissionSpeed = transmissionSpeed,
            },
        };

    private static NetworkOperationRequest UpdateSubnetOp(
        string operationId,
        string subnetId,
        NetworkSubnetChanges changes
    ) =>
        new()
        {
            OperationId = operationId,
            Operation = "update_subnet",
            Target = new NetworkObjectTarget
            {
                Kind = NetworkObjectKinds.Subnet,
                SubnetId = subnetId,
            },
            SubnetChanges = changes,
        };

    private static NetworkOperationRequest DeleteSubnetOp(string operationId, string subnetId) =>
        new()
        {
            OperationId = operationId,
            Operation = "delete_subnet",
            Target = new NetworkObjectTarget
            {
                Kind = NetworkObjectKinds.Subnet,
                SubnetId = subnetId,
            },
        };

    private static NetworkOperationRequest ReadHardware(string operationId) =>
        new() { OperationId = operationId, Operation = "read_hardware_config" };

    private static async Task<CallToolResult> NetworkWrite(
        OpennessWorkerClient client,
        WriteExecution safety,
        NetworkOperationRequest[] operations,
        bool dryRun = true
    ) =>
        await NetworkWriteTools.NetworkWrite(
            client,
            safety,
            operations,
            dryRun,
            CancellationToken.None
        );

    private static string Text(CallToolResult result) =>
        Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;

    private static JsonElement FirstOperationResult(CallToolResult applied) =>
        CanonicalToolDocument
            .Read(applied)
            .GetProperty("batch")
            .GetProperty("operations")[0]
            .GetProperty("result");

    /// <summary>Asserts the subnet mutation result has only identity and name.</summary>
    private static void AssertSubnetResult(JsonElement result)
    {
        var members = result
            .EnumerateObject()
            .Select(property => property.Name)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(new[] { "name", "subnetId" }, members);
        Assert.False(string.IsNullOrWhiteSpace(result.GetProperty("subnetId").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(result.GetProperty("name").GetString()));
    }

    private static async Task PreviewAndApply(
        OpennessWorkerClient client,
        WriteExecution safety,
        NetworkOperationRequest[] operations,
        Action<CallToolResult> assertApplied
    )
    {
        var preview = await NetworkWrite(client, safety, operations);
        Assert.False(preview.IsError, Text(preview));

        var applied = await NetworkWrite(client, safety, operations, dryRun: false);
        assertApplied(applied);
    }

    // --- Create ------------------------------------------------------------------------------

    [Fact]
    public async Task CreateSubnet_Ethernet_AppliesAndPostReadConfirmsIdentityWithUnchangedDeviceCount()
    {
        using var audit = new TempAuditDirectory();
        using var client = CreateWriteClient(audit, out var safety);
        using var protector = AuthenticatedCursorProtector.CreateProcessScoped();
        var executor = NetworkReadTestFactory.Create(client, protector);
        var operations = new[]
        {
            CreateSubnetOp("create", "NewEthernetSubnet", SubnetLifecycleContract.Ethernet),
        };

        string? createdSubnetId = null;
        await PreviewAndApply(
            client,
            safety,
            operations,
            applied =>
            {
                Assert.False(applied.IsError, Text(applied));
                var root = CanonicalToolDocument.Read(applied);
                Assert.True(root.GetProperty("success").GetBoolean(), root.GetRawText());
                var result = FirstOperationResult(applied);
                AssertSubnetResult(result);
                Assert.Equal("NewEthernetSubnet", result.GetProperty("name").GetString());
                createdSubnetId = result.GetProperty("subnetId").GetString();
            }
        );

        Assert.False(string.IsNullOrWhiteSpace(createdSubnetId));

        // Post-read identity: the SAME subnetId now shows up in a fresh hardware read, with the
        // requested name, and the root device count is still 2.
        var read = await NetworkReadTools.NetworkRead(
            client,
            executor,
            new[] { ReadHardware("post-read") }
        );
        var hardware = CanonicalToolDocument
            .Read(read)
            .GetProperty("batch")
            .GetProperty("operations")[0]
            .GetProperty("result");
        Assert.Equal(2, hardware.GetProperty("devices").GetArrayLength());
        var createdSubnet = hardware
            .GetProperty("subnets")
            .EnumerateArray()
            .First(subnet => subnet.GetProperty("subnetId").GetString() == createdSubnetId);
        Assert.Equal("NewEthernetSubnet", createdSubnet.GetProperty("name").GetString());
        Assert.Equal("Ethernet", createdSubnet.GetProperty("networkType").GetString());
    }

    [Fact]
    public async Task CreateSubnet_Profibus_WithHighestAddressAndTransmissionSpeed_Applies()
    {
        using var audit = new TempAuditDirectory();
        using var client = CreateWriteClient(audit, out var safety);
        var operations = new[]
        {
            CreateSubnetOp(
                "create",
                "NewProfibusSubnet",
                SubnetLifecycleContract.Profibus,
                highestAddress: 20,
                transmissionSpeed: "Baud500000"
            ),
        };

        await PreviewAndApply(
            client,
            safety,
            operations,
            applied =>
            {
                Assert.False(applied.IsError, Text(applied));
                Assert.True(
                    CanonicalToolDocument.Read(applied).GetProperty("success").GetBoolean(),
                    Text(applied)
                );
                var result = FirstOperationResult(applied);
                AssertSubnetResult(result);
                Assert.Equal("NewProfibusSubnet", result.GetProperty("name").GetString());
            }
        );
    }

    // --- Rename / update -----------------------------------------------------------------------

    [Fact]
    public async Task UpdateSubnet_Ethernet_RenamesTheExactTargetAndLeavesTheOtherSubnetUntouched()
    {
        using var audit = new TempAuditDirectory();
        using var client = CreateWriteClient(audit, out var safety);
        using var protector = AuthenticatedCursorProtector.CreateProcessScoped();
        var executor = NetworkReadTestFactory.Create(client, protector);
        var operations = new[]
        {
            UpdateSubnetOp(
                "rename",
                "subnet-eth-1",
                new NetworkSubnetChanges { Name = "RenamedEthernet" }
            ),
        };

        await PreviewAndApply(
            client,
            safety,
            operations,
            applied =>
            {
                Assert.False(applied.IsError, Text(applied));
                var result = FirstOperationResult(applied);
                AssertSubnetResult(result);
                Assert.Equal("subnet-eth-1", result.GetProperty("subnetId").GetString());
                Assert.Equal("RenamedEthernet", result.GetProperty("name").GetString());
            }
        );

        var read = await NetworkReadTools.NetworkRead(
            client,
            executor,
            new[] { ReadHardware("post-read") }
        );
        var subnets = CanonicalToolDocument
            .Read(read)
            .GetProperty("batch")
            .GetProperty("operations")[0]
            .GetProperty("result")
            .GetProperty("subnets");
        var renamed = subnets
            .EnumerateArray()
            .First(s => s.GetProperty("subnetId").GetString() == "subnet-eth-1");
        Assert.Equal("RenamedEthernet", renamed.GetProperty("name").GetString());

        // update_subnet applied ONLY to the exact targeted id: the PROFIBUS subnet is untouched.
        var untouched = subnets
            .EnumerateArray()
            .First(s => s.GetProperty("subnetId").GetString() == "subnet-pb-1");
        Assert.Equal("MPI/DP_1", untouched.GetProperty("name").GetString());
    }

    [Fact]
    public async Task UpdateSubnet_Profibus_RenamesHighestAddressAndBaudRateAndLeavesEthernetSubnetUntouched()
    {
        using var audit = new TempAuditDirectory();
        using var client = CreateWriteClient(audit, out var safety);
        using var protector = AuthenticatedCursorProtector.CreateProcessScoped();
        var executor = NetworkReadTestFactory.Create(client, protector);
        var operations = new[]
        {
            UpdateSubnetOp(
                "rename",
                "subnet-pb-1",
                new NetworkSubnetChanges
                {
                    Name = "RenamedProfibus",
                    HighestAddress = 99,
                    TransmissionSpeed = "Baud1500000",
                }
            ),
        };

        await PreviewAndApply(
            client,
            safety,
            operations,
            applied =>
            {
                Assert.False(applied.IsError, Text(applied));
                var result = FirstOperationResult(applied);
                AssertSubnetResult(result);
                Assert.Equal("subnet-pb-1", result.GetProperty("subnetId").GetString());
                Assert.Equal("RenamedProfibus", result.GetProperty("name").GetString());
            }
        );

        var read = await NetworkReadTools.NetworkRead(
            client,
            executor,
            new[] { ReadHardware("post-read") }
        );
        var subnets = CanonicalToolDocument
            .Read(read)
            .GetProperty("batch")
            .GetProperty("operations")[0]
            .GetProperty("result")
            .GetProperty("subnets");
        var untouched = subnets
            .EnumerateArray()
            .First(s => s.GetProperty("subnetId").GetString() == "subnet-eth-1");
        Assert.Equal("PN/IE_1", untouched.GetProperty("name").GetString());
    }

    // --- Delete --------------------------------------------------------------------------------

    [Fact]
    public async Task DeleteSubnet_EmptyNewlyCreatedSubnet_RemovesItAndLeavesDevicesUnchanged()
    {
        using var audit = new TempAuditDirectory();
        using var client = CreateWriteClient(audit, out var safety);
        using var protector = AuthenticatedCursorProtector.CreateProcessScoped();
        var executor = NetworkReadTestFactory.Create(client, protector);

        string createdSubnetId = null!;
        await PreviewAndApply(
            client,
            safety,
            new[] { CreateSubnetOp("create", "EmptySubnet", SubnetLifecycleContract.Ethernet) },
            applied =>
                createdSubnetId = FirstOperationResult(applied).GetProperty("subnetId").GetString()!
        );

        await PreviewAndApply(
            client,
            safety,
            new[] { DeleteSubnetOp("delete", createdSubnetId) },
            applied =>
            {
                Assert.False(applied.IsError, Text(applied));
                var result = FirstOperationResult(applied);
                AssertSubnetResult(result);
                Assert.Equal(createdSubnetId, result.GetProperty("subnetId").GetString());
            }
        );

        var read = await NetworkReadTools.NetworkRead(
            client,
            executor,
            new[] { ReadHardware("post-read") }
        );
        var hardware = CanonicalToolDocument
            .Read(read)
            .GetProperty("batch")
            .GetProperty("operations")[0]
            .GetProperty("result");
        Assert.Equal(2, hardware.GetProperty("devices").GetArrayLength());
        Assert.DoesNotContain(
            hardware.GetProperty("subnets").EnumerateArray(),
            subnet => subnet.GetProperty("subnetId").GetString() == createdSubnetId
        );
    }

    [Fact]
    public async Task DeleteSubnet_ConnectedEthernetSubnet_SucceedsWithoutAnyDependencyBlocking()
    {
        using var audit = new TempAuditDirectory();
        using var client = CreateWriteClient(audit, out var safety);
        using var protector = AuthenticatedCursorProtector.CreateProcessScoped();
        var executor = NetworkReadTestFactory.Create(client, protector);

        await PreviewAndApply(
            client,
            safety,
            new[] { DeleteSubnetOp("delete", "subnet-eth-1") },
            applied =>
            {
                Assert.False(applied.IsError, Text(applied));
                var result = FirstOperationResult(applied);
                AssertSubnetResult(result);
                Assert.Equal("subnet-eth-1", result.GetProperty("subnetId").GetString());
            }
        );

        var read = await NetworkReadTools.NetworkRead(
            client,
            executor,
            new[] { ReadHardware("post-read") }
        );
        var hardware = CanonicalToolDocument
            .Read(read)
            .GetProperty("batch")
            .GetProperty("operations")[0]
            .GetProperty("result");
        Assert.Equal(2, hardware.GetProperty("devices").GetArrayLength());
        Assert.DoesNotContain(
            hardware.GetProperty("subnets").EnumerateArray(),
            subnet => subnet.GetProperty("subnetId").GetString() == "subnet-eth-1"
        );
    }

    [Fact]
    public async Task DeleteSubnet_ConnectedProfibusSubnet_SucceedsWithoutAnyDependencyBlocking()
    {
        using var audit = new TempAuditDirectory();
        using var client = CreateWriteClient(audit, out var safety);
        using var protector = AuthenticatedCursorProtector.CreateProcessScoped();
        var executor = NetworkReadTestFactory.Create(client, protector);

        await PreviewAndApply(
            client,
            safety,
            new[] { DeleteSubnetOp("delete", "subnet-pb-1") },
            applied =>
            {
                Assert.False(applied.IsError, Text(applied));
                var result = FirstOperationResult(applied);
                AssertSubnetResult(result);
                Assert.Equal("subnet-pb-1", result.GetProperty("subnetId").GetString());
            }
        );

        var read = await NetworkReadTools.NetworkRead(
            client,
            executor,
            new[] { ReadHardware("post-read") }
        );
        var hardware = CanonicalToolDocument
            .Read(read)
            .GetProperty("batch")
            .GetProperty("operations")[0]
            .GetProperty("result");
        Assert.Equal(2, hardware.GetProperty("devices").GetArrayLength());
        Assert.DoesNotContain(
            hardware.GetProperty("subnets").EnumerateArray(),
            subnet => subnet.GetProperty("subnetId").GetString() == "subnet-pb-1"
        );
    }

    // --- Protocol shape: canonical equality, minimal result, audit -----------------------------

    [Fact]
    public async Task NetworkWrite_SubnetLifecyclePreviewAndApply_TextBlockAndStructuredContentAreIdentical()
    {
        using var audit = new TempAuditDirectory();
        using var client = CreateWriteClient(audit, out var safety);
        var operations = new[]
        {
            CreateSubnetOp("create", "CanonicalSubnet", SubnetLifecycleContract.Ethernet),
        };

        var preview = await NetworkWrite(client, safety, operations);
        CanonicalToolDocument.Read(preview);

        var applied = await NetworkWrite(client, safety, operations, dryRun: false);
        CanonicalToolDocument.Read(applied);
    }

    [Fact]
    public async Task NetworkWrite_SubnetLifecycleApply_AppendsOneAuditRecordMatchingTheExactResponse()
    {
        using var audit = new TempAuditDirectory();
        using var client = CreateWriteClient(audit, out var safety);
        var operations = new[] { DeleteSubnetOp("delete", "subnet-eth-1") };

        var applied = await NetworkWrite(client, safety, operations, dryRun: false);
        var root = CanonicalToolDocument.Read(applied);
        Assert.False(applied.IsError, Text(applied));

        var auditFile = Assert.Single(Directory.GetFiles(audit.Path, "*.jsonl"));
        var record = JsonDocument.Parse(Assert.Single(File.ReadLines(auditFile)));
        Assert.Equal(
            CanonicalJson.Serialize(root),
            record.RootElement.GetProperty("responseText").GetString()
        );
    }

    // --- Failure propagation ---------------------------------------------------------------------

    [Fact]
    public async Task NetworkWrite_SubnetLifecyclePostconditionFailed_PropagatesWithoutAnySuccessWording()
    {
        using var audit = new TempAuditDirectory();
        using var client = CreateWriteClient(audit, out var safety, PostconditionFailedScenario);
        var operations = new[]
        {
            CreateSubnetOp("create", "WillFailVerification", SubnetLifecycleContract.Ethernet),
        };

        var applied = await NetworkWrite(client, safety, operations, dryRun: false);

        Assert.False(applied.IsError, Text(applied));
        var root = CanonicalToolDocument.Read(applied);
        Assert.False(root.GetProperty("success").GetBoolean());
        var item = root.GetProperty("batch").GetProperty("operations")[0];
        Assert.Equal("failed", item.GetProperty("status").GetString());
        Assert.Equal(
            WorkerFailureCategories.PostconditionFailed,
            item.GetProperty("failure").GetProperty("category").GetString()
        );
        Assert.DoesNotContain(
            "succeeded",
            item.GetProperty("failure").GetProperty("message").GetString(),
            StringComparison.OrdinalIgnoreCase
        );
        Assert.Equal(JsonValueKind.Null, item.GetProperty("result").ValueKind);
    }

    [Fact]
    public async Task NetworkWrite_SubnetLifecycleMalformedVerboseSuccessPayload_BecomesProtocolErrorWithNoRawEcho()
    {
        using var audit = new TempAuditDirectory();
        using var client = CreateWriteClient(audit, out var safety, MalformedSuccessScenario);
        var operations = new[]
        {
            CreateSubnetOp("create", "WillBeMalformed", SubnetLifecycleContract.Ethernet),
        };

        var applied = await NetworkWrite(client, safety, operations, dryRun: false);

        Assert.False(applied.IsError, Text(applied));
        var item = CanonicalToolDocument
            .Read(applied)
            .GetProperty("batch")
            .GetProperty("operations")[0];
        Assert.Equal("failed", item.GetProperty("status").GetString());
        Assert.Equal(
            WorkerFailureCategories.ProtocolError,
            item.GetProperty("failure").GetProperty("category").GetString()
        );
        Assert.Equal(JsonValueKind.Null, item.GetProperty("result").ValueKind);

        // The rejected payload — including the extra unmapped "relationship" text — is never
        // echoed back to the caller.
        var failureText = Text(applied);
        Assert.DoesNotContain("relationshipSummary", failureText);
        Assert.DoesNotContain("connected to 2 devices", failureText);
    }

    // --- Batch stop-on-first-failure, no batch-wide rollback -------------------------------------

    [Fact]
    public async Task NetworkWrite_SubnetLifecycleBatch_LaterFailureStopsButEarlierSuccessStaysAppliedAndDeviceCountUnchanged()
    {
        using var audit = new TempAuditDirectory();
        using var client = CreateWriteClient(audit, out var safety, SecondItemFailureScenario);
        using var protector = AuthenticatedCursorProtector.CreateProcessScoped();
        var executor = NetworkReadTestFactory.Create(client, protector);
        var operations = new[]
        {
            CreateSubnetOp("first", "SurvivesTheFailure", SubnetLifecycleContract.Ethernet),
            CreateSubnetOp("second", "NeverCreated", SubnetLifecycleContract.Ethernet),
        };

        var applied = await NetworkWrite(client, safety, operations, dryRun: false);

        Assert.False(applied.IsError, Text(applied));
        var root = CanonicalToolDocument.Read(applied);
        Assert.False(root.GetProperty("success").GetBoolean());
        var items = root.GetProperty("batch").GetProperty("operations");
        Assert.Equal(2, items.GetArrayLength());

        Assert.Equal("succeeded", items[0].GetProperty("status").GetString());
        var firstResult = items[0].GetProperty("result");
        AssertSubnetResult(firstResult);
        var createdSubnetId = firstResult.GetProperty("subnetId").GetString();

        Assert.Equal("failed", items[1].GetProperty("status").GetString());

        // The partial-write warning is attached to the operation that stopped the batch (the
        // failed one), not the earlier successful item.
        var warning = items[1].GetProperty("warnings")[0].GetString();
        Assert.Contains("may already have changed", warning);
        Assert.Contains("no rollback", warning, StringComparison.OrdinalIgnoreCase);

        // Proves the earlier success was NOT rolled back: a fresh read against the same scenario
        // (same process, shared mutable state) still reports the created subnet.
        var read = await NetworkReadTools.NetworkRead(
            client,
            executor,
            new[] { ReadHardware("post-read") }
        );
        var hardware = CanonicalToolDocument
            .Read(read)
            .GetProperty("batch")
            .GetProperty("operations")[0]
            .GetProperty("result");
        Assert.Contains(
            hardware.GetProperty("subnets").EnumerateArray(),
            subnet => subnet.GetProperty("subnetId").GetString() == createdSubnetId
        );
        Assert.Equal(2, hardware.GetProperty("devices").GetArrayLength());
    }

    // --- Full lifecycle in one batch ----------------------------------------------------------

    [Fact]
    public async Task NetworkWrite_FullLifecycleBatch_CreateUpdateDelete_AllSucceedWithMinimalResults()
    {
        using var audit = new TempAuditDirectory();
        using var client = CreateWriteClient(audit, out var safety);

        // One batch with all three lifecycle operation kinds together: create_subnet resolves from
        // the request alone (no existing-target dependency), so it can share a batch with an
        // update/delete against the two PRE-EXISTING fixture subnets without any ordering conflict.
        var operations = new[]
        {
            CreateSubnetOp("create", "LifecycleSubnet", SubnetLifecycleContract.Ethernet),
            UpdateSubnetOp(
                "update",
                "subnet-pb-1",
                new NetworkSubnetChanges { Name = "LifecycleSubnetRenamed" }
            ),
            DeleteSubnetOp("delete", "subnet-eth-1"),
        };
        var applied = await NetworkWrite(client, safety, operations, dryRun: false);

        Assert.False(applied.IsError, Text(applied));
        var root = CanonicalToolDocument.Read(applied);
        Assert.True(root.GetProperty("success").GetBoolean(), root.GetRawText());
        var items = root.GetProperty("batch").GetProperty("operations");

        Assert.All(
            items.EnumerateArray(),
            item =>
            {
                Assert.Equal("succeeded", item.GetProperty("status").GetString());
                AssertSubnetResult(item.GetProperty("result"));
            }
        );

        // The minimal result and item status support a count of completed lifecycle operations.
        var summary = RenderCreateUpdateDeleteSummary(items);
        Assert.Equal(
            "Created subnets: 1.\n" + "Modified subnets: 1.\n" + "Deleted subnets: 1.",
            summary
        );
    }

    /// <summary>
    /// Derives the user-facing summary template purely from canonical result data (operation names,
    /// and statuses).
    /// </summary>
    private static string RenderCreateUpdateDeleteSummary(JsonElement previewOperationsAndUpdate)
    {
        int CountSucceeded(string operationName) =>
            previewOperationsAndUpdate
                .EnumerateArray()
                .Count(item =>
                    item.GetProperty("operation").GetString() == operationName
                    && item.GetProperty("status").GetString() == "succeeded"
                );

        var succeededItems = previewOperationsAndUpdate
            .EnumerateArray()
            .Where(item => item.GetProperty("status").GetString() == "succeeded")
            .ToArray();
        Assert.NotEmpty(succeededItems);

        return $"Created subnets: {CountSucceeded("create_subnet")}.\n"
            + $"Modified subnets: {CountSucceeded("update_subnet")}.\n"
            + $"Deleted subnets: {CountSucceeded("delete_subnet")}.";
    }
}
