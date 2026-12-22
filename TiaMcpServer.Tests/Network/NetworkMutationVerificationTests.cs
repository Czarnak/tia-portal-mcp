using TiaMcpServer.Contracts.Json;
using TiaMcpServer.Contracts.Network;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.Network;
using TiaMcpServer.OpennessWorker.Openness.Network;
using TiaMcpServer.Worker;
using Xunit;

namespace TiaMcpServer.Tests.Network;

public class NetworkMutationVerificationTests
{
    [Theory]
    [InlineData(1, false, "worker_operation_failed")]
    [InlineData(0, false, "worker_operation_failed")]
    [InlineData(1, true, null)]
    [InlineData(0, true, "target_not_found")]
    [InlineData(2, true, "target_ambiguous")]
    public void SelectionCertainty_UnknownCandidateDeniesEvenWithOneVisibleMatch(
        int count,
        bool complete,
        string? expected
    )
    {
        Assert.Equal(expected, NetworkPostconditionChecks.ClassifySelection(count, complete));
    }

    [Theory]
    [InlineData("device")]
    [InlineData("node")]
    public void WorkerTopLevelIdentityConflict_IsRejected(string identity)
    {
        var request = new WorkerRequest
        {
            DeviceName = "Station",
            NodeId = "E1",
            NetworkObjectTarget = new()
            {
                Kind = "node",
                DeviceName = identity == "device" ? "Other" : "Station",
                NodeId = identity == "node" ? "e1" : "E1",
            },
        };
        var error = Assert.Throws<TiaMcpServer.OpennessWorker.Worker.WorkerOperationException>(() =>
            TiaMcpServer.OpennessWorker.Openness.Network.NetworkConfigurationTargetBinding.Resolve(
                request
            )
        );
        Assert.Equal(WorkerFailureCategories.ValidationError, error.FailureCategory);
    }

    [Fact]
    public void WorkerTargetBinding_ClonesConstraintsAndAcceptsDeviceCasing()
    {
        var request = new WorkerRequest
        {
            DeviceName = "station",
            NodeId = "E1",
            NetworkObjectTarget = new()
            {
                Kind = "node",
                DeviceName = "Station",
                NodeId = "E1",
                NodeIndex = 0,
                InterfaceName = "X1",
                InterfacePath = new()
                {
                    new()
                    {
                        Name = "X1",
                        PositionNumber = 32768,
                        TypeIdentifier = "type",
                    },
                },
            },
        };
        var target =
            TiaMcpServer.OpennessWorker.Openness.Network.NetworkConfigurationTargetBinding.Resolve(
                request
            );
        request.NetworkObjectTarget.InterfacePath![0].PositionNumber = 33024;
        Assert.Equal(32768, target.InterfacePath![0].PositionNumber);
        Assert.Equal("X1", target.InterfaceName);
        Assert.Equal(0, target.NodeIndex);
    }

    private static NetworkOperationRequest Configure() =>
        new()
        {
            OperationId = "configure",
            Operation = "configure_network_device",
            Target = new() { DeviceName = "PLC_1", NodeId = "node-1" },
            Changes = new() { IpAddress = "192.168.0.10", PnDeviceName = "new-name" },
        };

    [Fact]
    public void RejectedConfigure_ProjectsOutcomeAsResultAndTypedFailure()
    {
        var outcome = new ConfigureNetworkDeviceResultInfo
        {
            DeviceName = "PLC_1",
            AppliedSettings = new() { ["Address"] = "192.168.0.10" },
        };
        var item = NetworkPayloadContract.Project(
            Configure(),
            WorkerCallResult.Fail("engineering_rejected", "scripted") with
            {
                ConfigureNetworkDeviceOutcome = outcome,
            }
        );
        Assert.Equal("failed", item.Status);
        Assert.Equal("engineering_rejected", item.Failure!.Category);
        Assert.Equal(
            "192.168.0.10",
            item.Result!.Value.GetProperty("appliedSettings").GetProperty("Address").GetString()
        );
        Assert.False(item.Result.Value.TryGetProperty("verification", out _));
    }

