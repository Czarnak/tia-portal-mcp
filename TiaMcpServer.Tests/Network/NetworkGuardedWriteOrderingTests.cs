using TiaMcpServer.Network;
using TiaMcpServer.Tests.TestSupport;
using Xunit;

namespace TiaMcpServer.Tests.Network;

[Collection(RealWorkerProcessCollection.Name)]
public sealed class NetworkGuardedWriteOrderingTests
{
    [Theory]
    [InlineData("bare")]
    [InlineData("position")]
    [InlineData("type")]
    [InlineData("interface")]
    [InlineData("index")]
    public async Task WrongQualifiedOrBareConstraints_RefuseInWorkerWithoutChangingEitherNode(
        string constraint
    )
    {
        using var audit = new TempAuditDirectory();
        var log = Path.Combine(audit.Path, "requests.log");
        Directory.CreateDirectory(audit.Path);
        var prior = Environment.GetEnvironmentVariable("TIA_MCP_FAKE_WORKER_REQUEST_LOG");
        Environment.SetEnvironmentVariable("TIA_MCP_FAKE_WORKER_REQUEST_LOG", log);
        try
        {
            using var fixture = await NetworkGuardedWriteFixture.CreateAsync(
                audit,
                "network-qualified-read"
            );
            var operation = new NetworkOperationRequest
            {
                OperationId = "write",
                Operation = "configure_network_device",
                Target = new()
                {
                    DeviceName = "S7-1500/ET200MP station_1",
                    NodeId = "E1",
                    InterfacePath = new[]
                    {
                        new NetworkInterfacePathSegment { Name = "PLC_DP", PositionNumber = 1 },
                        new NetworkInterfacePathSegment
                        {
                            Name = "PROFINET interface_1",
                            PositionNumber = 32768,
                        },
                    },
                },
                Changes = new() { IpAddress = "10.0.0.1" },
            };
            if (constraint == "bare")
                operation.Target.InterfacePath = null;
            if (constraint == "position")
                operation.Target.InterfacePath![1].PositionNumber = 33024;
            if (constraint == "type")
                operation.Target.InterfacePath![1].TypeIdentifier = "Missing type";
            if (constraint == "interface")
                operation.Target.InterfaceName = "PROFINET interface_2";
            if (constraint == "index")
                operation.Target.NodeIndex = 1;
            for (var attempt = 0; attempt < 2; attempt++)
            {
                var response = await fixture.RunAsync(false, operation);
                Assert.Equal("applied", response.Phase);
                Assert.Null(response.Error);
                Assert.Equal("failed", Assert.Single(response.Batch!.Operations).Status);
            }
            Assert.Equal(
                2,
                File.ReadAllLines(log).Count(method => method == "configure_network_device")
            );
            Assert.DoesNotContain("read_hardware_config", File.ReadAllLines(log));
            var state = Assert.IsType<TiaMcpServer.Contracts.Network.HardwareConfigInfo>(
                (await NetworkWritePlanner.ReadCurrentStateAsync(fixture.Client)).State
            );
            var nodes = state
                .Devices[0]
                .Items[0]
                .Items.SelectMany(item => item.NetworkInterfaces)
                .SelectMany(owner => owner.Nodes);
            Assert.Equal(
                new[] { "192.168.12.2", "192.168.13.20" },
                nodes.Select(node => node.IpAddress)
            );
        }
        finally
        {
            Environment.SetEnvironmentVariable("TIA_MCP_FAKE_WORKER_REQUEST_LOG", prior);
        }
    }

