using TiaMcpServer.OpennessWorker.Openness.Plc;
using TiaMcpServer.OpennessWorker.Worker;

namespace TiaMcpServer.OpennessWorker.Openness.Block;

internal enum BlockImportDiagnosticContext
{
    Import,
    Generation,
    SourceNodeCreation,
    SourceNodeDeletion,
    StagingCleanup,
    Verification,
}

internal static class BlockImportDiagnosticSanitizer
{
    private const string GenericWarning =
        "Block import reported additional sanitized diagnostic information.";

    internal const string StaleTargetRefusal =
        "The block target or owner changed after its content was checked. Read the current content before retrying.";

    internal const string TypeStaleTargetRefusal =
        "The PLC data type target or owner changed after its content was checked. Read the current content before retrying.";

    public static string Failure(BlockImportDiagnosticContext context, Exception? exception = null)
    {
        if (
            exception is WorkerOperationException workerFailure
            && IsClosedFailureSummary(workerFailure.Message)
        )
            return workerFailure.Message;

        return context switch
        {
            BlockImportDiagnosticContext.Import => "Block import did not complete.",
            BlockImportDiagnosticContext.Generation => "Block source generation did not complete.",
            BlockImportDiagnosticContext.SourceNodeCreation =>
                "Temporary source creation did not complete.",
            BlockImportDiagnosticContext.SourceNodeDeletion =>
                "Temporary source cleanup could not be confirmed.",
            BlockImportDiagnosticContext.StagingCleanup =>
                "Block import staging cleanup could not be confirmed.",
            _ => "Block update verification did not complete.",
        };
    }

    public static string GeneratedCountWarning(int generatedCount) =>
        "TIA Portal reported "
        + generatedCount
        + " generated block object"
        + (generatedCount == 1 ? "." : "s.");

    public static string SourceNodeCleanupWarning() =>
        "Temporary source cleanup could not be confirmed; a project node may remain.";

    public static string StagingCleanupWarning() =>
        "Block import staging cleanup could not be confirmed.";

    public static IReadOnlyList<string> SanitizeWarnings(IReadOnlyList<string>? warnings)
    {
        if (warnings is null || warnings.Count == 0)
            return Array.Empty<string>();

        var result = new List<string>();
        foreach (var warning in warnings)
        {
            var sanitized = IsControlledWarning(warning) ? warning : GenericWarning;
            if (sanitized.Length > 256)
                sanitized = sanitized.Substring(0, 256);
            if (!result.Contains(sanitized))
                result.Add(sanitized);
        }
        return result.AsReadOnly();
    }

    private static bool IsControlledWarning(string? warning)
    {
        if (string.IsNullOrWhiteSpace(warning))
            return false;
        return warning == SourceNodeCleanupWarning()
            || warning == StagingCleanupWarning()
            || warning == "Project state may have changed; inspect the project before retrying."
            || (
                warning!.StartsWith("TIA Portal reported ", StringComparison.Ordinal)
                && (
                    warning.EndsWith(" generated block object.", StringComparison.Ordinal)
                    || warning.EndsWith(" generated block objects.", StringComparison.Ordinal)
                )
            );
    }

    private static bool IsClosedFailureSummary(string message)
    {
        // Fixed stale-state refusals carry no project data and tell the caller to re-read;
        // replacing them with a stage summary hides why nothing was imported.
        if (
            string.Equals(
                message,
                PlcWritePreconditions.ContentHashMismatchMessage,
                StringComparison.Ordinal
            )
            || string.Equals(message, StaleTargetRefusal, StringComparison.Ordinal)
            || string.Equals(message, TypeStaleTargetRefusal, StringComparison.Ordinal)
        )
            return true;

        foreach (
            BlockImportDiagnosticContext context in Enum.GetValues(
                typeof(BlockImportDiagnosticContext)
            )
        )
        {
            if (string.Equals(message, Failure(context), StringComparison.Ordinal))
                return true;
        }
        return false;
    }
}