    [Fact]
    public void RejectedConfigureOutcome_ContradictingRequest_IsProtocolError()
    {
        var item = NetworkPayloadContract.Project(
            Configure(),
            WorkerCallResult.Fail("engineering_rejected", "scripted") with
            {
                ConfigureNetworkDeviceOutcome = new()
                {
                    DeviceName = "PLC_1",
                    AppliedSettings = new() { ["SubnetMask"] = "255.0.0.0" },
                },
            }
        );
        Assert.Equal("protocol_error", item.Failure!.Category);
        Assert.Null(item.Result);
        Assert.DoesNotContain("255.0.0.0", item.Failure.Message);
        Assert.Equal(
            "The worker outcome for 'configure_network_device' did not match its declared result contract and was rejected.",
            item.Failure.Message
        );
    }

    [Fact]
    public void RejectedConfigure_WithoutOutcome_HasNullResult()
    {
        var item = NetworkPayloadContract.Project(
            Configure(),
            WorkerCallResult.Fail("engineering_rejected", "scripted")
        );
        Assert.Equal("engineering_rejected", item.Failure!.Category);
        Assert.Null(item.Result);
    }

    [Theory]
    [InlineData("PLC_1_1", "succeeded")]
    [InlineData("", "failed")]
    public void AddedDevice_AcceptsReportedNonblankIdentity(string name, string status)
    {
        var request = new NetworkOperationRequest
        {
            OperationId = "add",
            Operation = "add_network_device",
            DeviceName = "PLC_1",
            TypeIdentifier = "type",
        };
        var item = NetworkPayloadContract.Project(
            request,
            WorkerCallResult.Ok(
                WorkerJson.SerializePayload(
                    new AddDeviceResultInfo
                    {
                        DeviceName = name,
                        RootItemName = "CPU",
                        TypeIdentifier = "type",
                    }
                )
            )
        );
        Assert.Equal(status, item.Status);
        if (status == "succeeded")
            Assert.Equal(name, item.Result!.Value.GetProperty("deviceName").GetString());
        else
            Assert.Equal("protocol_error", item.Failure!.Category);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ConfigureSuccess_WithPartialOrEmptyAppliedSubset_IsSucceeded(bool applied)
    {
        var item = NetworkPayloadContract.Project(
            Configure(),
            WorkerCallResult.Ok(
                WorkerJson.SerializePayload(
                    new ConfigureNetworkDeviceResultInfo
                    {
                        DeviceName = "PLC_1",
                        AppliedSettings = applied ? new() { ["Address"] = "192.168.0.10" } : new(),
                    }
                )
            )
        );
        Assert.Equal("succeeded", item.Status);
    }

    [Theory]
    [InlineData("subnet-1", "succeeded")]
    [InlineData("subnet-2", "failed")]
    public void SubnetResult_RequiresMatchingResolvedIdentity(string requestedId, string status)
    {
        var operation = new NetworkOperationRequest
        {
            OperationId = "update",
            Operation = "update_subnet",
            Target = new() { SubnetId = requestedId },
        };
        var item = NetworkPayloadContract.Project(
            operation,
            WorkerCallResult.Ok(
                WorkerJson.SerializePayload(
                    new SubnetLifecycleResultInfo { SubnetId = "subnet-1", Name = "PN/IE" }
                )
            )
        );
        Assert.Equal(status, item.Status);
        if (status == "failed")
            Assert.Equal("protocol_error", item.Failure!.Category);
    }

    [Fact]
    public void QualifiedKey_IgnoresOptionalEvidenceButPreservesOrdinalOwnerAndNodeIdentity()
    {
        Assert.Equal(Key("PLC_1", "E1", "CPU/Owner"), Key("plc_1", "E1", "CPU/Owner", "Optional"));
        Assert.NotEqual(Key("PLC_1", "E1", "CPU/Owner"), Key("PLC_1", "e1", "CPU/Owner"));
        Assert.NotEqual(Key("PLC_1", "E1", "CPU/Owner"), Key("PLC_1", "E1", "cpu/Owner"));

        static string Key(string device, string id, string owner, string? type = null)
        {
            var operation = Configure();
            operation.Target = new() { DeviceName = device, NodeId = id };
            var ledger = new NetworkExecutionLedger();
            ledger.Record(operation, ConfigureSuccess(device, id, owner, type));
            return Assert.Single(ledger.ObjectKeys(operation, false));
        }
    }

    [Fact]
    public void MalformedSentEvidence_CanSupersedeOnlyNodesMatchingTheSuppliedOwner()
    {
        var left = Configure();
        left.OperationId = "left";
        var right = Configure();
        right.OperationId = "right";
        var later = Configure();
        later.OperationId = "later";
        later.Target!.InterfacePath = [new() { Name = "Left", PositionNumber = 32768 }];
        var ledger = new NetworkExecutionLedger();
        ledger.Record(left, ConfigureSuccess("PLC_1", "node-1", "Left"));
        ledger.Record(right, ConfigureSuccess("PLC_1", "node-1", "Right"));

        var malformed = ConfigureSuccess("PLC_1", "node-1", "Right") with
        {
            DispatchState = WorkerDispatchState.Sent,
        };
        var rejected = NetworkWriteExecutionContract.Normalize(later, malformed);
        ledger.Record(later, rejected);

        Assert.Equal(WorkerFailureCategories.ProtocolError, rejected.FailureCategory);
        Assert.Null(rejected.NetworkWriteExecution!.Target);
        Assert.True(ledger.MayHaveChanged(later.OperationId));
        var possibleKey = Assert.Single(ledger.ObjectKeys(later, true));
        Assert.Equal(Assert.Single(ledger.ObjectKeys(left, false)), possibleKey);
        Assert.NotEqual(Assert.Single(ledger.ObjectKeys(right, false)), possibleKey);
    }

    [Fact]
    public void NodeKey_ExtendsItsDeviceKey_SoALaterDeviceChangeSupersedesIt()
    {
        var configure = Configure();
        var add = new NetworkOperationRequest
        {
            OperationId = "add",
            Operation = "add_network_device",
            DeviceName = "PLC_1",
            TypeIdentifier = "OrderNumber:TEST",
        };
        var ledger = new NetworkExecutionLedger();
        ledger.Record(configure, ConfigureSuccess("PLC_1", "node-1", "Owner"));
        ledger.Record(
            add,
            WorkerCallResult.Fail(
                WorkerFailureCategories.EngineeringRejected,
                "Scripted refusal"
            ) with
            {
                DispatchState = WorkerDispatchState.Sent,
                NetworkWriteExecution = new()
                {
                    MutationState = NetworkWriteExecutionInfo.Possible,
                    Target = new()
                    {
                        Kind = NetworkWriteExecutionTargetInfo.Device,
                        DeviceName = "plc_1",
                    },
                },
            }
        );

        // TrustedWriteVerifier supersedes an own key equal to, or nested under, a later key.
        var deviceKey = Assert.Single(ledger.ObjectKeys(add, true));
        Assert.StartsWith(
            deviceKey + "\n",
            Assert.Single(ledger.ObjectKeys(configure, false)),
            StringComparison.Ordinal
        );
        Assert.DoesNotContain("\n", deviceKey, StringComparison.Ordinal);
    }

    [Fact]
    public void ConnectingConfigure_OwnKeysIncludeTheConnectedSubnet()
    {
        var connect = Configure();
        connect.Changes = new() { Subnet = new() { SubnetId = "subnet-1" } };
        var delete = new NetworkOperationRequest
        {
            OperationId = "delete",
            Operation = "delete_subnet",
            Target = new() { Kind = "subnet", SubnetId = "subnet-1" },
        };
        var ledger = new NetworkExecutionLedger();
        ledger.Record(connect, ConfigureSuccess("PLC_1", "node-1", "Owner"));
        ledger.Record(
            delete,
            WorkerCallResult.Ok("{}") with
            {
                NetworkWriteExecution = new()
                {
                    MutationState = NetworkWriteExecutionInfo.Possible,
                    Target = new()
                    {
                        Kind = NetworkWriteExecutionTargetInfo.Subnet,
                        SubnetId = "subnet-1",
                    },
                },
            }
        );

        Assert.Contains(
            Assert.Single(ledger.ObjectKeys(delete, true)),
            ledger.ObjectKeys(connect, false)
        );
        // As a later item the connection does not supersede earlier subnet edits.
        Assert.Single(ledger.ObjectKeys(connect, true));
    }

    [Fact]
    public void AddedDeviceWithUnreadableName_IsKeyedByItsRequestedName()
    {
        var configure = Configure();
        var add = AddDevice("add", "PLC_1");
        var unreadable = NetworkWriteExecutionContract.Normalize(add, AddWithoutTarget("PLC_1"));
        var ledger = new NetworkExecutionLedger();
        ledger.Record(configure, ConfigureSuccess("plc_1", "node-1", "Owner"));
        ledger.Record(add, unreadable);

        Assert.True(unreadable.Success);
        Assert.Null(unreadable.NetworkWriteExecution!.Target);
        var deviceKey = Assert.Single(ledger.ObjectKeys(add, true));
        Assert.Equal(deviceKey, Assert.Single(ledger.ObjectKeys(add, false)));
        Assert.StartsWith(
            deviceKey + "\n",
            Assert.Single(ledger.ObjectKeys(configure, false)),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void FailedAddWithoutObservedDevice_HasNoKey()
    {
        var add = AddDevice("add", "PLC_1");
        var ledger = new NetworkExecutionLedger();
        ledger.Record(
            add,
            WorkerCallResult.Fail(
                WorkerFailureCategories.EngineeringRejected,
                "Scripted refusal"
            ) with
            {
                DispatchState = WorkerDispatchState.Sent,
                NetworkWriteExecution = new()
                {
                    MutationState = NetworkWriteExecutionInfo.Possible,
                },
            }
        );

        Assert.True(ledger.MayHaveChanged(add.OperationId));
        Assert.Empty(ledger.ObjectKeys(add, true));
    }

    private static NetworkOperationRequest AddDevice(string operationId, string deviceName) =>
        new()
        {
            OperationId = operationId,
            Operation = "add_network_device",
            DeviceName = deviceName,
            TypeIdentifier = "OrderNumber:TEST",
        };

    private static WorkerCallResult AddWithoutTarget(string deviceName) =>
        WorkerCallResult.Ok(
            WorkerJson.SerializePayload(
                new AddDeviceResultInfo
                {
                    DeviceName = deviceName,
                    RootItemName = "CPU",
                    TypeIdentifier = "OrderNumber:TEST",
                    Warnings = ["Could not read created device name."],
                }
            )
        ) with
        {
            NetworkWriteExecution = new() { MutationState = NetworkWriteExecutionInfo.Possible },
        };

    private static WorkerCallResult ConfigureSuccess(
        string device,
        string node,
        string owner,
        string? type = null
    ) =>
        WorkerCallResult.Ok(
            WorkerJson.SerializePayload(
                new ConfigureNetworkDeviceResultInfo { DeviceName = device }
            )
        ) with
        {
            NetworkWriteExecution = new()
            {
                MutationState = NetworkWriteExecutionInfo.Possible,
                Target = new()
                {
                    Kind = NetworkWriteExecutionTargetInfo.Node,
                    DeviceName = device,
                    NodeId = node,
                    InterfacePath =
                    [
                        new()
                        {
                            Name = owner,
                            PositionNumber = 32768,
                            TypeIdentifier = type,
                        },
                    ],
                },
            },
        };

    [Theory]
    [InlineData("NotSent", null, false)]
    [InlineData("Sent", NetworkWriteExecutionInfo.None, false)]
    [InlineData("Sent", NetworkWriteExecutionInfo.Possible, true)]
    [InlineData("Sent", null, true)]
    [InlineData("Unknown", null, true)]
    public void FailedWrite_MutationPossibility_UsesDispatchAndEvidence(
        string dispatch,
        string? state,
        bool possible
    )
    {
        var operation = Configure();
        var ledger = new NetworkExecutionLedger();
        ledger.Record(
            operation,
            WorkerCallResult.Fail(WorkerFailureCategories.ProtocolError, "Scripted failure") with
            {
                DispatchState = Enum.Parse<WorkerDispatchState>(dispatch),
                NetworkWriteExecution = state is null ? null : new() { MutationState = state },
            }
        );
        Assert.Equal(possible, ledger.MayHaveChanged(operation.OperationId));
    }
}