    [Fact]
    public async Task Apply_LateIdentityDrift_StopsWithoutRetargeting()
    {
        using var audit = new TempAuditDirectory();
        using var requests = new FakeWorkerRequestLog(audit.Path);
        using var fixture = await NetworkGuardedWriteFixture.CreateAsync(
            audit,
            "network-qualified-owner-drift"
        );
        NetworkOperationRequest ChangeAddress(string id, string address) =>
            new()
            {
                OperationId = id,
                Operation = "configure_network_device",
                Changes = new() { IpAddress = address },
                Target = new()
                {
                    DeviceName = "S7-1500/ET200MP station_1",
                    NodeId = "E1",
                    InterfacePath =
                    [
                        new() { Name = "PLC_DP", PositionNumber = 1 },
                        new() { Name = "PROFINET interface_1", PositionNumber = 32768 },
                    ],
                },
            };
        var response = await fixture.RunAsync(
            false,
            ChangeAddress("first", "10.0.0.1"),
            ChangeAddress("drift", "10.0.0.2"),
            NetworkGuardedWriteFixture.Delete()
        );
        Assert.False(response.Success);
        Assert.Null(response.Error);
        Assert.Equal(
            new[] { "succeeded", "failed", "skipped" },
            response.Batch!.Operations.Select(item => item.Status)
        );
        Assert.Equal("postcondition_failed", response.Batch.Operations[1].Failure!.Category);
        Assert.Equal("trusted", Assert.Single(response.Verification!.Operations).Check);
        Assert.DoesNotContain("read_hardware_config", requests.Methods());
        Assert.DoesNotContain("delete_subnet", requests.Methods());
        var current = (await NetworkWritePlanner.ReadCurrentStateAsync(fixture.Client)).State!;
        var owners = current.Devices[0].Items[0].Items;
        Assert.Equal("10.0.0.1", owners[0].NetworkInterfaces[0].Nodes[0].IpAddress);
        Assert.Equal("192.168.13.20", owners[1].NetworkInterfaces[0].Nodes[0].IpAddress);
    }

    [Fact]
    public async Task SameNodeDifferentCasing_FirstIsSupersededSecondTrusted()
    {
        using var audit = new TempAuditDirectory();
        using var fixture = await NetworkGuardedWriteFixture.CreateAsync(audit, "network-guarded");
        var second = NetworkGuardedWriteFixture.Configure("second", "10.0.0.2");
        second.Target!.DeviceName = "plc_grouped";
        var response = await fixture.RunAsync(
            false,
            NetworkGuardedWriteFixture.Configure("first", "10.0.0.1"),
            second
        );
        Assert.True(response.Success);
        Assert.Equal(
            new[] { "superseded", "trusted" },
            response.Verification!.Operations.Select(o => o.Check)
        );
    }

    [Fact]
    public async Task ConnectThenDelete_UsesNoDescriptiveEffectsOrGuards()
    {
        using var audit = new TempAuditDirectory();
        using var fixture = await NetworkGuardedWriteFixture.CreateAsync(
            audit,
            "network-guarded-disconnected"
        );
        var response = await fixture.RunAsync(
            false,
            NetworkGuardedWriteFixture.Configure("connect", connect: true),
            NetworkGuardedWriteFixture.Delete()
        );
        Assert.True(response.Success);
        Assert.Empty(response.Guards);
        Assert.Empty(response.Effects);
    }

    [Theory]
    [InlineData("network-guarded-late-block")]
    [InlineData("network-guarded-late-node-block")]
    public async Task Apply_LaterItemsIgnoreDescriptiveRelationshipReads(string scenario)
    {
        using var audit = new TempAuditDirectory();
        using var requests = new FakeWorkerRequestLog(audit.Path);
        using var fixture = await NetworkGuardedWriteFixture.CreateAsync(audit, scenario);
        var middle =
            scenario == "network-guarded-late-block"
                ? NetworkGuardedWriteFixture.Delete()
                : NetworkGuardedWriteFixture.Configure("connect", connect: true);
        var response = await fixture.RunAsync(
            false,
            NetworkGuardedWriteFixture.Configure("first", "10.0.0.1"),
            middle,
            NetworkGuardedWriteFixture.Configure("last", "10.0.0.3")
        );
        Assert.Equal("applied", response.Phase);
        Assert.True(response.Success);
        Assert.Null(response.Error);
        Assert.All(response.Batch!.Operations, item => Assert.Equal("succeeded", item.Status));
        Assert.DoesNotContain("read_hardware_config", requests.Methods());
        Assert.DoesNotContain(response.Guards, g => g.Id == "network_state_unverifiable");
        Assert.Equal(3, response.Verification!.Operations.Count);
        Assert.All(
            response.Verification.Operations,
            item => Assert.Contains(item.Check, new[] { "trusted", "superseded" })
        );
        Assert.Single(NetworkGuardedWriteMcpTests.AuditLines(audit.Path));
    }

