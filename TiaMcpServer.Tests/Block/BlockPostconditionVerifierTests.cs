using TiaMcpServer.Contracts.Block;
using TiaMcpServer.Contracts.Plc;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OpennessWorker.Openness.Block;
using TiaMcpServer.OpennessWorker.Worker;
using Xunit;

namespace TiaMcpServer.Tests.Block;

public class BlockPostconditionVerifierTests
{
    [Fact]
    public void VerifyImport_DeferredStage_DoesNotAffectSuccess()
    {
        var compile = BlockCompileObservation.Deferred();
        var evidence = BlockPostconditionEvidence.Import(compile, "succeeded", targetPresent: true);

        var outcome = BlockPostconditionVerifier.VerifyImport(
            evidence,
            CompletedBoundary().Snapshot(),
            temporarySourceState: "removed"
        );

        Assert.Equal("deferred", compile.Stage);
        Assert.Null(compile.Report);
        Assert.False(compile.DetailsOmitted);
        Assert.True(compile.SessionAvailable);
        Assert.Equal("completed", outcome.ImportStage);
        Assert.True(outcome.TargetMutationCommitted);
        Assert.Equal("deferred", outcome.CompileStage);
        Assert.Null(outcome.CompileReport);
        Assert.False(outcome.CompileDetailsOmitted);
        Assert.Equal("succeeded", outcome.FinalReadStage);
        Assert.True(outcome.TargetPresent);
    }

    [Fact]
    public void VerifyImport_AcceptsWarningOnlyCompileAndPresentFinalRead()
    {
        var boundary = CompletedBoundary();
        var report = Report("Warning", errors: 0, warnings: 2);
        var evidence = BlockPostconditionEvidence.Import(
            BlockCompileObservation.FromReport(report),
            finalReadStage: "succeeded",
            targetPresent: true
        );

        var outcome = BlockPostconditionVerifier.VerifyImport(
            evidence,
            boundary.Snapshot(),
            temporarySourceState: "not_applicable"
        );

        Assert.Equal("succeeded", outcome.CompileStage);
        Assert.Same(report, evidence.CompileObservation.Report);
        Assert.NotSame(report, outcome.CompileReport);
        Assert.Equal("succeeded", outcome.FinalReadStage);
        Assert.True(outcome.TargetPresent);
        Assert.Equal("unknown", outcome.ContentRelation);
    }

    [Fact]
    public void VerifyImport_UnavailableCompileDoesNotFailCompletedImport()
    {
        var evidence = BlockPostconditionEvidence.Import(
            BlockCompileObservation.Unavailable(report: null),
            finalReadStage: "succeeded",
            targetPresent: true
        );

        var outcome = BlockPostconditionVerifier.VerifyImport(
            evidence,
            CompletedBoundary().Snapshot(),
            temporarySourceState: "not_applicable"
        );

        Assert.Equal("unavailable", outcome.CompileStage);
        Assert.Null(outcome.CompileReport);
        Assert.True(outcome.TargetMutationCommitted);
    }

    [Fact]
    public void VerifyImport_CompilerErrorsDoNotFailCompletedImport()
    {
        var evidence = BlockPostconditionEvidence.Import(
            BlockCompileObservation.FromReport(Report("Error", errors: 2, warnings: 1)),
            finalReadStage: "succeeded",
            targetPresent: true
        );

        var outcome = BlockPostconditionVerifier.VerifyImport(
            evidence,
            CompletedBoundary().Snapshot(),
            temporarySourceState: "removed"
        );

        Assert.Equal("completed", outcome.ImportStage);
        Assert.Equal("success", outcome.ImportResultState);
        Assert.True(outcome.TargetMutationCommitted);
        Assert.Equal("failed", outcome.CompileStage);
        Assert.Equal(2, outcome.CompileReport!.TotalErrorCount);
        Assert.Equal(1, outcome.CompileReport.TotalWarningCount);
        Assert.Equal("succeeded", outcome.FinalReadStage);
        Assert.True(outcome.TargetPresent);
    }

    [Fact]
    public void VerifyImport_LostCompileSessionStillFailsAndPreservesCommittedImport()
    {
        var compile = BlockCompileObservation.Observe(
            new CompileObservationInput(
                report: null,
                targetSelectionAvailable: true,
                sessionAvailable: false,
                allInvocationsAvailable: false
            )
        );
        var evidence = BlockPostconditionEvidence.Import(compile, "succeeded", targetPresent: true);

        var exception = Assert.Throws<WorkerOperationException>(() =>
            BlockPostconditionVerifier.VerifyImport(
                evidence,
                CompletedBoundary().Snapshot(),
                "not_applicable"
            )
        );

        Assert.Equal(WorkerFailureCategories.PortalLost, exception.FailureCategory);
        Assert.True(exception.BlockImportOutcome!.TargetMutationCommitted);
        Assert.Equal("success", exception.BlockImportOutcome.ImportResultState);
        Assert.Equal("unavailable", exception.BlockImportOutcome.CompileStage);
    }

