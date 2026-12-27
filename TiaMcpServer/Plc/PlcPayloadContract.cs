using System.Text.Json;
using TiaMcpServer.Contracts.Block;
using TiaMcpServer.Contracts.Plc;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.Json;
using TiaMcpServer.OperationBatches;
using TiaMcpServer.Safety.Pipeline;
using TiaMcpServer.Tools;
using TiaMcpServer.Worker;

namespace TiaMcpServer.Plc;

/// <summary>
/// The only decoder of PLC read worker payloads. Each operation declares exactly one result type;
/// a payload that does not decode is a <c>protocol_error</c> and is never echoed back.
/// </summary>
public static class PlcPayloadContract
{
    public static StructuredOperationItem Project(
        PlcOperationRequest operation,
        WorkerCallResult workerResult
    ) => Project(operation, workerResult, Console.Error.WriteLine);

    internal static StructuredOperationItem Project(
        PlcOperationRequest operation,
        WorkerCallResult workerResult,
        Action<string> writeProtocolDiagnostic
    ) =>
        Run(operation, workerResult, writeProtocolDiagnostic, (op, payload, warnings, _) =>
            Decode(op, payload, warnings)
        );

    /// <summary>Projects the result of one plc_write operation; each operation decodes exactly one declared type.</summary>
    public static StructuredOperationItem ProjectWrite(
        PlcOperationRequest operation,
        WorkerCallResult workerResult
    ) => ProjectWrite(operation, workerResult, Console.Error.WriteLine);

    internal static StructuredOperationItem ProjectWrite(
        PlcOperationRequest operation,
        WorkerCallResult workerResult,
        Action<string> writeProtocolDiagnostic
    ) => Run(operation, workerResult, writeProtocolDiagnostic, DecodeWrite);

    private static StructuredOperationItem Run(
        PlcOperationRequest operation,
        WorkerCallResult workerResult,
        Action<string> writeProtocolDiagnostic,
        Func<
            PlcOperationRequest,
            string,
            IReadOnlyList<string>,
            WorkerCallResult,
            JsonElement
        > decode
    )
    {
        var warnings = workerResult.Warnings ?? Array.Empty<string>();
        if (!workerResult.Success)
        {
            return StructuredOperationItem.Failed(
                operation,
                workerResult.FailureCategory ?? WorkerFailureCategories.WorkerOperationFailed,
                workerResult.Error ?? $"PLC operation '{operation.Operation}' failed.",
                warnings,
                workerResult.BlockImportOutcome
            );
        }

        try
        {
            return new StructuredOperationItem(
                operation.OperationId,
                operation.Operation,
                OperationBatchStatus.Succeeded,
                decode(operation, workerResult.Payload, warnings, workerResult),
                Failure: null,
                Omission: null,
                SkipReason: null,
                warnings
            );
        }
        catch (JsonException)
        {
            StructuredPayloadProjection.TryWriteProtocolDiagnostic(
                operation.Operation,
                writeProtocolDiagnostic
            );
            return StructuredOperationItem.Failed(
                operation,
                WorkerFailureCategories.ProtocolError,
                $"The worker payload for '{operation.Operation}' did not match its declared result "
                    + "contract and was rejected.",
                warnings
            );
        }
    }

    private static JsonElement Decode(
        PlcOperationRequest operation,
        string payload,
        IReadOnlyList<string> warnings
    ) =>
        operation.Operation switch
        {
            "get_block_content" or "get_type_content" => CanonicalJson.ToElement(
                Content(operation, payload, warnings)
            ),
            "list_tag_tables" => Inventory(payload, operation.IncludeComments == true),
            "list_opcua_server_interfaces" => OpcUaInventory(payload),
            _ => throw new JsonException(
                $"No declared result contract for PLC operation '{operation.Operation}'."
            ),
        };

    private static readonly IReadOnlySet<string> TagOperations = new HashSet<string>(
        StringComparer.Ordinal
    )
    {
        "create_tag_table",
        "delete_tag_table",
        "create_tag",
        "update_tag",
        "delete_tag",
        "create_user_constant",
        "update_user_constant",
        "delete_user_constant",
    };

    private static readonly IReadOnlySet<string> BlockOperations = new HashSet<string>(
        StringComparer.Ordinal
    )
    {
        "create_block",
        "delete_block",
        "create_block_group",
        "delete_block_group",
    };

    /// <exception cref="JsonException">The payload does not decode as the operation's one declared type.</exception>
    private static JsonElement DecodeWrite(
        PlcOperationRequest operation,
        string payload,
        IReadOnlyList<string> warnings,
        WorkerCallResult workerResult
    )
    {
        var name = operation.Operation;
        if (TagOperations.Contains(name))
        {
            var result = DecodeTagWrite(name, payload);
            if (name == "update_tag")
            {
                result.Before = null;
                result.Observed = null;
                result.ReadBackError = null;
            }
            return CanonicalJson.ToElement(result);
        }

        if (BlockOperations.Contains(name))
        {
            return CanonicalJson.NormalizeWorkerPayload<BlockMutationResultInfo>(payload).Element;
        }

        switch (name)
        {
            case "delete_type":
            case "create_type_group":
            case "delete_type_group":
                return CanonicalJson
                    .NormalizeWorkerPayload<PlcTypeMutationResultInfo>(payload)
                    .Element;
            case "create_type":
            case "update_type_content":
            {
                // A completed type import carries the same typed outcome as a block import.
                var typeOutcome = workerResult.BlockImportOutcome ?? throw new JsonException();
                var (info, _, _) = CanonicalJson.NormalizeWorkerPayload<PlcTypeImportResultInfo>(
                    payload
                );
                return CanonicalJson.ToElement(
                    new PlcTypeImportResult(
                        info.Success,
                        info.Operation,
                        info.TypePath,
                        info.TypeName,
                        info.Format,
                        info.ProjectNodeRemoved,
                        info.GeneratedObjectCount,
                        typeOutcome
                    )
                );
            }
            case "update_block_logic":
                // The worker's text ("Import succeeded.") is not forwarded; the typed outcome is the result.
                var outcome = workerResult.BlockImportOutcome ?? throw new JsonException();
                return CanonicalJson.ToElement(
                    new PlcBlockImportResult(
                        PlcFormatNames.Normalize(name, operation.Format),
                        outcome
                    )
                );
            default:
                throw new JsonException(
                    $"No declared result contract for PLC write operation '{name}'."
                );
        }
    }

