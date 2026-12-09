using Siemens.Engineering;
using Siemens.Engineering.HW;
using Siemens.Engineering.HW.Features;
using TiaMcpServer.Contracts.Network;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OpennessWorker.Openness.Network;
using TiaMcpServer.OpennessWorker.Worker;
using Xunit;

namespace TiaMcpServer.Tests.Network;

public sealed class NetworkDirectWorkerExecutionTests
{
    [Theory]
    [InlineData("subnet-A", null, WorkerFailureCategories.TargetNotFound)]
    [InlineData("subnet-a", "subnet-a", WorkerFailureCategories.TargetAmbiguous)]
    [InlineData("subnet-a", "", WorkerFailureCategories.WorkerOperationFailed)]
    public void Delete_InitialSelectionRefusesBeforeTransaction(
        string requestedId,
        string? competitorId,
        string category
    )
    {
        using var scope = NetworkWriteExecutionScope.Begin("delete_subnet");
        var (portal, project, subnet) = SubnetFixture();
        if (competitorId is not null)
            project.Subnets.Items.Add(new Subnet { SubnetId = competitorId });

        var exception = Assert.Throws<WorkerOperationException>(() =>
            SubnetLifecycleService.Delete(portal, project, requestedId)
        );

        Assert.Equal(category, exception.FailureCategory);
        Assert.Empty(portal.ExclusiveAccessCalls);
        Assert.Equal(0, subnet.DeleteCalls);
        Assert.Equal(NetworkWriteExecutionInfo.None, scope.Snapshot()!.MutationState);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("replacement")]
    [InlineData("ambiguous")]
    [InlineData("unreadable")]
    [InlineData("differentSupportedType")]
    public void Delete_TransactionLocalDriftRefusesBeforeNativeDelete(string drift)
    {
        using var scope = NetworkWriteExecutionScope.Begin("delete_subnet");
        var (portal, project, subnet) = SubnetFixture();
        var other = new Subnet { Name = "Other", SubnetId = "subnet-a" };
        portal.TransactionAction = _ =>
        {
            if (drift is "missing" or "replacement")
                project.Subnets.Items.Remove(subnet);
            if (drift is "replacement" or "ambiguous")
                project.Subnets.Items.Add(other);
            if (drift == "unreadable")
                project.Subnets.Items.Add(new Subnet { SubnetId = null });
            if (drift == "differentSupportedType")
                subnet.NetType = NetType.Profibus;
        };

        var exception = Assert.Throws<WorkerOperationException>(() =>
            SubnetLifecycleService.Delete(portal, project, "subnet-a")
        );

        Assert.Equal(WorkerFailureCategories.PostconditionFailed, exception.FailureCategory);
        Assert.Equal(0, subnet.DeleteCalls + other.DeleteCalls);
        Assert.False(Assert.Single(portal.Transactions).CommitRequested);
        Assert.Equal(NetworkWriteExecutionInfo.None, scope.Snapshot()!.MutationState);
    }

    [Fact]
    public void Delete_RepeatCallsObserveRemovalAndNeverCallNativeDeleteTwice()
    {
        var (portal, project, subnet) = SubnetFixture();
        subnet.DeleteAction = () => project.Subnets.Items.Remove(subnet);
        using (var scope = NetworkWriteExecutionScope.Begin("delete_subnet"))
        {
            var result = SubnetLifecycleService.Delete(portal, project, "subnet-a");
            Assert.Equal("subnet-a", result.SubnetId);
            Assert.Equal("Original", result.Name);
            Assert.Equal(NetworkWriteExecutionInfo.Possible, scope.Snapshot()!.MutationState);
            Assert.Equal("subnet-a", scope.Snapshot()!.Target!.SubnetId);
        }

        using (var scope = NetworkWriteExecutionScope.Begin("delete_subnet"))
        {
            var error = Assert.Throws<WorkerOperationException>(() =>
                SubnetLifecycleService.Delete(portal, project, "subnet-a")
            );
            Assert.Equal(WorkerFailureCategories.TargetNotFound, error.FailureCategory);
            Assert.Equal(NetworkWriteExecutionInfo.None, scope.Snapshot()!.MutationState);
            Assert.Null(scope.Snapshot()!.Target);
        }
        Assert.Equal(1, subnet.DeleteCalls);
        Assert.True(Assert.Single(portal.Transactions).Committed);
    }