    [Fact]
    public async Task RejectedConfiguration_StopsCallWithTypedFailureAndAppliedSubset()
    {
        using var audit = new TempAuditDirectory();
        using var fixture = await NetworkGuardedWriteFixture.CreateAsync(
            audit,
            "network-guarded-rejected-setting"
        );
        var partial = NetworkGuardedWriteFixture.Configure("partial", "10.0.0.5");
        partial.Changes = new()
        {
            IpAddress = "10.0.0.5",
            Subnet = new() { SubnetId = "590-3" },
        };
        var response = await fixture.RunAsync(false, partial, NetworkGuardedWriteFixture.Delete());
        Assert.False(response.Success);
        Assert.Null(response.Error);
        Assert.Equal("applied", response.Phase);
        var failed = response.Batch!.Operations[0];
        Assert.Equal("failed", failed.Status);
        Assert.Equal("engineering_rejected", failed.Failure!.Category);
        Assert.Equal("EngineeringTargetInvocationException", failed.Failure.EngineeringError!.Type);
        Assert.Equal(
            "10.0.0.5",
            failed.Result!.Value.GetProperty("appliedSettings").GetProperty("Address").GetString()
        );
        Assert.Equal("earlierOperationFailed", response.Batch.Operations[1].SkipReason);
        Assert.True(response.Verification!.Success);
        Assert.Empty(response.Verification.Operations);
        var state = await NetworkWritePlanner.ReadCurrentStateAsync(fixture.Client);
        Assert.Equal(
            "10.0.0.5",
            state.State!.Devices[0].Items[0].NetworkInterfaces[0].Nodes[0].IpAddress
        );
        Assert.Single(NetworkGuardedWriteMcpTests.AuditLines(audit.Path));
    }

    [Fact]
    public async Task ThreeItemCall_DoesNotReadHardwareOrInspect()
    {
        using var audit = new TempAuditDirectory();
        using var requests = new FakeWorkerRequestLog(audit.Path);
        using var fixture = await NetworkGuardedWriteFixture.CreateAsync(audit, "network-guarded");
        var response = await fixture.RunAsync(
            false,
            NetworkGuardedWriteFixture.Configure("first", "10.0.0.1"),
            NetworkGuardedWriteFixture.Delete(),
            NetworkGuardedWriteFixture.Configure("last", "10.0.0.3")
        );
        Assert.True(response.Success);
        Assert.DoesNotContain("read_hardware_config", requests.Methods());
        Assert.DoesNotContain("inspect_network_object", requests.Methods());
        Assert.Equal(
            new[] { "configure_network_device", "delete_subnet", "configure_network_device" },
            requests.Methods().Where(m => NetworkOperationCatalog.WriteOperationNames.Contains(m))
        );
    }

    [Fact]
    public async Task DryRun_ReadsHardwareOnceAndInspectsNothing()
    {
        using var audit = new TempAuditDirectory();
        using var requests = new FakeWorkerRequestLog(audit.Path);
        using var fixture = await NetworkGuardedWriteFixture.CreateAsync(audit, "network-guarded");
        Assert.True(
            (
                await fixture.RunAsync(
                    false,
                    NetworkGuardedWriteFixture.Configure("seed", "10.0.0.8")
                )
            ).Success
        );
        File.WriteAllText(requests.Path, "");
        var response = await fixture.RunAsync(
            true,
            NetworkGuardedWriteFixture.Configure("first", "10.0.0.1"),
            NetworkGuardedWriteFixture.Delete(),
            NetworkGuardedWriteFixture.Configure("last", "10.0.0.3")
        );
        Assert.True(response.Success);
        Assert.Equal("preview", response.Phase);
        Assert.Equal("10.0.0.8", response.Effects[0].Effect!.CurrentSettings["Address"]);
        Assert.Single(requests.Methods(), m => m == "read_hardware_config");
        Assert.DoesNotContain("inspect_network_object", requests.Methods());
        Assert.DoesNotContain(
            requests.Methods(),
            m => NetworkOperationCatalog.WriteOperationNames.Contains(m)
        );
    }

