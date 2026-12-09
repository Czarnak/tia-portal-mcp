using TiaMcpServer.Contracts.Network;
using TiaMcpServer.Contracts.Safety;
using TiaMcpServer.Network;
using TiaMcpServer.OpennessWorker.Openness.Network;
using TiaMcpServer.Tests.TestSupport;
using Xunit;

namespace TiaMcpServer.Tests.Network;

[Collection(RealWorkerProcessCollection.Name)]
public sealed class NetworkQualifiedNodeIdentityTests
{
    private static NetworkNodeIdentityInfo Identity(
        string device,
        params (string Name, int Position)[] path
    ) =>
        new()
        {
            DeviceName = device,
            NodeId = "E1",
            InterfacePath = path.Select(s => new NetworkInterfacePathSegmentInfo
                {
                    Name = s.Name,
                    PositionNumber = s.Position,
                })
                .ToList(),
        };

    [Fact]
    public void SlashAndEscapedNames_DoNotCollide()
    {
        var a = Identity("PLC", ("rack/a", 1), ("b\\\"", 2));
        var b = Identity("PLC", ("rack", 1), ("a/b\\\"", 2));
        Assert.Equal(
            2,
            new HashSet<NetworkNodeIdentityInfo>(
                new[] { a, b },
                NetworkNodeIdentityComparer.Instance
            ).Count
        );
        var map = new Dictionary<NetworkNodeIdentityInfo, string>(
            NetworkNodeIdentityComparer.Instance
        )
        {
            [a] = "x1",
            [b] = "x2",
        };
        Assert.Equal(2, map.Count);
        Assert.Equal(
            "x1",
            map[
                new()
                {
                    DeviceName = "plc",
                    NodeId = "E1",
                    InterfacePath = NetworkWritePlanner.ClonePath(a.InterfacePath!),
                }
            ]
        );
    }

    [Fact]
    public void DeviceCaseAndPathCase_FollowDeclaredRules()
    {
        var a = Identity("PLC", ("Rack", 1), ("Port", 2));
        var b = Identity("plc", ("Rack", 1), ("Port", 2));
        b.InterfaceName = "optional";
        b.InterfacePath![1].TypeIdentifier = "optional";
        Assert.True(NetworkNodeIdentityComparer.Instance.Equals(a, b));
        Assert.Equal(
            NetworkNodeIdentityComparer.Instance.GetHashCode(a),
            NetworkNodeIdentityComparer.Instance.GetHashCode(b)
        );
        Assert.False(
            NetworkNodeIdentityComparer.Instance.Equals(
                a,
                Identity("PLC", ("rack", 1), ("Port", 2))
            )
        );
        Assert.False(
            NetworkNodeIdentityComparer.Instance.Equals(
                a,
                Identity("PLC", ("Rack", 1), ("Port", 3))
            )
        );
        b.NodeId = "e1";
        Assert.False(NetworkNodeIdentityComparer.Instance.Equals(a, b));
    }

    /// <summary>Models Openness wrappers: with a Key, distinct CLR instances of one TIA object are Equal.</summary>
    private sealed class Ancestor
    {
        public Ancestor? Parent;
        public string? Device;
        public NetworkInterfacePathSegmentInfo? Item;
        public string? Key;

        public override bool Equals(object? obj) =>
            Key is null ? ReferenceEquals(this, obj) : obj is Ancestor other && other.Key == Key;

