using System.Text.Json;
using TiaMcpServer.Contracts.Plc;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.Json;
using TiaMcpServer.Worker;

namespace TiaMcpServer.Plc;

/// <summary>Validates internal PLC execution evidence without publishing rejected worker data.</summary>
public static class PlcWriteExecutionContract
{
    private const string RejectedEvidenceMessage =
        "The worker PLC execution evidence did not match its declared contract. Inspect current state before retrying.";

    internal static void ValidateEnvelope(JsonElement envelope)
    {
        if (envelope.ValueKind != JsonValueKind.Object)
            return;
        var members = envelope
            .EnumerateObject()
            .Where(p =>
                string.Equals(p.Name, "plcWriteExecution", StringComparison.OrdinalIgnoreCase)
            )
            .ToArray();
        if (members.Length == 0)
            return;
        if (members.Length != 1 || members[0].Name != "plcWriteExecution")
            throw new JsonException();
        if (members[0].Value.ValueKind != JsonValueKind.Null)
            Validate(
                CanonicalJson.DeserializeWorkerPayload<PlcWriteExecutionInfo>(
                    members[0].Value.GetRawText()
                )
            );
    }

    /// <summary>Also validates request-specific target kind for a public PLC operation.</summary>
    public static WorkerCallResult Normalize(
        PlcOperationRequest operation,
        WorkerCallResult result
    ) =>
        Normalize(
            result,
            operation.Operation switch
            {
                "create_tag" or "update_tag" or "delete_tag" => "Tag",
                "create_user_constant" or "update_user_constant" or "delete_user_constant" =>
                    "UserConstant",
                "create_tag_table" or "delete_tag_table" => "TagTable",
                "create_block" or "delete_block" or "update_block_logic" or "patch_block_logic" =>
                    "Block",
                "create_block_group" or "delete_block_group" => "BlockGroup",
                "create_type_group" or "delete_type_group" => "TypeGroup",
                "update_type_content" or "create_type" or "delete_type" => "Type",
                _ => null,
            }
        );

    public static WorkerCallResult Normalize(WorkerCallResult result) =>
        Normalize(result, expectedKind: null);

    private static WorkerCallResult Normalize(WorkerCallResult result, string? expectedKind)
    {
        try
        {
            if (result.PlcWriteExecution is not { } execution)
                return result.Success ? Reject(result) : result;
            Validate(execution);
            if (
                result.Success && (execution.Target is null || execution.TagUpdate is not null)
                || expectedKind is not null
                    && execution.Target is { } target
                    && target.Kind != expectedKind
                || execution.MutationState == PlcWriteMutationStates.None
                    && result.BlockImportOutcome?.TargetMutationCommitted == true
            )
                return Reject(result);
            return result;
        }
        catch (JsonException)
        {
            return Reject(result);
        }
    }

    /// <summary>Zero-change inference needs NotSent or valid none evidence, never a failure category.</summary>
    public static bool MayHaveMutated(WorkerCallResult result)
    {
        if (
            result.BlockImportOutcome?.TargetMutationCommitted == true
            || result.PlcWriteExecution?.MutationState == PlcWriteMutationStates.Possible
        )
            return true;
        if (result.DispatchState == WorkerDispatchState.NotSent && !result.IsPostOperationFailure)
            return false;
        if (result.PlcWriteExecution is not { } execution)
            return true;
        try
        {
            Validate(execution);
            return result.Success && execution.Target is null
                || execution.MutationState != PlcWriteMutationStates.None;
        }
        catch (JsonException)
        {
            return true;
        }
    }

    public static WorkerCallResult PreparationFailure(
        string category,
        string error,
        PlcWriteExecutionTargetInfo? target = null
    ) =>
        WorkerCallResult.Fail(category, error) with
        {
            DispatchState = WorkerDispatchState.NotSent,
            PlcWriteExecution = new()
            {
                Target = target,
                MutationState = PlcWriteMutationStates.None,
            },
        };