    [Fact]
    public async Task UnknownAttempt_FailsItemSkipsRestAndHasNoVerificationEntry()
    {
        using var audit = new TempAuditDirectory();
        using var requests = new FakeWorkerRequestLog(audit.Path);
        using var fixture = await NetworkGuardedWriteFixture.CreateAsync(
            audit,
            "network-guarded-unknown-result"
        );
        var response = await fixture.RunAsync(
            false,
            NetworkGuardedWriteFixture.Configure("unknown", "10.0.0.8"),
            NetworkGuardedWriteFixture.Delete()
        );
        Assert.False(response.Success);
        Assert.True(response.Verification!.Success);
        Assert.Empty(response.Verification.Operations);
        Assert.Equal("earlierOperationFailed", response.Batch!.Operations[1].SkipReason);
        Assert.Single(requests.Methods(), m => m == "configure_network_device");
        Assert.DoesNotContain("delete_subnet", requests.Methods());
    }

    [Fact]
    public async Task SubnetUpdateThenDelete_UpdateIsSuperseded()
    {
        using var audit = new TempAuditDirectory();
        using var fixture = await NetworkGuardedWriteFixture.CreateAsync(audit, "network-guarded");
        var rename = new NetworkOperationRequest
        {
            OperationId = "rename",
            Operation = "update_subnet",
            Target = new() { Kind = "subnet", SubnetId = "subnet-1" },
            SubnetChanges = new() { Name = "Renamed" },
        };
        var response = await fixture.RunAsync(false, rename, NetworkGuardedWriteFixture.Delete());
        Assert.True(response.Success);
        Assert.Equal(
            new[] { "superseded", "trusted" },
            response.Verification!.Operations.Select(o => o.Check)
        );
    }

    [Fact]
    public async Task Apply_CreateThenConfigureUpdateDelete_UsesCurrentTargets()
    {
        using var audit = new TempAuditDirectory();
        using var requests = new FakeWorkerRequestLog(audit.Path);
        using var fixture = await NetworkGuardedWriteFixture.CreateAsync(audit, "network-guarded");
        var operations = NetworkGuardedWriteMcpTests.AllFiveOperations("subnet-created-1");
        var original = TiaMcpServer.Json.CanonicalJson.Serialize(operations);
        var response = await fixture.RunAsync(false, operations);
        Assert.True(response.Success);
        Assert.Equal(original, TiaMcpServer.Json.CanonicalJson.Serialize(operations));
        Assert.Empty(response.Effects);
        Assert.DoesNotContain("read_hardware_config", requests.Methods());
        Assert.Equal(
            operations.Select(item => item.Operation),
            requests.Methods().Where(NetworkOperationCatalog.WriteOperationNames.Contains)
        );
        // The configure connected the node to the subnet that the last item deletes.
        Assert.Equal(
            new[] { "superseded", "trusted", "superseded", "superseded", "trusted" },
            response.Verification!.Operations.Select(item => item.Check)
        );
        var results = response.Batch!.Operations;
        Assert.Equal(
            "subnet-created-1",
            results[0].Result!.Value.GetProperty("subnetId").GetString()
        );
        Assert.Equal(
            "subnet-created-1",
            results[2]
                .Result!.Value.GetProperty("appliedSettings")
                .GetProperty("Subnet")
                .GetString()
        );
        Assert.Equal("Renamed subnet", results[4].Result!.Value.GetProperty("name").GetString());
        var current = (await NetworkWritePlanner.ReadCurrentStateAsync(fixture.Client)).State!;
        Assert.Equal("subnet-1", Assert.Single(current.Subnets).SubnetId);
        Assert.Equal(3, current.Devices.Count);
    }

    [Theory]
    [InlineData("add_network_device")]
    [InlineData("create_subnet")]
    public async Task Apply_DuplicateCreateName_ReachesNativeRefusal(string operationName)
    {
        using var audit = new TempAuditDirectory();
        using var requests = new FakeWorkerRequestLog(audit.Path);
        using var fixture = await NetworkGuardedWriteFixture.CreateAsync(audit, "network-guarded");
        var operation = new NetworkOperationRequest
        {
            OperationId = "duplicate",
            Operation = operationName,
        };
        if (operationName == "add_network_device")
        {
            operation.DeviceName = "PLC_Grouped";
            operation.TypeIdentifier = "OrderNumber:TEST";
        }
        else
            operation.Subnet = new() { Name = "Network", NetworkType = "Ethernet" };
        var response = await fixture.RunAsync(false, operation);
        Assert.Equal("applied", response.Phase);
        Assert.Null(response.Error);
        var failure = Assert.Single(response.Batch!.Operations).Failure!;
        Assert.Equal("engineering_rejected", failure.Category);
        Assert.Equal("EngineeringTargetInvocationException", failure.EngineeringError!.Type);
        Assert.Single(requests.Methods(), method => method == operationName);
        Assert.DoesNotContain("read_hardware_config", requests.Methods());
    }