    [Fact]
    public void VerifyImport_ReliableAbsenceIsSucceededReadWithFalsePresence()
    {
        var exception = Assert.Throws<WorkerOperationException>(() =>
            BlockPostconditionVerifier.VerifyImport(
                BlockPostconditionEvidence.Import(
                    BlockCompileObservation.FromReport(Report("Success", 0, 0)),
                    finalReadStage: "succeeded",
                    targetPresent: false
                ),
                CompletedBoundary().Snapshot(),
                temporarySourceState: "not_applicable"
            )
        );

        Assert.Equal("succeeded", exception.BlockImportOutcome!.FinalReadStage);
        Assert.False(exception.BlockImportOutcome.TargetPresent);
        Assert.Equal("unknown", exception.BlockImportOutcome.ContentRelation);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(true)]
    public void VerifyImport_ReadFailureIsUnavailableAndPreservesOnlyReliablePresence(
        bool? targetPresent
    )
    {
        var exception = Assert.Throws<WorkerOperationException>(() =>
            BlockPostconditionVerifier.VerifyImport(
                BlockPostconditionEvidence.Import(
                    BlockCompileObservation.FromReport(Report("Success", 0, 0)),
                    finalReadStage: "unavailable",
                    targetPresent: targetPresent
                ),
                CompletedBoundary().Snapshot(),
                temporarySourceState: "not_applicable"
            )
        );

        Assert.Equal("unavailable", exception.BlockImportOutcome!.FinalReadStage);
        Assert.Equal(targetPresent, exception.BlockImportOutcome.TargetPresent);
        Assert.Equal("unknown", exception.BlockImportOutcome.ContentRelation);
    }

    [Fact]
    public void VerifyImport_NonSuccessImportResultFailsAndPreservesTheReturnedState()
    {
        // Everything else succeeded, so only the returned import state can cause the failure.
        var exception = Assert.Throws<WorkerOperationException>(() =>
            BlockPostconditionVerifier.VerifyImport(
                BlockPostconditionEvidence.Import(
                    BlockCompileObservation.FromReport(Report("Success", 0, 0)),
                    finalReadStage: "succeeded",
                    targetPresent: true
                ),
                CompletedBoundary(BlockImportReturnedState.NonSuccess).Snapshot(),
                temporarySourceState: "not_applicable"
            )
        );

        Assert.Equal(WorkerFailureCategories.PostconditionFailed, exception.FailureCategory);
        Assert.Equal("completed", exception.BlockImportOutcome!.ImportStage);
        Assert.Equal("non_success", exception.BlockImportOutcome.ImportResultState);
        Assert.True(exception.BlockImportOutcome.TargetMutationCommitted);
    }

    [Fact]
    public void Verify_AcceptsSuccessfulCompileAndNonEmptyReExport()
    {
        BlockPostconditionVerifier.Verify(
            new BlockPostconditionEvidence(
                compileSucceeded: true,
                reExportSucceeded: true,
                diagnosticMessage: "Verified."
            ),
            "create"
        );
    }

    [Fact]
    public void Verify_RejectsCompileFailureAsPostconditionFailed()
    {
        var exception = Assert.Throws<WorkerOperationException>(() =>
            BlockPostconditionVerifier.Verify(
                new BlockPostconditionEvidence(
                    compileSucceeded: false,
                    reExportSucceeded: true,
                    diagnosticMessage: "Compilation reported errors."
                ),
                "create"
            )
        );

        Assert.Equal(WorkerFailureCategories.PostconditionFailed, exception.FailureCategory);
        Assert.StartsWith("Block create postcondition failed:", exception.Message);
    }

    [Fact]
    public void Verify_RejectsMissingReExportAsPostconditionFailed()
    {
        var exception = Assert.Throws<WorkerOperationException>(() =>
            BlockPostconditionVerifier.Verify(
                new BlockPostconditionEvidence(
                    compileSucceeded: true,
                    reExportSucceeded: false,
                    diagnosticMessage: "Re-exported primary document was missing."
                ),
                "create"
            )
        );

        Assert.Equal(WorkerFailureCategories.PostconditionFailed, exception.FailureCategory);
    }

    [Fact]
    public void Verify_RedactsDiagnosticMessageFromCallerVisibleError()
    {
        const string rawDiagnostic =
            "RAW_INTERNAL_TIA_EXCEPTION: C:\\Users\\operator\\secret-project.ap21";

        var exception = Assert.Throws<WorkerOperationException>(() =>
            BlockPostconditionVerifier.Verify(
                new BlockPostconditionEvidence(
                    compileSucceeded: true,
                    reExportSucceeded: false,
                    diagnosticMessage: rawDiagnostic
                ),
                "create"
            )
        );

        Assert.Equal(WorkerFailureCategories.PostconditionFailed, exception.FailureCategory);
        Assert.Equal(
            "Block create postcondition failed: verification did not complete.",
            exception.Message
        );
        Assert.DoesNotContain(rawDiagnostic, exception.Message, StringComparison.Ordinal);
        Assert.Contains(exception.Warnings, warning =>
            warning.Contains("project state may have changed", StringComparison.OrdinalIgnoreCase)
        );
    }

    [Fact]
    public void Verify_FailureCarriesUncertainStateWarning()
    {
        var exception = Assert.Throws<WorkerOperationException>(() =>
            BlockPostconditionVerifier.Verify(
                new BlockPostconditionEvidence(
                    compileSucceeded: false,
                    reExportSucceeded: false,
                    diagnosticMessage: "Compilation failed."
                ),
                "create"
            )
        );

        Assert.Contains(exception.Warnings, warning =>
            warning.Contains("project state may have changed", StringComparison.OrdinalIgnoreCase)
        );
    }

    private static BlockImportInvocationBoundary CompletedBoundary(
        BlockImportReturnedState state = BlockImportReturnedState.Success
    )
    {
        var boundary = new BlockImportInvocationBoundary();
        boundary.BeforeSiemensCall();
        boundary.AfterSiemensCallReturned();
        boundary.RecordReturnedResult(state);
        return boundary;
    }

    private static CompileCheckReport Report(string state, int errors, int warnings) =>
        new()
        {
            Scope = "block",
            BlockPath = "PLC/Blocks/Main",
            OverallState = state,
            TotalErrorCount = errors,
            TotalWarningCount = warnings,
            Plcs =
            {
                new PlcCompileInfo
                {
                    PlcName = "PLC",
                    State = state,
                    ErrorCount = errors,
                    WarningCount = warnings,
                },
            },
        };
}
