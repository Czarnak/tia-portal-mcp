using Siemens.Engineering;
using TiaMcpServer.Contracts.Block;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OpennessWorker.Openness.Infrastructure;
using TiaMcpServer.OpennessWorker.Worker;

namespace TiaMcpServer.OpennessWorker.Openness.Block;

internal static class BlockImportCoordinator
{
    public static BlockImportResult Execute(
        string documentName,
        string rawContent,
        Action<
            DirectoryInfo,
            ParsedBlockImportBundle,
            BlockImportInvocationBoundary
        > importDocuments,
        Func<bool, BlockPostconditionEvidence> observePostcondition,
        Action<string>? cleanupDirectory = null,
        Action<string>? createStagingDirectory = null,
        Func<string, ParsedBlockImportBundle, IReadOnlyList<string>>? stageDocuments = null
    )
    {
        if (importDocuments is null)
            throw new ArgumentNullException(nameof(importDocuments));
        if (observePostcondition is null)
            throw new ArgumentNullException(nameof(observePostcondition));

        ParsedBlockImportBundle bundle;
        try
        {
            bundle = BlockImportBundleParser.Parse(documentName, rawContent);
        }
        catch (Exception failure)
        {
            throw CreatePreTargetFailure(failure, sourceApplicable: false);
        }

        string stagingPath;
        try
        {
            stagingPath = Path.Combine(
                Path.GetTempPath(),
                "tia-mcp-import-" + Guid.NewGuid().ToString("N")
            );
        }
        catch (Exception failure)
        {
            throw CreatePreTargetFailure(failure, sourceApplicable: false);
        }

        try
        {
            if (createStagingDirectory is null)
                Directory.CreateDirectory(stagingPath);
            else
                createStagingDirectory(stagingPath);

            var stagedPaths = stageDocuments is null
                ? BlockImportStager.StageDocuments(stagingPath, bundle)
                : stageDocuments(stagingPath, bundle);
            VerifyStagedDocuments(stagingPath, bundle, stagedPaths);
        }
        catch (Exception failure)
        {
            var warnings = new List<string>();
            var cleanupWarning = TryCleanupStaging(stagingPath, cleanupDirectory);
            if (!string.IsNullOrEmpty(cleanupWarning))
                warnings.Add(cleanupWarning!);
            throw CreatePreTargetFailure(failure, sourceApplicable: false, warnings);
        }

        return RunOutcome(
            new BlockSourceArtifactTracker(sourceApplicable: false),
            (boundary, _) => importDocuments(new DirectoryInfo(stagingPath), bundle, boundary),
            observePostcondition,
            BlockImportDiagnosticContext.Import,
            () => TryCleanupStaging(stagingPath, cleanupDirectory)
        );
    }

    public static BlockImportResult ExecuteSource(
        Action<BlockImportInvocationBoundary, BlockSourceArtifactTracker> importSource,
        Func<bool, BlockPostconditionEvidence> observePostcondition
    ) => ExecuteDirect(sourceApplicable: true, importSource, observePostcondition);

    /// <summary>
    /// Runs an import whose caller owns staging (the type route): the source route reports
    /// generation failures and tracks its temporary external source, the XML route reports
    /// import failures. <paramref name="cleanup"/> runs once on every path.
    /// </summary>
    internal static BlockImportResult ExecuteDirect(
        bool sourceApplicable,
        Action<BlockImportInvocationBoundary, BlockSourceArtifactTracker> invokeTarget,
        Func<bool, BlockPostconditionEvidence> observePostcondition,
        Func<string?>? cleanup = null
    )
    {
        if (invokeTarget is null)
            throw new ArgumentNullException(nameof(invokeTarget));
        if (observePostcondition is null)
            throw new ArgumentNullException(nameof(observePostcondition));

        return RunOutcome(
            new BlockSourceArtifactTracker(sourceApplicable),
            invokeTarget,
            observePostcondition,
            sourceApplicable
                ? BlockImportDiagnosticContext.Generation
                : BlockImportDiagnosticContext.Import,
            cleanup
        );
    }

    internal static T ExecuteWithPreTargetOutcome<T>(Func<T> operation, bool sourceApplicable)
    {
        if (operation is null)
            throw new ArgumentNullException(nameof(operation));

        try
        {
            return operation();
        }
        catch (WorkerOperationException failure)
            when (failure.BlockImportOutcome is null && IsRecoverableFailure(failure))
        {
            throw CreatePreTargetFailure(failure, sourceApplicable);
        }
        catch (Exception failure)
            when (failure is not WorkerOperationException && IsRecoverableFailure(failure))
        {
            throw CreatePreTargetFailure(failure, sourceApplicable);
        }
    }