    [Fact]
    public async Task Apply_DuplicateIp_DispatchesToWorkerAndCanSucceed()
    {
        using var audit = new TempAuditDirectory();
        using var requests = new FakeWorkerRequestLog(audit.Path);
        using var fixture = await NetworkGuardedWriteFixture.CreateAsync(audit, "network-guarded");
        var second = NetworkGuardedWriteFixture.Configure("second", "10.0.0.1");
        second.Target = new() { DeviceName = "PLC_Ungrouped", NodeId = "node-3" };
        var response = await fixture.RunAsync(
            false,
            NetworkGuardedWriteFixture.Configure("first", "10.0.0.1"),
            second
        );
        Assert.True(response.Success);
        Assert.Empty(response.Guards);
        Assert.Equal(2, requests.Methods().Count(method => method == "configure_network_device"));
        Assert.DoesNotContain("read_hardware_config", requests.Methods());
        var current = (await NetworkWritePlanner.ReadCurrentStateAsync(fixture.Client)).State!;
        Assert.All(
            current.Devices,
            device =>
                Assert.Equal("10.0.0.1", device.Items[0].NetworkInterfaces[0].Nodes[0].IpAddress)
        );
    }

    [Fact]
    public async Task Apply_RepeatDelete_RefusesAbsentCurrentIdAndKeepsCompletedDeleteTrusted()
    {
        using var audit = new TempAuditDirectory();
        using var fixture = await NetworkGuardedWriteFixture.CreateAsync(audit, "network-guarded");
        var response = await fixture.RunAsync(
            false,
            NetworkGuardedWriteFixture.Delete("first"),
            NetworkGuardedWriteFixture.Delete("repeat"),
            NetworkGuardedWriteFixture.Configure("suffix", "10.0.0.1")
        );
        Assert.Equal(
            new[] { "succeeded", "failed", "skipped" },
            response.Batch!.Operations.Select(item => item.Status)
        );
        Assert.Equal("target_not_found", response.Batch.Operations[1].Failure!.Category);
        Assert.Equal("trusted", Assert.Single(response.Verification!.Operations).Check);
        Assert.Empty(
            (await NetworkWritePlanner.ReadCurrentStateAsync(fixture.Client)).State!.Subnets
        );
    }

    [Theory]
    [InlineData("network-guarded-rejected-setting", "engineering_rejected")]
    [InlineData("network-guarded-unknown-after-first", "worker_operation_failed")]
    public async Task Apply_PossiblyMutatedNodeFailure_SupersedesEarlierOperationOnThatNode(
        string scenario,
        string category
    )
    {
        using var audit = new TempAuditDirectory();
        using var fixture = await NetworkGuardedWriteFixture.CreateAsync(audit, scenario);
        var later = NetworkGuardedWriteFixture.Configure("partial", "10.0.0.2");
        if (category == "engineering_rejected")
            later.Changes = new()
            {
                IpAddress = "10.0.0.2",
                Subnet = new() { SubnetId = "590-3" },
            };
        var response = await fixture.RunAsync(
            false,
            NetworkGuardedWriteFixture.Configure("first", "10.0.0.1"),
            later
        );
        Assert.Equal(category, response.Batch!.Operations[1].Failure!.Category);
        var check = Assert.Single(response.Verification!.Operations);
        Assert.Equal(("first", "superseded"), (check.OperationId, check.Check));
    }

