using System.Text.Json;
using TiaMcpServer.Contracts.Network;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.Json;
using TiaMcpServer.Worker;

namespace TiaMcpServer.Network;

internal static class NetworkWriteExecutionContract
{
    internal const string RejectedEvidenceMessage =
        "The worker Network execution evidence did not match its declared contract. Inspect current state before retrying.";

    internal static void ValidateEnvelope(JsonElement envelope, string method)
    {
        if (envelope.ValueKind != JsonValueKind.Object)
            return;
        var members = envelope
            .EnumerateObject()
            .Where(p =>
                string.Equals(p.Name, "networkWriteExecution", StringComparison.OrdinalIgnoreCase)
            )
            .ToArray();
        if (members.Length == 0)
            return;
        if (members.Length != 1 || members[0].Name != "networkWriteExecution")
            throw new JsonException();
        if (members[0].Value.ValueKind == JsonValueKind.Null)
            return;
        if (!NetworkWriteExecutionMethods.Contains(method))
            throw new JsonException();
        Validate(
            CanonicalJson.DeserializeWorkerPayload<NetworkWriteExecutionInfo>(
                members[0].Value.GetRawText()
            )
        );
    }

    internal static WorkerCallResult Normalize(
        NetworkOperationRequest operation,
        WorkerCallResult result
    )
    {
        if (result.NetworkWriteExecution is not { } execution)
            return result.Success ? Reject(result) : result;
        try
        {
            Validate(execution);
            if (
                result.Success
                    && (
                        execution.MutationState != NetworkWriteExecutionInfo.Possible
                        || execution.Target is null
                            && !IsCreatedDeviceNameFallback(operation, result)
                    )
                || execution.MutationState == NetworkWriteExecutionInfo.None
                    && HasAppliedSettings(result)
                || execution.Target is { } target && !Matches(operation, result, target)
            )
                return Reject(result);
            return result;
        }
        catch (JsonException)
        {
            return Reject(result);
        }
    }

    internal static bool MayHaveMutated(WorkerCallResult result)
    {
        if (
            result.Success
            || result.IsPostOperationFailure
            || HasAppliedSettings(result)
            || result.NetworkWriteExecution?.MutationState == NetworkWriteExecutionInfo.Possible
        )
            return true;
        if (result.DispatchState == WorkerDispatchState.NotSent)
            return false;
        if (result.NetworkWriteExecution is not { } execution)
            return true;
        try
        {
            Validate(execution);
            return execution.MutationState != NetworkWriteExecutionInfo.None;
        }
        catch (JsonException)
        {
            return true;
        }
    }

    private static bool HasAppliedSettings(WorkerCallResult result) =>
        result.ConfigureNetworkDeviceOutcome?.AppliedSettings is { Count: > 0 };

    // CreateWithItem can succeed while its returned device name is unreadable. The existing
    // public payload then keeps the requested name and reports the read warning. Only a captured
    // target goes into exact verification keys.
    private static bool IsCreatedDeviceNameFallback(
        NetworkOperationRequest operation,
        WorkerCallResult result
    )
    {
        if (operation.Operation != "add_network_device")
            return false;
        var payload = CanonicalJson.DeserializeWorkerPayload<AddDeviceResultInfo>(result.Payload);
        return payload.DeviceName == operation.DeviceName && payload.Warnings.Count > 0;
    }

    private static WorkerCallResult Reject(WorkerCallResult result) =>
        result with
        {
            Success = false,
            Payload = string.Empty,
            Error = RejectedEvidenceMessage,
            FailureCategory = WorkerFailureCategories.ProtocolError,
            EngineeringError = null,
            ConfigureNetworkDeviceOutcome = null,
            // The untrusted target cannot supersede by identity. Only independent evidence that the
            // write was not sent may establish no change after rejecting its worker evidence.
            NetworkWriteExecution = new()
            {
                MutationState =
                    result.DispatchState == WorkerDispatchState.NotSent && !MayHaveMutated(result)
                        ? NetworkWriteExecutionInfo.None
                        : NetworkWriteExecutionInfo.Possible,
            },
            IsPostOperationFailure = result.IsPostOperationFailure || result.Success,
        };