    private static BlockImportResult RunOutcome(
        BlockSourceArtifactTracker sourceTracker,
        Action<BlockImportInvocationBoundary, BlockSourceArtifactTracker> invokeTarget,
        Func<bool, BlockPostconditionEvidence> observePostcondition,
        BlockImportDiagnosticContext failureContext,
        Func<string?>? cleanup
    )
    {
        var boundary = new BlockImportInvocationBoundary();
        var warnings = new List<string>();
        Exception? primaryFailure = null;
        var targetFailed = false;

        try
        {
            invokeTarget(boundary, sourceTracker);
        }
        catch (Exception exception) when (IsRecoverableFailure(exception))
        {
            primaryFailure = exception;
            targetFailed = true;
        }
        catch
        {
            // A fatal target failure keeps its original identity. XML staging still
            // belongs to this operation and must be cleaned before propagating that failure.
            CleanupBeforeFatal(cleanup);
            throw;
        }

        BlockImportInvocationSnapshot invocation;
        try
        {
            invocation = boundary.Snapshot();
        }
        catch (Exception snapshotFailure)
        {
            throw CreateAmbiguousBoundaryFailure(
                primaryFailure ?? snapshotFailure,
                targetFailed,
                sourceTracker,
                observePostcondition,
                failureContext,
                cleanup
            );
        }

        BlockPostconditionEvidence evidence;
        if (invocation.ImportStage == "not_started")
        {
            evidence = BlockPostconditionEvidence.Import(
                BlockCompileObservation.NotStarted(),
                "not_started",
                null
            );
        }
        else
        {
            try
            {
                evidence =
                    observePostcondition(invocation.ImportStage == "completed")
                    ?? throw new InvalidOperationException(
                        "Block update observation returned no evidence."
                    );
            }
            catch (Exception observationFailure)
            {
                if (!IsRecoverableFailure(observationFailure))
                {
                    CleanupBeforeFatal(cleanup);
                    throw;
                }
                if (primaryFailure is null)
                    primaryFailure = observationFailure;
                warnings.Add(
                    BlockImportDiagnosticSanitizer.Failure(
                        BlockImportDiagnosticContext.Verification,
                        observationFailure
                    )
                );
                evidence = BlockPostconditionEvidence.Import(
                    BlockCompileObservation.Unavailable(null),
                    "unavailable",
                    null
                );
            }
        }

        AddWarnings(warnings, evidence.Warnings);
        if (cleanup is not null)
        {
            var cleanupWarning = cleanup();
            if (!string.IsNullOrEmpty(cleanupWarning))
                warnings.Add(cleanupWarning!);
        }
        warnings = new List<string>(BlockImportDiagnosticSanitizer.SanitizeWarnings(warnings));

        var outcome = BlockPostconditionVerifier.CreateImportOutcome(
            evidence,
            invocation,
            sourceTracker.Snapshot()
        );

        if (primaryFailure is not null)
        {
            if (primaryFailure is WorkerOperationException workerFailure)
                AddWarnings(warnings, workerFailure.Warnings);

            var (category, engineeringError) = ClassifyFailure(primaryFailure, targetFailed);
            throw new WorkerOperationException(
                category,
                BlockImportDiagnosticSanitizer.Failure(failureContext, primaryFailure),
                BlockImportDiagnosticSanitizer.SanitizeWarnings(warnings),
                outcome,
                engineeringError: engineeringError
            );
        }

        try
        {
            outcome = BlockPostconditionVerifier.VerifyImport(
                evidence,
                invocation,
                sourceTracker.Snapshot()
            );
        }
        catch (WorkerOperationException failure)
        {
            AddWarnings(warnings, failure.Warnings);
            throw new WorkerOperationException(
                failure.FailureCategory,
                failure.Message,
                BlockImportDiagnosticSanitizer.SanitizeWarnings(warnings),
                failure.BlockImportOutcome ?? outcome
            );
        }

        return new BlockImportResult(
            "Import succeeded.",
            outcome,
            BlockImportDiagnosticSanitizer.SanitizeWarnings(warnings)
        );
    }

    private static WorkerOperationException CreateAmbiguousBoundaryFailure(
        Exception failure,
        bool targetFailed,
        BlockSourceArtifactTracker sourceTracker,
        Func<bool, BlockPostconditionEvidence> observePostcondition,
        BlockImportDiagnosticContext failureContext,
        Func<string?>? cleanup
    )
    {
        var warnings = new List<string>();
        if (failure is WorkerOperationException workerFailure)
            AddWarnings(warnings, workerFailure.Warnings);

        BlockPostconditionEvidence evidence;
        try
        {
            var observed =
                observePostcondition(false)
                ?? throw new InvalidOperationException(
                    "Block update observation returned no evidence."
                );
            evidence = BlockPostconditionEvidence.Import(
                BlockCompileObservation.Unavailable(report: null),
                observed.FinalReadStage,
                observed.TargetPresent,
                observed.Warnings
            );
        }
        catch (Exception observationFailure)
        {
            if (!IsRecoverableFailure(observationFailure))
            {
                CleanupBeforeFatal(cleanup);
                throw;
            }
            warnings.Add(
                BlockImportDiagnosticSanitizer.Failure(
                    BlockImportDiagnosticContext.Verification,
                    observationFailure
                )
            );
            evidence = BlockPostconditionEvidence.Import(
                BlockCompileObservation.Unavailable(report: null),
                "unavailable",
                null
            );
        }

        AddWarnings(warnings, evidence.Warnings);
        if (cleanup is not null)
        {
            try
            {
                var cleanupWarning = cleanup();
                if (!string.IsNullOrEmpty(cleanupWarning))
                    warnings.Add(cleanupWarning!);
            }
            catch
            {
                warnings.Add(BlockImportDiagnosticSanitizer.StagingCleanupWarning());
            }
        }

        var outcome = BlockPostconditionVerifier.CreateImportOutcome(
            evidence,
            new BlockImportInvocationSnapshot("unknown", "unavailable", null),
            sourceTracker.Snapshot()
        );

        var (category, engineeringError) = ClassifyFailure(failure, targetFailed);
        return new WorkerOperationException(
            category,
            BlockImportDiagnosticSanitizer.Failure(failureContext, failure),
            BlockImportDiagnosticSanitizer.SanitizeWarnings(warnings),
            outcome,
            engineeringError: engineeringError
        );
    }