    /// <exception cref="JsonException">The tag payload does not match its operation's result contract.</exception>
    internal static TagMutationResultInfo DecodeTagWrite(string operation, string payload)
    {
        TagMutationResultInfo result;
        try
        {
            result = CanonicalJson.DeserializeWorkerPayload<TagMutationResultInfo>(payload);
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException)
        {
            // JsonDocument can throw these while reading malformed Unicode in a payload.
            throw new JsonException("Invalid JSON in a PLC tag write payload.", error);
        }

        if (operation == "update_tag")
        {
            ValidateComment(result.Before?.Comment);
            ValidateComment(result.Observed?.Comment);
            var hasBothStates = result.Before is not null && result.Observed is not null;
            if (
                hasBothStates
                    ? result.ReadBackError is not null
                    : string.IsNullOrWhiteSpace(result.ReadBackError)
            )
                throw new JsonException();
        }
        else if (
            result.Before is not null
            || result.Observed is not null
            || result.ReadBackError is not null
        )
            throw new JsonException();

        return result;
    }

    // Unlike write requests, a snapshot can contain zero multilingual text items.
    internal static void ValidateComment(PlcComment[]? comment)
    {
        if (comment is { Length: > 0 } && PlcComment.Validate(comment) is not null)
            throw new JsonException();
    }

    internal static StructuredOperationItem ProjectPreviewInventory(
        PlcOperationRequest operation,
        WorkerCallResult workerResult,
        PlcCommentTarget[]? targets
    ) =>
        Run(operation, workerResult, Console.Error.WriteLine, (_, payload, _, _) =>
            Inventory(payload, false, targets)
        );

    private static JsonElement Inventory(
        string payload,
        bool includeComments,
        PlcCommentTarget[]? targets = null
    )
    {
        var (inventory, _, element) = CanonicalJson.NormalizeWorkerPayload<PlcTagInventoryInfo>(
            payload
        );
        if (inventory.Messages is null || inventory.Plcs is null)
            throw new JsonException();
        StandalonePayloadContract.RejectNullElements(inventory.Messages);
        StandalonePayloadContract.RejectNullElements(inventory.Plcs);
        foreach (var plc in inventory.Plcs)
        {
            if (plc.Tables is null)
                throw new JsonException();
            StandalonePayloadContract.RejectNullElements(plc.Tables);
            foreach (var table in plc.Tables)
            {
                if (table.Tags is null || table.UserConstants is null)
                    throw new JsonException();
                foreach (var tag in table.Tags)
                    CheckInventoryComment((tag ?? throw new JsonException()).Name, tag.Comment);
                foreach (var constant in table.UserConstants)
                    CheckInventoryComment(
                        (constant ?? throw new JsonException()).Name,
                        constant.Comment
                    );

                void CheckInventoryComment(string name, PlcComment[]? comment)
                {
                    var requested =
                        includeComments
                        || targets?.Any(t =>
                            t.Matches(plc.PlcName, plc.DeviceName, table.Name, name)
                        ) == true;
                    if (requested && inventory.IsComplete && comment is null)
                        throw new JsonException();
                    if (!requested && comment is not null)
                        throw new JsonException();
                    ValidateComment(comment);
                }
            }
        }

        return element;
    }

    /// <exception cref="JsonException">A list or list element of the inventory is null.</exception>
    private static JsonElement OpcUaInventory(string payload)
    {
        var (inventory, _, element) =
            CanonicalJson.NormalizeWorkerPayload<PlcOpcUaServerInterfaceInventoryInfo>(payload);
        if (inventory.Messages is null || inventory.Plcs is null)
            throw new JsonException();
        StandalonePayloadContract.RejectNullElements(inventory.Messages);
        StandalonePayloadContract.RejectNullElements(inventory.Plcs);
        foreach (var plc in inventory.Plcs)
        {
            if (
                plc.ReferenceNamespaces is null
                || plc.SimaticInterfaces is null
                || plc.ServerInterfaces is null
            )
                throw new JsonException();
            StandalonePayloadContract.RejectNullElements(plc.ReferenceNamespaces);
            StandalonePayloadContract.RejectNullElements(plc.SimaticInterfaces);
            StandalonePayloadContract.RejectNullElements(plc.ServerInterfaces);
        }

        return element;
    }

    private static PlcContentResult Content(
        PlcOperationRequest operation,
        string payload,
        IReadOnlyList<string> warnings
    )
    {
        var format = PlcFormatNames.Normalize(operation.Operation, operation.Format);
        var hash =
            operation.WithDependencies == true ? null : ContentHashes.Compute(format, payload);
        return new PlcContentResult(format, payload, hash, warnings);
    }
}
