using TiaMcpServer.Contracts.Plc;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.Safety.Pipeline;
using TiaMcpServer.Worker;

namespace TiaMcpServer.Plc;

internal sealed record PlcPatchPreparation(
    PlcOperationRequest? Operation,
    WorkerCallResult? Failure
);

/// <summary>Resolves only the current patch's mandatory execution content, without descriptive reads.</summary>
internal static class PlcPatchExecutionPreparation
{
    public static async Task<PlcPatchPreparation> PrepareAsync(
        OpennessWorkerClient client,
        PlcOperationRequest requested
    )
    {
        var format = PlcFormatNames.Normalize(requested.Operation, requested.Format);
        var export = await client
            .GetBlockContentAsync(requested.BlockPath!, format: format)
            .ConfigureAwait(false);
        if (!export.Success)
        {
            var refusal = PlcWriteExecutionContract.PreparationFailure(
                export.FailureCategory ?? WorkerFailureCategories.WorkerOperationFailed,
                $"Operation '{requested.OperationId}': {export.Error ?? "The current content could not be exported."}"
            ) with
            {
                Warnings = export.Warnings,
                EngineeringError = export.EngineeringError,
            };
            return new(null, refusal);
        }
        if (string.IsNullOrEmpty(export.Payload))
            return Failed(
                WorkerFailureCategories.WorkerOperationFailed,
                $"Operation '{requested.OperationId}': the current content export was empty; expectedContentHash cannot be checked."
            );

        var check = ContentHashes.Check(requested.ExpectedContentHash, format, export.Payload);
        if (!check.Success)
            return Failed(
                check.ErrorCategory!,
                $"Operation '{requested.OperationId}': {check.Message}"
            );

        string content;
        try
        {
            content = PlcBlockLogicPatch.Apply(format, export.Payload, requested.Edits!);
        }
        catch (ArgumentException ex)
        {
            return Failed(
                WorkerFailureCategories.ValidationError,
                $"Operation '{requested.OperationId}': {ex.Message}"
            );
        }

        return new(
            new PlcOperationRequest
            {
                OperationId = requested.OperationId,
                Operation = "update_block_logic",
                BlockPath = requested.BlockPath,
                Format = format,
                ExpectedContentHash = requested.ExpectedContentHash,
                Content = content,
            },
            null
        );
    }

    private static PlcPatchPreparation Failed(string category, string message) =>
        new(null, PlcWriteExecutionContract.PreparationFailure(category, message));
}