    /// <summary>
    /// A categorized worker failure keeps its category and engineering error. A native Siemens
    /// failure from the target invocation (the import or generation call) takes the shared
    /// classification and is described; any other failure, observation included, stays generic.
    /// </summary>
    private static (string Category, EngineeringErrorInfo? EngineeringError) ClassifyFailure(
        Exception failure,
        bool targetFailed
    ) =>
        failure switch
        {
            WorkerOperationException categorized => (
                categorized.FailureCategory,
                categorized.EngineeringError
            ),
            EngineeringException native when targetFailed => (
                WorkerExecution.Classify(native, mutates: true),
                WorkerExecution.Describe(native)
            ),
            _ => (WorkerFailureCategories.WorkerOperationFailed, null),
        };

    private static WorkerOperationException CreatePreTargetFailure(
        Exception failure,
        bool sourceApplicable,
        IReadOnlyList<string>? warnings = null
    )
    {
        var combinedWarnings = new List<string>();
        if (failure is WorkerOperationException workerFailure)
            AddWarnings(combinedWarnings, workerFailure.Warnings);
        if (warnings is not null)
            AddWarnings(combinedWarnings, warnings);

        var evidence = BlockPostconditionEvidence.Import(
            BlockCompileObservation.NotStarted(),
            finalReadStage: "not_started",
            targetPresent: null
        );
        var outcome = BlockPostconditionVerifier.CreateImportOutcome(
            evidence,
            new BlockImportInvocationBoundary().Snapshot(),
            new BlockSourceArtifactTracker(sourceApplicable).Snapshot()
        );
        var context = sourceApplicable
            ? BlockImportDiagnosticContext.Generation
            : BlockImportDiagnosticContext.Import;

        return new WorkerOperationException(
            failure is WorkerOperationException categorized
                ? categorized.FailureCategory
                : WorkerFailureCategories.WorkerOperationFailed,
            BlockImportDiagnosticSanitizer.Failure(context, failure),
            BlockImportDiagnosticSanitizer.SanitizeWarnings(combinedWarnings),
            outcome
        );
    }

    private static string? TryCleanupStaging(
        string stagingPath,
        Action<string>? cleanupDirectory,
        List<string>? warnings = null
    )
    {
        try
        {
            if (!Directory.Exists(stagingPath))
                return null;
            (cleanupDirectory ?? (path => Directory.Delete(path, recursive: true)))(stagingPath);
            return null;
        }
        catch (Exception exception)
        {
            var warning = BlockImportDiagnosticSanitizer.StagingCleanupWarning();
            warnings?.Add(warning);
            _ = exception;
            return warning;
        }
    }

    private static void VerifyStagedDocuments(
        string stagingPath,
        ParsedBlockImportBundle bundle,
        IReadOnlyList<string> stagedPaths
    )
    {
        if (stagedPaths.Count != bundle.Documents.Count)
            throw new InvalidOperationException(
                "Block import staging did not produce every declared document."
            );

        for (var index = 0; index < bundle.Documents.Count; index++)
        {
            var expectedPath = Path.GetFullPath(
                Path.Combine(stagingPath, bundle.Documents[index].SafeFileName)
            );
            if (
                !string.Equals(expectedPath, stagedPaths[index], StringComparison.OrdinalIgnoreCase)
                || !File.Exists(stagedPaths[index])
            )
                throw new InvalidOperationException(
                    "Block import staging did not preserve the declared document order."
                );
        }
    }

    private static void CleanupBeforeFatal(Func<string?>? cleanup)
    {
        try
        {
            cleanup?.Invoke();
        }
        catch
        { /* Cleanup cannot replace the original fatal failure. */
        }
    }

    private static bool IsRecoverableFailure(Exception failure) =>
        OpennessExceptions.IsRecoverable(failure)
        && failure
            is not WorkerOperationException { FailureCategory: WorkerFailureCategories.PortalLost };

    private static void AddWarnings(List<string> destination, IReadOnlyList<string> source)
    {
        foreach (var warning in source)
        {
            if (!destination.Contains(warning))
                destination.Add(warning);
        }
    }
}
