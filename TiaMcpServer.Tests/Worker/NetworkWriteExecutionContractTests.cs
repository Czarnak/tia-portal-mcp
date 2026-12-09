using TiaMcpServer.Contracts.Json;
using TiaMcpServer.Contracts.Network;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.Network;
using TiaMcpServer.Worker;
using Xunit;

namespace TiaMcpServer.Tests.Worker;

public sealed class NetworkWriteExecutionContractTests
{
    [Theory]
    [InlineData("Station", "raw#1", "PN", 3, "type")]
    [InlineData("station", "raw#1", "PN", 3, "type")]
    public void QualifiedConfiguration_MatchingIdentityPreservesCanonicalTargetAndNativeFailure(
        string name,
        string id,
        string segment,
        int position,
        string type
    )
    {
        var original = FailureWithNode(name, id, segment, position, type);
        var normalized = NetworkWriteExecutionContract.Normalize(ConfigureOperation(), original);
        Assert.Same(original, normalized);
        Assert.Equal(name, normalized.NetworkWriteExecution!.Target!.DeviceName);
        Assert.True(NetworkWriteExecutionContract.MayHaveMutated(normalized));
    }

    [Theory]
    [InlineData("OtherStation", "raw#1", "PN", 3, "type")]
    [InlineData("Station", "RAW#1", "PN", 3, "type")]
    [InlineData("Station", "raw#1", "pn", 3, "type")]
    [InlineData("Station", "raw#1", "PN", 4, "type")]
    [InlineData("Station", "raw#1", "PN", 3, "TYPE")]
    [InlineData("Station", "raw#1", "PN", 3, null)]
    public void QualifiedConfiguration_ContradictoryFailureTargetIsRejectedWithoutPublishingItsEvidence(
        string name,
        string id,
        string segment,
        int position,
        string? type
    )
    {
        var original = FailureWithNode(name, id, segment, position, type);
        var normalized = NetworkWriteExecutionContract.Normalize(ConfigureOperation(), original);
        Assert.Equal(WorkerFailureCategories.ProtocolError, normalized.FailureCategory);
        Assert.DoesNotContain("PRIVATE_MARKER", normalized.Error);
        Assert.Null(normalized.NetworkWriteExecution!.Target);
        Assert.Null(normalized.ConfigureNetworkDeviceOutcome);
        Assert.True(NetworkWriteExecutionContract.MayHaveMutated(normalized));
    }

    [Fact]
    public void FailedSubnetMutation_RequiresTheOrdinalRequestedId()
    {
        var operation = new NetworkOperationRequest
        {
            Operation = "delete_subnet",
            Target = new() { Kind = NetworkObjectKinds.Subnet, SubnetId = "sub#1" },
        };
        var result = WorkerCallResult.Fail(
            WorkerFailureCategories.EngineeringRejected,
            "Native refusal"
        ) with
        {
            DispatchState = WorkerDispatchState.Sent,
            NetworkWriteExecution = new()
            {
                Target = new()
                {
                    Kind = NetworkWriteExecutionTargetInfo.Subnet,
                    SubnetId = "SUB#1",
                },
                MutationState = NetworkWriteExecutionInfo.Possible,
            },
        };
        Assert.Equal(
            WorkerFailureCategories.ProtocolError,
            NetworkWriteExecutionContract.Normalize(operation, result).FailureCategory
        );

        result.NetworkWriteExecution!.Target!.SubnetId = "sub#1";
        Assert.Same(result, NetworkWriteExecutionContract.Normalize(operation, result));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(NetworkWriteExecutionInfo.None)]
    [InlineData(NetworkWriteExecutionInfo.Possible)]
    public void SuccessfulExistingTargetWrite_RequiresPossibleAndCanonicalIdentity(string? state)
    {
        var result = WorkerCallResult.Ok("{}") with
        {
            DispatchState = WorkerDispatchState.Sent,
            NetworkWriteExecution = state is null ? null : new() { MutationState = state },
        };
        var normalized = NetworkWriteExecutionContract.Normalize(ConfigureOperation(), result);
        Assert.False(normalized.Success);
        Assert.Equal(WorkerFailureCategories.ProtocolError, normalized.FailureCategory);
        Assert.True(NetworkWriteExecutionContract.MayHaveMutated(normalized));
    }