    private static void Validate(NetworkWriteExecutionInfo execution)
    {
        if (
            execution.MutationState
            is not (NetworkWriteExecutionInfo.None or NetworkWriteExecutionInfo.Possible)
        )
            throw new JsonException();
        if (execution.Target is not { } target)
            return;
        switch (target.Kind)
        {
            case NetworkWriteExecutionTargetInfo.Device
                when !string.IsNullOrWhiteSpace(target.DeviceName)
                    && target.InterfacePath is null
                    && target.NodeId is null
                    && target.SubnetId is null:
            case NetworkWriteExecutionTargetInfo.Subnet
                when !string.IsNullOrWhiteSpace(target.SubnetId)
                    && target.DeviceName is null
                    && target.InterfacePath is null
                    && target.NodeId is null:
                return;
            case NetworkWriteExecutionTargetInfo.Node
                when !string.IsNullOrWhiteSpace(target.DeviceName)
                    && !string.IsNullOrWhiteSpace(target.NodeId)
                    && target.SubnetId is null
                    && target.InterfacePath is { Count: > 0 } path:
                if (
                    path.All(segment =>
                        segment is not null
                        && !string.IsNullOrWhiteSpace(segment.Name)
                        && segment.PositionNumber >= 0
                        && (
                            segment.TypeIdentifier is null
                            || !string.IsNullOrWhiteSpace(segment.TypeIdentifier)
                        )
                    )
                )
                    return;
                break;
        }
        throw new JsonException();
    }

    private static bool Matches(
        NetworkOperationRequest operation,
        WorkerCallResult result,
        NetworkWriteExecutionTargetInfo target
    ) =>
        operation.Operation switch
        {
            "add_network_device" => target.Kind == NetworkWriteExecutionTargetInfo.Device
                && (
                    !result.Success
                    || target.DeviceName
                        == CanonicalJson
                            .DeserializeWorkerPayload<AddDeviceResultInfo>(result.Payload)
                            .DeviceName
                ),
            "configure_network_device" => target.Kind == NetworkWriteExecutionTargetInfo.Node
                && operation.Target is { } requested
                && target.NodeId == requested.NodeId
                && string.Equals(
                    target.DeviceName,
                    requested.DeviceName,
                    StringComparison.OrdinalIgnoreCase
                )
                && MatchesPath(target.InterfacePath!, requested),
            "create_subnet" => target.Kind == NetworkWriteExecutionTargetInfo.Subnet
                && (
                    !result.Success
                    || target.SubnetId
                        == CanonicalJson
                            .DeserializeWorkerPayload<SubnetLifecycleResultInfo>(result.Payload)
                            .SubnetId
                ),
            "update_subnet" or "delete_subnet" => target.Kind
                == NetworkWriteExecutionTargetInfo.Subnet
                && target.SubnetId == operation.Target?.SubnetId,
            _ => false,
        };

    private static bool MatchesPath(
        IReadOnlyList<NetworkInterfacePathSegmentInfo> path,
        NetworkObjectTarget requested
    )
    {
        if (requested.InterfacePath is { } qualified)
            return path.Count == qualified.Count
                && path.Zip(qualified)
                    .All(pair =>
                        pair.First.Name == pair.Second.Name
                        && pair.First.PositionNumber == pair.Second.PositionNumber
                        && (
                            pair.Second.TypeIdentifier is null
                            || pair.First.TypeIdentifier == pair.Second.TypeIdentifier
                        )
                    );
        if (requested.ItemPath is { } legacy)
            return path.Count == legacy.Count
                && path.Zip(legacy)
                    .All(pair =>
                        pair.First.Name == pair.Second.Name
                        && pair.First.PositionNumber == pair.Second.PositionNumber
                        && pair.First.TypeIdentifier == pair.Second.TypeIdentifier
                    );
        return true;
    }
}