    [Fact]
    public async Task ConfigurePreview_ReportsSnapshotCurrentValues()
    {
        using var audit = new TempAuditDirectory();
        using var fixture = await NetworkGuardedWriteFixture.CreateAsync(audit, "network-guarded");
        Assert.True(
            (
                await fixture.RunAsync(
                    false,
                    NetworkGuardedWriteFixture.Configure("seed", "10.0.0.8")
                )
            ).Success
        );
        var operation = NetworkGuardedWriteFixture.Configure("address", "10.0.0.9");
        operation.Changes = new() { IpAddress = "10.0.0.9", PnDeviceNameAutoGeneration = false };
        var response = await fixture.RunAsync(true, operation);
        var current = response.Effects[0].Effect!.CurrentSettings;
        Assert.Equal("10.0.0.8", current["Address"]);
        Assert.True(current.ContainsKey("PnDeviceNameAutoGeneration"));
        Assert.Null(current["PnDeviceNameAutoGeneration"]);
    }

    [Theory]
    [InlineData("network-guarded-pn-autogeneration", true)]
    [InlineData("network-guarded-pn-autogeneration", false)]
    [InlineData("network-guarded-pn-readonly", false)]
    public async Task PnDeviceNameWithAutoGenerationOn_IsDispatchedToPortal(
        string scenario,
        bool dryRun
    )
    {
        using var audit = new TempAuditDirectory();
        using var requests = new FakeWorkerRequestLog(audit.Path);
        using var fixture = await NetworkGuardedWriteFixture.CreateAsync(audit, scenario);
        var operation = NetworkGuardedWriteFixture.Configure("rename");
        operation.Changes = new() { IpAddress = "10.0.0.9", PnDeviceName = "plc-renamed" };
        var response = await fixture.RunAsync(dryRun, operation);
        Assert.Null(response.Error);
        Assert.True(response.Success);
        Assert.Equal(dryRun ? "preview" : "applied", response.Phase);
        Assert.Equal(
            dryRun ? 0 : 1,
            requests.Methods().Count(m => m == "configure_network_device")
        );
    }

    [Fact]
    public async Task PnDeviceNameAutoGenerationOptIn_IsAVisibleRequestedSetting()
    {
        using var audit = new TempAuditDirectory();
        using var fixture = await NetworkGuardedWriteFixture.CreateAsync(
            audit,
            "network-guarded-pn-autogeneration"
        );
        var operation = NetworkGuardedWriteFixture.Configure("rename");
        operation.Changes = new()
        {
            PnDeviceName = "plc-renamed",
            PnDeviceNameAutoGeneration = false,
        };
        var preview = await fixture.RunAsync(true, operation);
        Assert.True(preview.Success);
        var effect = preview.Effects[0].Effect!;
        Assert.Equal("false", effect.RequestedSettings["PnDeviceNameAutoGeneration"]);
        Assert.True(effect.CurrentSettings.ContainsKey("PnDeviceNameAutoGeneration"));
        Assert.Null(effect.CurrentSettings["PnDeviceNameAutoGeneration"]);
        var response = await fixture.RunAsync(false, operation);
        Assert.True(response.Success);
        Assert.Empty(response.Effects);
        var applied = response.Batch!.Operations[0].Result!.Value.GetProperty("appliedSettings");
        Assert.Equal("false", applied.GetProperty("PnDeviceNameAutoGeneration").GetString());
    }

    [Fact]
    public async Task IoSystemAttach_RequestedSettingsAreScalarSubnetAndNumber()
    {
        using var audit = new TempAuditDirectory();
        using var fixture = await NetworkGuardedWriteFixture.CreateAsync(
            audit,
            "network-guarded-io-move"
        );
        var attach = NetworkGuardedWriteFixture.Configure("attach");
        attach.Changes = new()
        {
            IoSystem = new() { SubnetId = "subnet-1", Number = 1 },
        };
        var response = await fixture.RunAsync(true, attach);
        Assert.True(response.Success);
        var effect = response.Effects[0].Effect!;
        Assert.Equal(
            new[] { "IoSystemNumber", "IoSystemSubnet" },
            effect.RequestedSettings.Keys.Order(StringComparer.Ordinal)
        );
        Assert.Equal("subnet-1", effect.RequestedSettings["IoSystemSubnet"]);
        Assert.Equal("1", effect.RequestedSettings["IoSystemNumber"]);
        Assert.Equal(
            new[] { "IoSystemNumber", "IoSystemSubnet" },
            effect.CurrentSettings.Keys.Order(StringComparer.Ordinal)
        );
    }