    [Fact]
    public void Create_RecordsReturnedSubnetBeforeLaterNativeFailure()
    {
        using var scope = NetworkWriteExecutionScope.Begin("create_subnet");
        var (portal, project, _) = SubnetFixture();
        var error = new EngineeringTargetInvocationException("HighestAddress rejected");
        project.Subnets.CreateAction = (_, _) =>
        {
            Assert.Equal(NetworkWriteExecutionInfo.Possible, scope.Snapshot()!.MutationState);
            Assert.Null(scope.Snapshot()!.Target);
            return new Subnet { SubnetId = "created-native-id", SetAttributeFailure = error };
        };

        Assert.Same(
            error,
            Assert.Throws<EngineeringTargetInvocationException>(() =>
                SubnetLifecycleService.Create(
                    portal,
                    project,
                    "New",
                    SubnetLifecycleContract.Profibus,
                    20,
                    null
                )
            )
        );
        Assert.Equal(NetworkWriteExecutionInfo.Possible, scope.Snapshot()!.MutationState);
        Assert.Equal("created-native-id", scope.Snapshot()!.Target!.SubnetId);
        Assert.False(Assert.Single(portal.Transactions).CommitRequested);
    }

    [Fact]
    public void Configure_AdjacentMissingNodeRefusesBeforeAnySetter()
    {
        using var scope = NetworkWriteExecutionScope.Begin("configure_network_device");
        var (project, _, networkInterface, node, selector) = NodeFixture();
        var reads = 0;
        node.ReadNodeId = () => ++reads == 1 ? "E1" : "changed";

        var exception = Assert.Throws<WorkerOperationException>(() => Configure(project, selector));

        Assert.Equal(WorkerFailureCategories.PostconditionFailed, exception.FailureCategory);
        Assert.Empty(node.Attributes);
        Assert.Equal(2, reads);
        Assert.Same(node, Assert.Single(networkInterface.Nodes));
        Assert.Equal(NetworkWriteExecutionInfo.None, scope.Snapshot()!.MutationState);
    }

    [Fact]
    public void Configure_QualifiedPathSelectsOneOfDuplicateRawIds()
    {
        using var scope = NetworkWriteExecutionScope.Begin("configure_network_device");
        var (project, device, _, node, selector) = NodeFixture();
        var (_, otherNode) = AddInterface(device, "X2", 2);
        var bare = new NetworkObjectSelectorInfo { DeviceName = "station", NodeId = "E1" };

        var failure = Assert.Throws<WorkerOperationException>(() => Configure(project, bare));
        Assert.Equal(WorkerFailureCategories.TargetAmbiguous, failure.FailureCategory);
        Assert.Equal(NetworkWriteExecutionInfo.None, scope.Snapshot()!.MutationState);

        var result = Configure(project, selector);
        Assert.Equal("station", result.DeviceName);
        Assert.Equal("Station", scope.Snapshot()!.Target!.DeviceName);
        Assert.Equal("X1", Assert.Single(scope.Snapshot()!.Target!.InterfacePath!).Name);
        Assert.Equal("10.0.0.4", node.Attributes[NetworkSettingKeys.Address]);
        Assert.Empty(otherNode.Attributes);
    }

    [Theory]
    [InlineData("deviceCaseCollision", WorkerFailureCategories.TargetAmbiguous)]
    [InlineData("unreadableDevice", WorkerFailureCategories.TargetEvidenceMismatch)]
    [InlineData("nodeCaseMismatch", WorkerFailureCategories.TargetNotFound)]
    public void Configure_InvalidInitialIdentityRefusesBeforeAnySetter(
        string condition,
        string category
    )
    {
        using var scope = NetworkWriteExecutionScope.Begin("configure_network_device");
        var (project, _, _, node, selector) = NodeFixture();
        if (condition == "deviceCaseCollision")
            project.Devices.Items.Add(new Device { Name = "station" });
        if (condition == "unreadableDevice")
            project.Devices.Items.Add(new Device { Name = "" });
        if (condition == "nodeCaseMismatch")
            selector.NodeId = "e1";

        var error = Assert.Throws<WorkerOperationException>(() => Configure(project, selector));

        Assert.Equal(category, error.FailureCategory);
        Assert.Empty(node.Attributes);
        Assert.Equal(NetworkWriteExecutionInfo.None, scope.Snapshot()!.MutationState);
    }

