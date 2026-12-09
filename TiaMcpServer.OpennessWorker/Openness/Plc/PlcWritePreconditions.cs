using TiaMcpServer.Contracts.Shared;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OpennessWorker.Worker;

namespace TiaMcpServer.OpennessWorker.Openness.Plc;

/// <summary>
/// The optimistic-concurrency contract checked against a fresh export at mutation time.
/// Descriptive old values and deletion inventories do not gate native execution.
/// </summary>
internal static class PlcWritePreconditions
{
    internal const string ContentHashMismatchMessage =
        "The current content does not match the supplied expected content hash. Nothing was imported.";

    /// <summary>
    /// The supplied content hash must match the fresh export in the write's own
    /// format. A missing, malformed or differently formatted hash is a <c>validation_error</c>; a
    /// different hash means the supplied content state is stale, so it is <c>state_changed</c>.
    /// An empty fresh export is unavailable concurrency evidence, even if its hash matches.
    /// </summary>
    internal static void RequireContentHash(string? expected, string format, string freshExport)
    {
        if (!ContentHashRules.TryParse(expected, out var expectedFormat, out _))
        {
            throw new WorkerOperationException(
                WorkerFailureCategories.ValidationError,
                "ExpectedContentHash is required and must be '<format>:sha256:<64 hex>'."
            );
        }

        if (!string.Equals(expectedFormat, format, StringComparison.Ordinal))
        {
            throw new WorkerOperationException(
                WorkerFailureCategories.ValidationError,
                $"ExpectedContentHash is a '{expectedFormat}' hash but the write format is '{format}'."
            );
        }

        if (string.IsNullOrEmpty(freshExport))
        {
            throw new WorkerOperationException(
                WorkerFailureCategories.WorkerOperationFailed,
                "The current content export was empty; expectedContentHash cannot be checked. Nothing was imported."
            );
        }

        if (
            !string.Equals(
                ContentHashRules.Compute(format, freshExport),
                expected,
                StringComparison.Ordinal
            )
        )
        {
            throw new WorkerOperationException(
                WorkerFailureCategories.StateChanged,
                ContentHashMismatchMessage
            );
        }
    }
}