        public override int GetHashCode() =>
            Key?.GetHashCode() ?? System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);
    }

    [Theory]
    [InlineData("same")]
    [InlineData("equalWrapper")]
    [InlineData("wrongNode")]
    [InlineData("wrongWrapper")]
    public void OwnerHierarchy_MustResolveBackToActualNode(string resolved)
    {
        var device = new Ancestor { Device = "PLC" };
        var rack = new Ancestor
        {
            Parent = device,
            Item = new() { Name = "rack/\"", PositionNumber = 1 },
        };
        var owner = new Ancestor
        {
            Parent = rack,
            Item = new() { Name = "Interface", PositionNumber = 32768 },
        };
        var service = new Ancestor { Parent = owner };
        var node = new Ancestor { Parent = service, Key = "node" };
        Ancestor ResolveBack() =>
            resolved switch
            {
                "same" => node,
                "equalWrapper" => new Ancestor { Parent = service, Key = "node" },
                "wrongWrapper" => new Ancestor { Parent = service, Key = "other" },
                _ => new Ancestor { Parent = service },
            };
        NetworkNodeIdentityInfo Capture() =>
            NetworkConnectionEvidenceCapture.CaptureOwner(
                node,
                "E1",
                v => v.Parent,
                v => v.Item,
                v => v.Device,
                identity =>
                {
                    Assert.Equal(
                        new[] { "rack/\"", "Interface" },
                        identity.InterfacePath!.Select(p => p.Name)
                    );
                    return ResolveBack();
                }
            );
        if (resolved.StartsWith("wrong", StringComparison.Ordinal))
            Assert.Throws<InvalidOperationException>(Capture);
        else
            Assert.Equal(32768, Capture().InterfacePath![1].PositionNumber);
    }

    [Fact]
    public void OwnerAncestry_AcceptsDistinctButEqualWrappers()
    {
        var device = new Ancestor { Key = "PLC" };
        var ancestors = new[] { new Ancestor(), device };
        Assert.True(
            NetworkConnectionEvidenceCapture.ContainsSameObject(
                ancestors,
                new Ancestor { Key = "PLC" }
            )
        );
        Assert.False(
            NetworkConnectionEvidenceCapture.ContainsSameObject(
                ancestors,
                new Ancestor { Key = "HMI" }
            )
        );
        Assert.False(
            NetworkConnectionEvidenceCapture.ContainsSameObject(ancestors, new Ancestor())
        );
    }

    [Fact]
    public void IndexOwner_ReEnumeratedWrappersStaySelectable()
    {
        // Each enumeration materializes fresh wrappers, as Siemens Openness compositions do.
        IEnumerable<Ancestor> Children(Ancestor parent) =>
            parent.Key == "rack"
                ? new[]
                {
                    new Ancestor
                    {
                        Key = "X1",
                        Item = new() { Name = "X1", PositionNumber = 32768 },
                    },
                }
                : Array.Empty<Ancestor>();
        IEnumerable<Ancestor> Roots() =>
            new[]
            {
                new Ancestor
                {
                    Key = "rack",
                    Item = new() { Name = "Rack", PositionNumber = 1 },
                },
            };
        var item = Children(Roots().Single()).Single();
        var path = new List<NetworkInterfacePathSegmentInfo>
        {
            new() { Name = "Rack", PositionNumber = 1 },
            new() { Name = "X1", PositionNumber = 32768 },
        };
        var owner = NetworkInterfacePathMatcher.Match(
            Roots(),
            path,
            Children,
            x => x.Item!.Name,
            x => x.Item!.PositionNumber,
            _ => null
        );
        Assert.False(ReferenceEquals(owner.Item, item));
        Assert.Equal(string.Empty, NetworkNodeReadSelectorBuilder.LiveOwnerDiagnostic(owner, item));
        Assert.NotEqual(
            string.Empty,
            NetworkNodeReadSelectorBuilder.LiveOwnerDiagnostic(owner, new Ancestor { Key = "X2" })
        );
    }

    [Fact]
    public void OwnerHierarchy_UnknownOrCyclicCannotCertify()
    {
        var node = new Ancestor();
        var owner = new Ancestor
        {
            Item = new() { Name = "Interface", PositionNumber = 1 },
        };
        node.Parent = owner;
        owner.Parent = node;
        Assert.Throws<InvalidOperationException>(() =>
            NetworkConnectionEvidenceCapture.CaptureOwner(
                node,
                "E1",
                x => x.Parent,
                x => x.Item,
                x => x.Device,
                _ => node
            )
        );
        owner.Parent = new Ancestor();
        Assert.Throws<InvalidOperationException>(() =>
            NetworkConnectionEvidenceCapture.CaptureOwner(
                node,
                "E1",
                x => x.Parent,
                x => x.Item,
                x => x.Device,
                _ => node
            )
        );
    }

    [Fact]
    public void QualifiedCapture_RetainsBothE1AndRejectsCanonicalDuplicates()
    {
        var a = Identity("PLC", ("Rack", 1), ("X1", 32768));
        var b = Identity("PLC", ("Rack", 1), ("X2", 33024));
        var evidence = NetworkConnectionEvidenceCapture.CaptureSubnet(() => new[] { a, b }, n => n);
        Assert.True(evidence.Complete);
        Assert.Equal(
            2,
            new HashSet<NetworkNodeIdentityInfo>(
                evidence.Nodes,
                NetworkNodeIdentityComparer.Instance
            ).Count
        );
        var duplicate = Identity("plc", ("Rack", 1), ("X1", 32768));
        duplicate.InterfaceName = "optional";
        Assert.False(
            NetworkConnectionEvidenceCapture
                .CaptureSubnet(() => new[] { a, duplicate }, n => n)
                .Complete
        );
    }

    [Fact]
    public async Task LegacyUniqueFreshUpgrade_RetainsDetachedOwner()
    {
        using var audit = new TempAuditDirectory();
        using var f = await NetworkGuardedWriteFixture.CreateAsync(audit, "network-guarded");
        var preview = await f.RunAsync(true, NetworkGuardedWriteFixture.Delete());
        Assert.True(preview.Success);
        Assert.All(
            preview.Effects[0].Effect!.AffectedNodes,
            n => Assert.NotEmpty(n.InterfacePath!)
        );
        var state = (await NetworkWritePlanner.ReadCurrentStateAsync(f.Client)).State!;
        var identity = preview.Effects[0].Effect!.AffectedNodes[0];
        Assert.True(
            NetworkWritePlanner.TryResolveAffected(state, identity, out var detached, out _)
        );
        identity.InterfacePath![0].Name = "Caller changed owner";
        Assert.NotEqual(identity.InterfacePath[0].Name, detached!.InterfacePath![0].Name);
        state.DiscoveryEvidence!.Complete = false;
        Assert.False(NetworkWritePlanner.TryResolveAffected(state, detached, out _, out _));
    }

    internal static NetworkOperationRequest Configure(int position, string address, string id) =>
        new()
        {
            OperationId = id,
            Operation = "configure_network_device",
            Target = new()
            {
                DeviceName = "S7-1500/ET200MP station_1",
                NodeId = "E1",
                InterfacePath = new NetworkInterfacePathSegment[]
                {
                    new() { Name = "PLC_DP", PositionNumber = 1 },
                    new()
                    {
                        Name = position == 32768 ? "PROFINET interface_1" : "PROFINET interface_2",
                        PositionNumber = position,
                    },
                },
            },
            Changes = new() { IpAddress = address },
        };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothQualifiedE1Configurations_AreTrustedInEitherOrder(bool reverse)
    {
        using var audit = new TempAuditDirectory();
        using var f = await NetworkGuardedWriteFixture.CreateAsync(audit, "network-qualified-read");
        var a = Configure(32768, "192.168.12.7", "x1");
        var b = Configure(33024, "192.168.13.8", "x2");
        var result = await f.RunAsync(false, reverse ? b : a, reverse ? a : b);
        Assert.True(result.Success);
        Assert.Equal(
            new[] { "trusted", "trusted" },
            result.Verification!.Operations.Select(o => o.Check)
        );
        Assert.All(
            result.Effects,
            e =>
            {
                Assert.Empty(e.Effect!.AffectedNodes);
                Assert.NotNull(e.Effect.Target.InterfacePath);
            }
        );
    }

    [Fact]
    public async Task ConnectedDeletion_PreservesBothQualifiedNodes()
    {
        using var audit = new TempAuditDirectory();
        using var f = await NetworkGuardedWriteFixture.CreateAsync(
            audit,
            "network-qualified-delete"
        );
        var baseline = await NetworkWritePlanner.ReadCurrentStateAsync(f.Client);
        var preview = await f.RunAsync(true, NetworkGuardedWriteFixture.Delete());
        var result = await f.RunAsync(false, NetworkGuardedWriteFixture.Delete());
        Assert.True(result.Success);
        var affected = preview.Effects[0].Effect!.AffectedNodes;
        Assert.Equal(2, affected.Count);
        Assert.Equal(
            2,
            new HashSet<NetworkNodeIdentityInfo>(
                affected,
                NetworkNodeIdentityComparer.Instance
            ).Count
        );
        Assert.Equal("network_delete_connected_subnet", Assert.Single(preview.Guards).Id);
        Assert.All(affected, n => Assert.NotNull(n.InterfacePath));
        Assert.Empty(result.Effects);
        Assert.Empty(result.Guards);
        Assert.Equal("trusted", Assert.Single(result.Verification!.Operations).Check);
        var final = await NetworkWritePlanner.ReadCurrentStateAsync(f.Client);
        Assert.Equal(baseline.State!.RootDeviceCount, final.State!.RootDeviceCount);
        Assert.All(
            final
                .State.Devices[0]
                .Items[0]
                .Items.SelectMany(i => i.NetworkInterfaces)
                .SelectMany(i => i.Nodes),
            n =>
            {
                Assert.True(n.ConnectionEvidence!.Complete);
                Assert.Null(n.ConnectionEvidence.SubnetId);
                Assert.Null(n.ConnectionEvidence.IoSystemSubnetId);
                Assert.Null(n.ConnectionEvidence.IoSystemNumber);
            }
        );
    }

    [Theory]
    [InlineData(McpAccessMode.ReadWrite, false)]
    [InlineData(McpAccessMode.Full, false)]
    [InlineData(McpAccessMode.ReadWrite, true)]
    [InlineData(McpAccessMode.Full, true)]
    public async Task LegacyAffectedIdentity_RequiresUniqueFreshUpgradeForPreview(
        McpAccessMode mode,
        bool dryRun
    )
    {
        using var audit = new TempAuditDirectory();
        using var log = new FakeWorkerRequestLog(audit.Path);
        using var f = await NetworkGuardedWriteFixture.CreateAsync(
            audit,
            "network-qualified-legacy",
            mode
        );
        var result = await f.RunAsync(dryRun, NetworkGuardedWriteFixture.Delete());
        Assert.Equal(dryRun ? "preview" : "applied", result.Phase);
        if (dryRun)
            Assert.Contains(
                result.Guards,
                guard => guard.Id == "network_state_unverifiable" && guard.Severity == "block"
            );
        else
            Assert.Empty(result.Guards);
        Assert.Equal(!dryRun, log.Methods().Contains("delete_subnet"));
    }

    [Theory]
    [InlineData("subnet")]
    [InlineData("node")]
    [InlineData("device")]
    [InlineData("owner")]
    [InlineData("root")]
    public async Task LateUnreadableCandidate_IsNotReadBackAfterDeletion(string kind)
    {
        var scenario = "network-qualified-late-" + kind;
        using var audit = new TempAuditDirectory();
        using var log = new FakeWorkerRequestLog(audit.Path);
        using var f = await NetworkGuardedWriteFixture.CreateAsync(audit, scenario);
        var result = await f.RunAsync(false, NetworkGuardedWriteFixture.Delete());
        Assert.Equal("applied", result.Phase);
        Assert.True(result.Success);
        Assert.Equal("succeeded", result.Batch!.Operations[0].Status);
        Assert.Single(log.Methods(), m => m == "delete_subnet");
    }

    [Fact]
    public async Task LateUnreadableSubnet_IsNotReadBackAfterDeletion()
    {
        const string scenario = "network-guarded-late-unreadable-subnet";
        using var audit = new TempAuditDirectory();
        using var log = new FakeWorkerRequestLog(audit.Path);
        using var f = await NetworkGuardedWriteFixture.CreateAsync(audit, scenario);
        var result = await f.RunAsync(false, NetworkGuardedWriteFixture.Delete());
        Assert.Equal("applied", result.Phase);
        Assert.True(result.Success);
        Assert.Single(log.Methods(), m => m == "delete_subnet");
    }

    [Fact]
    public async Task LateUnreadableSubnet_DoesNotAddAttributeReadBack()
    {
        const string scenario = "network-guarded-late-unreadable-attribute";
        using var audit = new TempAuditDirectory();
        using var log = new FakeWorkerRequestLog(audit.Path);
        using var f = await NetworkGuardedWriteFixture.CreateAsync(audit, scenario);
        var result = await f.RunAsync(
            false,
            new NetworkOperationRequest
            {
                OperationId = "create",
                Operation = "create_subnet",
                Subnet = new()
                {
                    Name = "PB",
                    NetworkType = "Profibus",
                    HighestAddress = 31,
                    TransmissionSpeed = "Baud187500",
                },
            }
        );
        Assert.Equal("succeeded", result.Batch!.Operations[0].Status);
        Assert.Equal("trusted", result.Verification!.Operations[0].Check);
        Assert.Single(log.Methods(), m => m == "create_subnet");
    }

    [Theory]
    [InlineData("number")]
    [InlineData("subnet")]
    public async Task LateUnreadableIoNamespace_IsNotReadBackAfterCompletion(string kind)
    {
        var scenario = "network-guarded-late-io-" + kind;
        using var audit = new TempAuditDirectory();
        using var log = new FakeWorkerRequestLog(audit.Path);
        using var f = await NetworkGuardedWriteFixture.CreateAsync(audit, scenario);
        var operation = NetworkGuardedWriteFixture.Configure("connect", connect: true);
        operation.Changes = new()
        {
            Subnet = new() { SubnetId = "subnet-1" },
            IoSystem = new() { SubnetId = "subnet-1", Number = 1 },
        };
        var result = await f.RunAsync(false, operation);
        Assert.Equal("applied", result.Phase);
        Assert.True(result.Success);
        Assert.Equal("succeeded", result.Batch!.Operations[0].Status);
        Assert.Equal("trusted", result.Verification!.Operations[0].Check);
        Assert.Single(log.Methods(), m => m == "configure_network_device");
    }

    [Fact]
    public async Task QualifiedLateMissingDiscovery_IsNotReReadBetweenDispatches()
    {
        const string scenario = "network-qualified-final-missing-discovery";
        using var audit = new TempAuditDirectory();
        using var log = new FakeWorkerRequestLog(audit.Path);
        using var f = await NetworkGuardedWriteFixture.CreateAsync(audit, scenario);
        var result = await f.RunAsync(
            false,
            Configure(32768, "192.168.12.7", "first"),
            Configure(33024, "192.168.13.8", "second"),
            Configure(32768, "192.168.12.9", "third")
        );
        Assert.True(result.Success);
        Assert.All(result.Batch!.Operations, item => Assert.Equal("succeeded", item.Status));
        Assert.Equal(
            new[] { "superseded", "trusted", "trusted" },
            result.Verification!.Operations.Select(item => item.Check)
        );
        Assert.Equal(3, log.Methods().Count(m => m == "configure_network_device"));
        Assert.DoesNotContain("read_hardware_config", log.Methods());
        var final = (await NetworkWritePlanner.ReadCurrentStateAsync(f.Client)).State!;
        var nodes = final
            .Devices[0]
            .Items[0]
            .Items.SelectMany(i => i.NetworkInterfaces)
            .SelectMany(i => i.Nodes)
            .ToArray();
        Assert.Equal("192.168.12.9", nodes[0].IpAddress);
        Assert.Equal("192.168.13.8", nodes[1].IpAddress);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EachGuardedStep_PreservesOtherE1(bool reverse)
    {
        const string scenario = "network-qualified-read";
        using var audit = new TempAuditDirectory();
        using var f = await NetworkGuardedWriteFixture.CreateAsync(audit, scenario);
        var x1 = Configure(32768, "192.168.12.7", "x1");
        var x2 = Configure(33024, "192.168.13.8", "x2");
        Assert.True((await f.RunAsync(false, reverse ? x2 : x1)).Success);
        var first = (await NetworkWritePlanner.ReadCurrentStateAsync(f.Client)).State!;
        var nodes = first
            .Devices[0]
            .Items[0]
            .Items.SelectMany(i => i.NetworkInterfaces)
            .SelectMany(i => i.Nodes)
            .ToArray();
        Assert.Equal(reverse ? "192.168.12.2" : "192.168.12.7", nodes[0].IpAddress);
        Assert.Equal(reverse ? "192.168.13.8" : "192.168.13.20", nodes[1].IpAddress);
        Assert.True((await f.RunAsync(false, reverse ? x1 : x2)).Success);
        var final = (await NetworkWritePlanner.ReadCurrentStateAsync(f.Client)).State!;
        nodes = final
            .Devices[0]
            .Items[0]
            .Items.SelectMany(i => i.NetworkInterfaces)
            .SelectMany(i => i.Nodes)
            .ToArray();
        Assert.Equal("192.168.12.7", nodes[0].IpAddress);
        Assert.Equal("192.168.13.8", nodes[1].IpAddress);
    }

    [Theory]
    [InlineData("binding")]
    [InlineData("interface")]
    public async Task QualifiedLateConstraintDegradation_DoesNotReadBackOrReplay(string kind)
    {
        var scenario = "network-qualified-final-" + kind + "-drift";
        using var audit = new TempAuditDirectory();
        using var log = new FakeWorkerRequestLog(audit.Path);
        using var f = await NetworkGuardedWriteFixture.CreateAsync(audit, scenario);
        var operation = Configure(32768, "192.168.12.7", "x1");
        operation.Target!.InterfaceName = "PROFINET interface_1";
        var result = await f.RunAsync(false, operation);
        Assert.Equal("applied", result.Phase);
        Assert.True(result.Success);
        Assert.Equal("succeeded", result.Batch!.Operations[0].Status);
        var immediate = Assert.Single(result.Verification!.Operations);
        Assert.Equal("trusted", immediate.Check);
        Assert.Single(log.Methods(), m => m == "configure_network_device");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RepeatedSetting_OptionalConstraintsDoNotChangeObjectIdentity(bool omitLater)
    {
        const string scenario = "network-qualified-final-repeat-interface-drift";
        using var audit = new TempAuditDirectory();
        using var log = new FakeWorkerRequestLog(audit.Path);
        using var f = await NetworkGuardedWriteFixture.CreateAsync(audit, scenario);
        var first = Configure(32768, "192.168.12.7", "first");
        var second = Configure(32768, "192.168.12.8", "second");
        if (omitLater)
            first.Target!.InterfaceName = "PROFINET interface_1";
        else
            second.Target!.InterfaceName = "PROFINET interface_1";
        var result = await f.RunAsync(false, first, second);
        Assert.All(
            result.Batch!.Operations,
            operation => Assert.Equal("succeeded", operation.Status)
        );
        Assert.Equal(
            new[] { "superseded", "trusted" },
            result.Verification!.Operations.Select(o => o.Check)
        );
        Assert.True(result.Success);
        Assert.Equal(2, log.Methods().Count(m => m == "configure_network_device"));
    }

    [Fact]
    public async Task FinalOptionalDiagnostic_DoesNotFailVerifiedWrite()
    {
        using var audit = new TempAuditDirectory();
        using var f = await NetworkGuardedWriteFixture.CreateAsync(audit, "network-qualified-read");
        var r = await f.RunAsync(false, Configure(32768, "192.168.12.7", "x1"));
        Assert.True(r.Success);
    }
}