    [Fact]
    public void Configure_MissingIoConnectorRefusesBeforeAnyScalarSetting()
    {
        using var scope = NetworkWriteExecutionScope.Begin("configure_network_device");
        var (project, _, networkInterface, node, selector) = NodeFixture();
        var subnet = new Subnet { SubnetId = "s1" };
        subnet.IoSystems.Items.Add(new IoSystem { Number = 2 });
        project.Subnets.Items.Add(subnet);

        var error = Assert.Throws<WorkerOperationException>(() =>
            NetworkDeviceConfigurator.Configure(
                project,
                selector,
                "10.0.0.4",
                null,
                null,
                null,
                "s1",
                "s1",
                2
            )
        );

        Assert.Empty(networkInterface.IoConnectors);
        Assert.Equal(WorkerFailureCategories.TargetNotFound, error.FailureCategory);
        Assert.Empty(node.Attributes);
        Assert.Equal(NetworkWriteExecutionInfo.None, scope.Snapshot()!.MutationState);
    }

    [Fact]
    public void Configure_DuplicateAddressReachesNativeSetterAndLinksExactIoSystem()
    {
        using var scope = NetworkWriteExecutionScope.Begin("configure_network_device");
        var (project, device, networkInterface, node, selector) = NodeFixture();
        var (_, otherNode) = AddInterface(device, "X2", 2);
        otherNode.Attributes.Add(NetworkSettingKeys.Address, "10.0.0.4");
        var otherSubnet = new Subnet { SubnetId = "s2" };
        otherSubnet.IoSystems.Items.Add(new IoSystem { Number = 2 });
        project.Subnets.Items.Add(otherSubnet);
        var subnet = new Subnet { SubnetId = "s1" };
        var ioSystem = new IoSystem { Number = 2 };
        subnet.IoSystems.Items.Add(ioSystem);
        project.Subnets.Items.Add(subnet);
        var connector = new IoConnector();
        networkInterface.IoConnectors.Items.Add(connector);
        node.ConnectSubnet = observed => Assert.Same(subnet, observed);

        var result = NetworkDeviceConfigurator.Configure(
            project,
            selector,
            "10.0.0.4",
            null,
            null,
            null,
            "s1",
            "s1",
            2
        );

        Assert.Equal(
            otherNode.Attributes[NetworkSettingKeys.Address],
            node.Attributes[NetworkSettingKeys.Address]
        );
        Assert.Equal("10.0.0.4", result.AppliedSettings[NetworkSettingKeys.Address]);
        Assert.Equal("2", result.AppliedSettings[NetworkSettingKeys.IoSystem]);
        Assert.Same(ioSystem, connector.ConnectedIoSystem);
        Assert.Equal(NetworkWriteExecutionInfo.Possible, scope.Snapshot()!.MutationState);
    }