    private static WorkerCallResult Reject(WorkerCallResult result)
    {
        var possible =
            result.Success
            || result.IsPostOperationFailure
            || result.DispatchState != WorkerDispatchState.NotSent
            || result.BlockImportOutcome?.TargetMutationCommitted == true
            || result.PlcWriteExecution?.MutationState == PlcWriteMutationStates.Possible;
        return result with
        {
            Success = false,
            Payload = string.Empty,
            Error = RejectedEvidenceMessage,
            FailureCategory = WorkerFailureCategories.ProtocolError,
            EngineeringError = null,
            PlcWriteExecution = new()
            {
                Target = null,
                MutationState = possible
                    ? PlcWriteMutationStates.Possible
                    : PlcWriteMutationStates.None,
            },
            IsPostOperationFailure = result.IsPostOperationFailure || result.Success,
        };
    }

    private static void Validate(PlcWriteExecutionInfo execution)
    {
        if (
            execution.MutationState
            is not (PlcWriteMutationStates.None or PlcWriteMutationStates.Possible)
        )
            throw new JsonException();
        if (execution.TagUpdate is { } tagUpdate)
        {
            if (
                execution.MutationState != PlcWriteMutationStates.Possible
                || execution.Target is { Kind: not "Tag" }
            )
                throw new JsonException();
            RequireText(tagUpdate.Before?.Name);
            RequireText(tagUpdate.Observed?.Name);
            PlcPayloadContract.ValidateComment(tagUpdate.Before?.Comment);
            PlcPayloadContract.ValidateComment(tagUpdate.Observed?.Comment);
        }
        if (execution.Target is not { } target)
            return;
        RequireText(target.Kind);
        RequireText(target.DeviceName);
        RequireText(target.PlcName);
        if (target.Name is not null)
            RequireText(target.Name);
        switch (target.Kind)
        {
            case "Tag":
            case "UserConstant":
            case "TagTable":
                if (target.Kind == "TagTable")
                {
                    if (target.Name is not null)
                        throw new JsonException();
                }
                else
                    RequireText(target.Name);
                RequireText(target.TableName);
                ValidateFolder(target.FolderPath);
                if (target.BlockPath is not null || target.TypePath is not null)
                    throw new JsonException();
                break;
            case "Block":
            case "BlockGroup":
                ValidateBlockPath(target);
                if (
                    target.TypePath is not null
                    || target.FolderPath is not null
                    || target.TableName is not null
                )
                    throw new JsonException();
                break;
            case "Type":
            case "TypeGroup":
                ValidateTypePath(target);
                if (
                    target.BlockPath is not null
                    || target.FolderPath is not null
                    || target.TableName is not null
                )
                    throw new JsonException();
                break;
            default:
                throw new JsonException();
        }
    }

    private static void ValidateFolder(string? folder)
    {
        RequireText(folder);
        if (folder == "/")
            return;
        if (
            !folder!.StartsWith("/", StringComparison.Ordinal)
            || folder.EndsWith("/", StringComparison.Ordinal)
            || folder[1..].Split('/').Any(InvalidSegment)
        )
            throw new JsonException();
    }

    private static void ValidateTypePath(PlcWriteExecutionTargetInfo target)
    {
        RequireText(target.Name);
        RequireText(target.TypePath);
        PlcTypeAddress address;
        try
        {
            address = PlcTypeAddress.ParseCanonical(target.TypePath!);
        }
        catch (ArgumentException exception)
        {
            throw new JsonException("Invalid PLC type execution path.", exception);
        }

        if (
            address.PlcName != target.PlcName
            || !string.Equals(address.TypeName, target.Name, StringComparison.OrdinalIgnoreCase)
        )
            throw new JsonException();
    }

    private static void ValidateBlockPath(PlcWriteExecutionTargetInfo target)
    {
        var path = target.BlockPath;
        RequireText(target.Name);
        RequireText(path);
        var prefix = target.PlcName + "/";
        if (!path!.StartsWith(prefix, StringComparison.Ordinal))
            throw new JsonException();
        var parts = path[prefix.Length..].Split('/');
        var rootIndex = parts[0] == "Units" ? 2 : 0;
        if (
            parts.Length <= rootIndex + 1
            || parts[rootIndex] != "Blocks"
            || parts.Any(InvalidSegment)
        )
            throw new JsonException();
        if (
            target.Name is { } name
            && !string.Equals(parts[^1], name, StringComparison.OrdinalIgnoreCase)
        )
            throw new JsonException();
    }

    private static bool InvalidSegment(string segment) => string.IsNullOrWhiteSpace(segment);

    private static void RequireText(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new JsonException();
    }
}
