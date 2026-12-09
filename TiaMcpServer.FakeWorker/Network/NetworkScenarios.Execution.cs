using System.Text.Json;
using TiaMcpServer.Contracts.Json;
using TiaMcpServer.Contracts.Network;
using TiaMcpServer.Contracts.Worker;

namespace TiaMcpServer.FakeWorker.Network;

internal sealed partial class NetworkScenarios
{
    private static NetworkWriteExecutionTargetInfo SubnetTarget(string id) =>
        new() { Kind = NetworkWriteExecutionTargetInfo.Subnet, SubnetId = id };

    private static NetworkWriteExecutionTargetInfo NodeTarget(string deviceName, NodeInfo node) =>
        new()
        {
            Kind = NetworkWriteExecutionTargetInfo.Node,
            DeviceName = deviceName,
            NodeId = node.NodeId,
            InterfacePath = node.Selector!.InterfacePath,
        };

    private static NetworkWriteExecutionInfo Possible(NetworkWriteExecutionTargetInfo? target) =>
        new() { MutationState = NetworkWriteExecutionInfo.Possible, Target = target };

    private static string WriteSucceeded<T>(T payload, NetworkWriteExecutionTargetInfo target) =>
        JsonSerializer.Serialize(
            new WorkerResponse
            {
                Success = true,
                Payload = WorkerJson.SerializePayload(payload),
                NetworkWriteExecution = Possible(target),
            },
            WorkerJson.Envelope
        );

    private static string PreparationFailed(string category, string message) =>
        JsonSerializer.Serialize(
            new WorkerResponse
            {
                Success = false,
                FailureCategory = category,
                Error = message,
                NetworkWriteExecution = new() { MutationState = NetworkWriteExecutionInfo.None },
            },
            WorkerJson.Envelope
        );

    private static string NativeRejected(
        string message,
        NetworkWriteExecutionTargetInfo? target = null,
        ConfigureNetworkDeviceResultInfo? configureOutcome = null
    ) =>
        JsonSerializer.Serialize(
            new WorkerResponse
            {
                Success = false,
                FailureCategory = "engineering_rejected",
                Error = "TIA Portal rejected the operation: " + message,
                EngineeringError = new()
                {
                    Type = "EngineeringTargetInvocationException",
                    Message = message,
                },
                ConfigureNetworkDeviceOutcome = configureOutcome,
                NetworkWriteExecution = Possible(target),
            },
            WorkerJson.Envelope
        );
}