    [Fact]
    public void Configure_UnexpectedDisposalAfterScalarWritesCarriesPossibleIdentityAndPartialOutcome()
    {
        using var scope = NetworkWriteExecutionScope.Begin("configure_network_device");
        var (project, _, _, node, selector) = NodeFixture();
        var subnet = new Subnet { SubnetId = "s1", NetType = NetType.Profibus };
        project.Subnets.Items.Add(subnet);
        var attempts = new List<string>();
        var revision = 0L;
        node.BeforeSetAttribute = name =>
        {
            Assert.Equal(NetworkWriteExecutionInfo.Possible, scope.Snapshot()!.MutationState);
            attempts.Add(name);
        };
        node.ConnectSubnet = observed =>
        {
            Assert.Same(subnet, observed);
            attempts.Add("ConnectToSubnet");
            revision++;
            throw new EngineeringObjectDisposedException("current Portal lost");
        };

        var response = WorkerExecution.Execute(
            () =>
            {
                NetworkDeviceConfigurator.Configure(
                    project,
                    selector,
                    "10.0.0.4",
                    "255.255.255.0",
                    "pn",
                    false,
                    "s1",
                    null,
                    null
                );
                return new WorkerResponse { Success = true };
            },
            () => revision,
            mutates: true
        );

        Assert.False(response.Success);
        Assert.Equal(WorkerFailureCategories.PortalLost, response.FailureCategory);
        Assert.Null(response.EngineeringError);
        var outcome = Assert.IsType<ConfigureNetworkDeviceResultInfo>(
            response.ConfigureNetworkDeviceOutcome
        );
        Assert.Equal("station", outcome.DeviceName);
        Assert.Equal("10.0.0.4", outcome.AppliedSettings[NetworkSettingKeys.Address]);
        Assert.DoesNotContain(NetworkSettingKeys.Subnet, outcome.AppliedSettings.Keys);
        Assert.Equal(
            new[]
            {
                NetworkSettingKeys.Address,
                NetworkSettingKeys.SubnetMask,
                NetworkSettingKeys.PnDeviceNameAutoGeneration,
                NetworkSettingKeys.PnDeviceName,
                "ConnectToSubnet",
            },
            attempts
        );
        var evidence = scope.Snapshot()!;
        Assert.Equal(NetworkWriteExecutionInfo.Possible, evidence.MutationState);
        Assert.Equal("E1", evidence.Target!.NodeId);
        Assert.Equal(1, Assert.Single(evidence.Target.InterfacePath!).PositionNumber);
    }

    [Fact]
    public void Configure_ConflictingDependencySubnetsAreRejectedBeforeProjectActivity()
    {
        var request = new WorkerRequest
        {
            DeviceName = "Station",
            NodeId = "E1",
            SubnetId = "S1",
            IoSystemSubnetId = "s1",
            IoSystemNumber = 1,
        };

        var error = Assert.Throws<WorkerOperationException>(() =>
            NetworkConfigurationTargetBinding.Resolve(request)
        );

        Assert.Equal(WorkerFailureCategories.ValidationError, error.FailureCategory);
    }

    private static ConfigureNetworkDeviceResultInfo Configure(
        ProjectBase project,
        NetworkObjectSelectorInfo selector
    ) =>
        NetworkDeviceConfigurator.Configure(
            project,
            selector,
            "10.0.0.4",
            null,
            null,
            null,
            null,
            null,
            null
        );

    private static (
        TiaPortal Portal,
        Siemens.Engineering.Project Project,
        Subnet Subnet
    ) SubnetFixture()
    {
        var project = new Siemens.Engineering.Project();
        var subnet = new Subnet { Name = "Original", SubnetId = "subnet-a" };
        project.Subnets.Items.Add(subnet);
        return (new TiaPortal(), project, subnet);
    }

    private static (
        Siemens.Engineering.Project Project,
        Device Device,
        NetworkInterface Interface,
        Node Node,
        NetworkObjectSelectorInfo Selector
    ) NodeFixture()
    {
        var project = new Siemens.Engineering.Project();
        var device = new Device { Name = "Station" };
        project.Devices.Items.Add(device);
        var (networkInterface, node) = AddInterface(device, "X1", 1);
        var selector = NetworkSelectorFactory.QualifiedNode(
            "station",
            "E1",
            new[]
            {
                new NetworkInterfacePathSegmentInfo { Name = "X1", PositionNumber = 1 },
            }
        );
        return (project, device, networkInterface, node, selector);
    }

    private static (NetworkInterface Interface, Node Node) AddInterface(
        Device device,
        string name,
        int position
    )
    {
        var networkInterface = new NetworkInterface { Name = name };
        var node = new Node { NodeId = "E1", Name = "Port" };
        networkInterface.Nodes.Items.Add(node);
        device.DeviceItems.Items.Add(
            new DeviceItem
            {
                Name = name,
                PositionNumber = position,
                NetworkInterface = networkInterface,
            }
        );
        return (networkInterface, node);
    }
}