    [Theory]
    [InlineData("valid")]
    [InlineData("none")]
    [InlineData("no-warning")]
    [InlineData("different-name")]
    public void CreatedDeviceWithoutObservedName_RequiresTheEstablishedFallback(string scenario)
    {
        var operation = new NetworkOperationRequest
        {
            Operation = "add_network_device",
            DeviceName = "Requested",
        };
        var result = WorkerCallResult.Ok(
            WorkerJson.SerializePayload(
                new AddDeviceResultInfo
                {
                    DeviceName = scenario == "different-name" ? "Different" : "Requested",
                    RootItemName = "Module",
                    TypeIdentifier = "catalog",
                    Warnings =
                        scenario == "no-warning"
                            ? new()
                            : new() { "Could not read the created device name." },
                }
            )
        ) with
        {
            DispatchState = WorkerDispatchState.Sent,
            NetworkWriteExecution = new()
            {
                MutationState =
                    scenario == "none"
                        ? NetworkWriteExecutionInfo.None
                        : NetworkWriteExecutionInfo.Possible,
            },
        };
        var normalized = NetworkWriteExecutionContract.Normalize(operation, result);
        Assert.Equal(scenario == "valid", normalized.Success);
        Assert.Null(normalized.NetworkWriteExecution!.Target);
        Assert.True(NetworkWriteExecutionContract.MayHaveMutated(normalized));
    }

    [Theory]
    [InlineData("S1", true)]
    [InlineData("s1", false)]
    public void CreatedSubnet_UsesTheReturnedId(string claimedId, bool success)
    {
        var operation = new NetworkOperationRequest { Operation = "create_subnet" };
        var result = WorkerCallResult.Ok(
            WorkerJson.SerializePayload(
                new SubnetLifecycleResultInfo { SubnetId = "S1", Name = "native" }
            )
        ) with
        {
            DispatchState = WorkerDispatchState.Sent,
            NetworkWriteExecution = new()
            {
                MutationState = NetworkWriteExecutionInfo.Possible,
                Target = new()
                {
                    Kind = NetworkWriteExecutionTargetInfo.Subnet,
                    SubnetId = claimedId,
                },
            },
        };
        Assert.Equal(success, NetworkWriteExecutionContract.Normalize(operation, result).Success);
    }

    [Theory]
    [InlineData("not-sent", false)]
    [InlineData("none", false)]
    [InlineData("missing", true)]
    [InlineData("malformed", true)]
    [InlineData("partial-with-none", true)]
    [InlineData("post-operation", true)]
    public void MutationProvenance_RequiresIndependentNotSentOrValidNoneEvidence(
        string scenario,
        bool mayHaveMutated
    )
    {
        var result = WorkerCallResult.Fail(
            WorkerFailureCategories.WorkerOperationFailed,
            "Unknown"
        ) with
        {
            DispatchState =
                scenario == "not-sent" ? WorkerDispatchState.NotSent : WorkerDispatchState.Unknown,
            IsPostOperationFailure = scenario == "post-operation",
            NetworkWriteExecution = scenario is "not-sent" or "missing"
                ? null
                : new()
                {
                    MutationState =
                        scenario == "malformed" ? "unknown" : NetworkWriteExecutionInfo.None,
                },
            ConfigureNetworkDeviceOutcome =
                scenario != "partial-with-none"
                    ? null
                    : new()
                    {
                        DeviceName = "Station",
                        AppliedSettings = { ["Address"] = "10.0.0.1" },
                    },
        };
        var normalized = NetworkWriteExecutionContract.Normalize(ConfigureOperation(), result);
        Assert.Equal(mayHaveMutated, NetworkWriteExecutionContract.MayHaveMutated(normalized));
        if (scenario is "malformed" or "partial-with-none")
            Assert.Equal(WorkerFailureCategories.ProtocolError, normalized.FailureCategory);
    }

    private static NetworkOperationRequest ConfigureOperation() =>
        new()
        {
            Operation = "configure_network_device",
            Target = new()
            {
                DeviceName = "STATION",
                NodeId = "raw#1",
                InterfacePath =
                [
                    new()
                    {
                        Name = "PN",
                        PositionNumber = 3,
                        TypeIdentifier = "type",
                    },
                ],
            },
        };

    private static WorkerCallResult FailureWithNode(
        string name,
        string id,
        string segment,
        int position,
        string? type
    ) =>
        WorkerCallResult.Fail(WorkerFailureCategories.EngineeringRejected, "PRIVATE_MARKER") with
        {
            DispatchState = WorkerDispatchState.Sent,
            NetworkWriteExecution = new()
            {
                MutationState = NetworkWriteExecutionInfo.Possible,
                Target = new()
                {
                    Kind = NetworkWriteExecutionTargetInfo.Node,
                    DeviceName = name,
                    NodeId = id,
                    InterfacePath =
                    [
                        new()
                        {
                            Name = segment,
                            PositionNumber = position,
                            TypeIdentifier = type,
                        },
                    ],
                },
            },
            ConfigureNetworkDeviceOutcome = new()
            {
                DeviceName = "STATION",
                AppliedSettings = { ["Address"] = "10.0.0.1" },
            },
        };
}
