using System.Text.Json;
using TiaMcpServer.Contracts.Hmi;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.Json;
using TiaMcpServer.Worker;

namespace TiaMcpServer.Hmi;

internal static class HmiWriteExecutionContract
{
    internal const string RejectedEvidenceMessage =
        "The worker HMI execution evidence did not match its declared contract. Inspect current state before retrying.";

    private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;

    internal static void ValidateEnvelope(JsonElement envelope, string method)
    {
        if (envelope.ValueKind != JsonValueKind.Object)
            return;
        var members = envelope
            .EnumerateObject()
            .Where(p => Names.Equals(p.Name, "hmiWriteExecution"))
            .ToArray();
        if (members.Length == 0)
            return;
        if (members.Length != 1 || members[0].Name != "hmiWriteExecution")
            throw new JsonException();
        if (members[0].Value.ValueKind == JsonValueKind.Null)
            return;
        if (!HmiWriteMethods.All.Contains(method, StringComparer.Ordinal))
            throw new JsonException();

        var execution = CanonicalJson.DeserializeWorkerPayload<HmiWriteExecutionInfo>(
            members[0].Value.GetRawText()
        );
        Validate(execution);
        if (execution.AffectedTagNames.Count > 0 && method != "hmi_delete_tag_table")
            throw new JsonException();
    }