    [Fact]
    public async Task MissingIoConnector_FailsTargetNotFoundWithoutMutation()
    {
        using var audit = new TempAuditDirectory();
        using var requests = new FakeWorkerRequestLog(audit.Path);
        using var fixture = await NetworkGuardedWriteFixture.CreateAsync(
            audit,
            "network-guarded-no-io-connector"
        );
        var operation = NetworkGuardedWriteFixture.Configure("io");
        operation.Changes = new()
        {
            IpAddress = "10.0.0.99",
            IoSystem = new() { SubnetId = "subnet-1", Number = 1 },
        };
        var before = await NetworkWritePlanner.ReadCurrentStateAsync(fixture.Client);
        var response = await fixture.RunAsync(
            false,
            operation,
            NetworkGuardedWriteFixture.Delete()
        );
        Assert.False(response.Success);
        Assert.Equal("target_not_found", response.Batch!.Operations[0].Failure!.Category);
        Assert.Null(response.Batch.Operations[0].Result);
        Assert.Equal("skipped", response.Batch.Operations[1].Status);
        var after = await NetworkWritePlanner.ReadCurrentStateAsync(fixture.Client);
        Assert.Equal(
            TiaMcpServer.Json.CanonicalJson.Serialize(before.State),
            TiaMcpServer.Json.CanonicalJson.Serialize(after.State)
        );
        Assert.Single(requests.Methods(), m => m == "configure_network_device");
        Assert.DoesNotContain("delete_subnet", requests.Methods());
    }

    [Fact]
    public async Task SameRawNodeIdOnDistinctInterfaces_BothAreTrusted()
    {
        using var audit = new TempAuditDirectory();
        using var fixture = await NetworkGuardedWriteFixture.CreateAsync(
            audit,
            "network-qualified-read"
        );
        NetworkOperationRequest Configure(string id, string owner, int position) =>
            new()
            {
                OperationId = id,
                Operation = "configure_network_device",
                Changes = new() { IpAddress = "10.0.0.1" },
                Target = new()
                {
                    DeviceName = "S7-1500/ET200MP station_1",
                    NodeId = "E1",
                    InterfacePath = new[]
                    {
                        new NetworkInterfacePathSegment { Name = "PLC_DP", PositionNumber = 1 },
                        new NetworkInterfacePathSegment { Name = owner, PositionNumber = position },
                    },
                },
            };
        var response = await fixture.RunAsync(
            false,
            Configure("first", "PROFINET interface_1", 32768),
            Configure("second", "PROFINET interface_2", 33024)
        );
        Assert.True(response.Success);
        Assert.Equal(
            new[] { "trusted", "trusted" },
            response.Verification!.Operations.Select(o => o.Check)
        );
    }

    [Fact]
    public async Task ContradictoryRejectedOutcome_IsProtocolErrorWithoutApplyingUnrequestedMask()
    {
        using var audit = new TempAuditDirectory();
        using var fixture = await NetworkGuardedWriteFixture.CreateAsync(
            audit,
            "network-guarded-rejected-contradiction"
        );
        var before = await NetworkWritePlanner.ReadCurrentStateAsync(fixture.Client);
        var operation = NetworkGuardedWriteFixture.Configure("reject");
        operation.Changes = new()
        {
            IpAddress = "10.0.0.5",
            Subnet = new() { SubnetId = "590-3" },
        };
        var response = await fixture.RunAsync(
            false,
            operation,
            NetworkGuardedWriteFixture.Delete()
        );
        Assert.False(response.Success);
        var failed = response.Batch!.Operations[0];
        Assert.Equal("protocol_error", failed.Failure!.Category);
        Assert.Null(failed.Result);
        Assert.DoesNotContain("255.0.0.0", failed.Failure.Message);
        Assert.Equal("skipped", response.Batch.Operations[1].Status);
        var after = await NetworkWritePlanner.ReadCurrentStateAsync(fixture.Client);
        Assert.Equal(
            before.State!.Devices[0].Items[0].NetworkInterfaces[0].Nodes[0].SubnetMask,
            after.State!.Devices[0].Items[0].NetworkInterfaces[0].Nodes[0].SubnetMask
        );
        Assert.Equal(
            "10.0.0.5",
            after.State.Devices[0].Items[0].NetworkInterfaces[0].Nodes[0].IpAddress
        );
    }
}