    internal static WorkerCallResult Normalize(
        HmiWriteOperationRequest item,
        WorkerCallResult result,
        IReadOnlyList<HmiWriteTagCandidateInfo>? tagCandidates = null
    )
    {
        if (result.HmiWriteExecution is not { } execution)
            return result.Success ? Reject(result) : result;
        try
        {
            Validate(execution);
            var noMutation = execution.MutationState == HmiWriteExecutionInfo.None;
            if (
                result.Success && execution.Target is null
                || noMutation && HasMutationOutcome(result)
                || noMutation
                    && result.Success
                    && (!HmiWriteCatalog.IsTargetOnlyUpdate(item) || !HasNoMutationOutcome(result))
                || execution.AffectedTagNames.Count > 0
                    && (
                        item.Operation != "delete_tag_table"
                        || !MatchesAffectedTags(execution, tagCandidates)
                    )
                || execution.Target is { } target && !Matches(item, execution, target)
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
            result.IsPostOperationFailure
            || HasMutationOutcome(result)
            || result.HmiWriteExecution?.MutationState == HmiWriteExecutionInfo.Possible
        )
            return true;
        if (!result.Success && result.DispatchState == WorkerDispatchState.NotSent)
            return false;
        if (result.HmiWriteExecution is not { } execution)
            return true;
        try
        {
            Validate(execution);
            return execution.MutationState != HmiWriteExecutionInfo.None
                || result.Success && (execution.Target is null || !HasNoMutationOutcome(result));
        }
        catch (JsonException)
        {
            return true;
        }
    }

    private static bool HasMutationOutcome(WorkerCallResult result) =>
        result.HmiWriteOutcome is { } outcome
        && (
            outcome.AppliedProperties is { Count: > 0 }
            || outcome.Cleanup is HmiCleanupStates.Deleted or HmiCleanupStates.Failed
        );

    private static bool HasNoMutationOutcome(WorkerCallResult result) =>
        CanonicalJson.DeserializeWorkerPayload<HmiWriteOutcomeInfo>(result.Payload)
            is {
                ObjectName.Length: > 0,
                AppliedProperties.Count: 0,
                FailedProperty: null,
                Cleanup: null,
                CleanupMessage: null
            };

    private static WorkerCallResult Reject(WorkerCallResult result) =>
        result with
        {
            Success = false,
            Payload = string.Empty,
            Error = RejectedEvidenceMessage,
            FailureCategory = WorkerFailureCategories.ProtocolError,
            EngineeringError = null,
            HmiWriteOutcome = null,
            HmiWriteExecution = new()
            {
                MutationState =
                    result.DispatchState == WorkerDispatchState.NotSent && !MayHaveMutated(result)
                        ? HmiWriteExecutionInfo.None
                        : HmiWriteExecutionInfo.Possible,
            },
            IsPostOperationFailure = result.IsPostOperationFailure || result.Success,
        };

    private static void Validate(HmiWriteExecutionInfo execution)
    {
        if (
            execution.MutationState
                is not (HmiWriteExecutionInfo.None or HmiWriteExecutionInfo.Possible)
            || execution.AffectedTagNames is not { Count: <= 49 } names
            || names.Any(string.IsNullOrWhiteSpace)
            || names.Distinct(Names).Count() != names.Count
        )
            throw new JsonException();
        var target = execution.Target;
        if (
            names.Count > 0
            && (
                execution.MutationState != HmiWriteExecutionInfo.Possible
                || target?.Kind != HmiWriteExecutionTargetInfo.TagTable
            )
        )
            throw new JsonException();
        if (target is null)
            return;

        if (
            string.IsNullOrWhiteSpace(target.DeviceName)
            || string.IsNullOrWhiteSpace(target.SoftwareName)
            || target.Kind
                is not (
                    HmiWriteExecutionTargetInfo.TagTable
                    or HmiWriteExecutionTargetInfo.Tag
                    or HmiWriteExecutionTargetInfo.Alarm
                )
            || (
                target.Kind == HmiWriteExecutionTargetInfo.Alarm
                    ? target.AlarmKind is not ("discrete" or "analog")
                    : target.AlarmKind is not null
            )
            || target.OriginalName is null && target.AttemptedName is null
            || execution.MutationState == HmiWriteExecutionInfo.None
                && target.ResultingName is not null
            || InvalidName(target.OriginalName)
            || InvalidName(target.AttemptedName)
            || InvalidName(target.ResultingName)
        )
            throw new JsonException();
    }

    private static bool InvalidName(string? name) =>
        name is not null && string.IsNullOrWhiteSpace(name);

    private static bool Matches(
        HmiWriteOperationRequest item,
        HmiWriteExecutionInfo execution,
        HmiWriteExecutionTargetInfo target
    )
    {
        if (
            item.HmiName is { } selector
            && !Names.Equals(selector, target.DeviceName)
            && !Names.Equals(selector, target.SoftwareName)
        )
            return false;

        var (kind, selectedName) = item.Operation switch
        {
            "create_tag_table" or "update_tag_table" or "delete_tag_table" => (
                HmiWriteExecutionTargetInfo.TagTable,
                item.TableName
            ),
            "create_tag" or "update_tag" or "delete_tag" => (
                HmiWriteExecutionTargetInfo.Tag,
                item.TagName
            ),
            "create_alarm" or "update_alarm" or "delete_alarm" => (
                HmiWriteExecutionTargetInfo.Alarm,
                item.AlarmName
            ),
            _ => (null, null),
        };
        if (
            kind is null
            || selectedName is null
            || target.Kind != kind
            || target.AlarmKind != item.AlarmKind
        )
            return false;
        if (item.Operation.StartsWith("create_", StringComparison.Ordinal))
            return target.OriginalName is null && target.AttemptedName == selectedName;
        if (
            target.ResultingName is not null
            && (
                item.Operation.StartsWith("delete_", StringComparison.Ordinal)
                || item.NewName is null && target.ResultingName != target.OriginalName
            )
        )
            return false;

        return Names.Equals(target.OriginalName, selectedName)
            && (
                target.AttemptedName == item.NewName
                || target.AttemptedName is null
                    && execution.MutationState == HmiWriteExecutionInfo.None
            );
    }

    private static bool MatchesAffectedTags(
        HmiWriteExecutionInfo execution,
        IReadOnlyList<HmiWriteTagCandidateInfo>? candidates
    ) =>
        execution.Target is { } target
        && candidates is not null
        && execution.AffectedTagNames.All(name =>
            candidates.Any(candidate =>
                Names.Equals(name, candidate.TagName)
                && Names.Equals(target.DeviceName, candidate.DeviceName)
                && Names.Equals(target.SoftwareName, candidate.SoftwareName)
            )
        );
}
