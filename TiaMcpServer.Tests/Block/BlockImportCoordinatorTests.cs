using TiaMcpServer.Contracts.Block;
using TiaMcpServer.Contracts.Plc;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OpennessWorker.Openness.Block;
using TiaMcpServer.OpennessWorker.Openness.Plc;
using TiaMcpServer.OpennessWorker.Worker;
using Xunit;

namespace TiaMcpServer.Tests.Block;

public class BlockImportCoordinatorTests
{
    [Fact]
    public void DeferredSourceImport_CompletesWithDeferredStageAndFreshFinalRead()
    {
        var finalReads = 0;
        var result = BlockImportCoordinator.ExecuteSource(
            (boundary, sourceTracker) =>
            {
                sourceTracker.BeforeCreateFromFile();
                sourceTracker.AfterCreateFromFileReturned();
                boundary.BeforeSiemensCall();
                boundary.AfterSiemensCallReturned();
                boundary.RecordReturnedResult(BlockImportReturnedState.Success);
                sourceTracker.AfterDeleteAttempt(removed: true);
            },
            compileAllowed =>
            {
                Assert.True(compileAllowed);
                finalReads++;
                return BlockPostconditionEvidence.Import(
                    BlockCompileObservation.Deferred(),
                    "succeeded",
                    targetPresent: true
                );
            }
        );

        Assert.Equal(1, finalReads);
        Assert.Equal("completed", result.Outcome.ImportStage);
        Assert.Equal("success", result.Outcome.ImportResultState);
        Assert.True(result.Outcome.TargetMutationCommitted);
        Assert.Equal("deferred", result.Outcome.CompileStage);
        Assert.Null(result.Outcome.CompileReport);
        Assert.False(result.Outcome.CompileDetailsOmitted);
        Assert.Equal("succeeded", result.Outcome.FinalReadStage);
        Assert.True(result.Outcome.TargetPresent);
        Assert.Equal("removed", result.Outcome.TemporarySourceState);
    }

    [Theory]
    [InlineData(false, "not_started", "not_started", 0)]
    [InlineData(true, "unknown", "unavailable", 1)]
    public void DeferredSourceImport_FailedGeneration_KeepsExistingStages(
        bool generationStarted,
        string importStage,
        string compileStage,
        int expectedReads
    )
    {
        var finalReads = 0;
        var exception = Assert.Throws<WorkerOperationException>(() =>
            BlockImportCoordinator.ExecuteSource(
                (boundary, _) =>
                {
                    if (generationStarted)
                        boundary.BeforeSiemensCall();
                    throw new InvalidOperationException("Generation failed.");
                },
                compileAllowed =>
                {
                    Assert.False(compileAllowed);
                    finalReads++;
                    return BlockPostconditionEvidence.Import(
                        BlockCompileObservation.Unavailable(null),
                        "succeeded",
                        targetPresent: true
                    );
                }
            )
        );

        Assert.Equal(expectedReads, finalReads);
        Assert.Equal(importStage, exception.BlockImportOutcome!.ImportStage);
        Assert.Equal(compileStage, exception.BlockImportOutcome.CompileStage);
        Assert.Null(exception.BlockImportOutcome.CompileReport);
        Assert.False(exception.BlockImportOutcome.CompileDetailsOmitted);
    }

    [Fact]
    public void InvocationBoundary_PreflightSnapshotIsNotStartedAndUncommitted()
    {
        var snapshot = new BlockImportInvocationBoundary().Snapshot();

        Assert.Equal("not_started", snapshot.ImportStage);
        Assert.Equal("unavailable", snapshot.ImportResultState);
        Assert.False(snapshot.TargetMutationCommitted);
    }

    [Fact]
    public void InvocationBoundary_StartedCallThatThrowsIsUnknown()
    {
        var boundary = new BlockImportInvocationBoundary();
        boundary.BeforeSiemensCall();

        var snapshot = boundary.Snapshot();

        Assert.Equal("unknown", snapshot.ImportStage);
        Assert.Equal("unavailable", snapshot.ImportResultState);
        Assert.Null(snapshot.TargetMutationCommitted);
    }

    [Theory]
    [InlineData("Success", "success")]
    [InlineData("NonSuccess", "non_success")]
    public void InvocationBoundary_NormalReturnRecordsClosedResult(
        string stateName,
        string expectedResult
    )
    {
        var state = Enum.Parse<BlockImportReturnedState>(stateName);
        var boundary = new BlockImportInvocationBoundary();
        boundary.BeforeSiemensCall();
        boundary.AfterSiemensCallReturned();
        boundary.RecordReturnedResult(state);

        var snapshot = boundary.Snapshot();

        Assert.Equal("completed", snapshot.ImportStage);
        Assert.Equal(expectedResult, snapshot.ImportResultState);
        Assert.True(snapshot.TargetMutationCommitted);
    }

    [Fact]
    public void InvocationBoundary_InvalidOrDuplicateMarkersFailClosed()
    {
        Assert.Throws<InvalidOperationException>(() =>
            new BlockImportInvocationBoundary().AfterSiemensCallReturned()
        );
        Assert.Throws<InvalidOperationException>(() =>
            new BlockImportInvocationBoundary().RecordReturnedResult(
                BlockImportReturnedState.Success
            )
        );

        var started = new BlockImportInvocationBoundary();
        started.BeforeSiemensCall();
        Assert.Throws<InvalidOperationException>(() => started.BeforeSiemensCall());

        var returned = new BlockImportInvocationBoundary();
        returned.BeforeSiemensCall();
        returned.AfterSiemensCallReturned();
        Assert.Throws<InvalidOperationException>(() => returned.AfterSiemensCallReturned());
        Assert.Throws<InvalidOperationException>(() => returned.Snapshot());

        returned.RecordReturnedResult(BlockImportReturnedState.Success);
        Assert.Throws<InvalidOperationException>(() =>
            returned.RecordReturnedResult(BlockImportReturnedState.Success)
        );
    }

    [Theory]
    [InlineData(false, "not_applicable")]
    [InlineData(true, "not_created")]
    public void SourceArtifactTracker_InitialStateDistinguishesXmlAndSource(
        bool sourceApplicable,
        string expected
    )
    {
        Assert.Equal(expected, new BlockSourceArtifactTracker(sourceApplicable).Snapshot());
    }

    [Fact]
    public void SourceArtifactTracker_TracksCreationThrowAndDeleteOutcome()
    {
        var creationThrow = new BlockSourceArtifactTracker(sourceApplicable: true);
        creationThrow.BeforeCreateFromFile();
        Assert.Equal("unknown", creationThrow.Snapshot());

        var removed = new BlockSourceArtifactTracker(sourceApplicable: true);
        removed.BeforeCreateFromFile();
        removed.AfterCreateFromFileReturned();
        Assert.Equal("unknown", removed.Snapshot());
        removed.AfterDeleteAttempt(removed: true);
        Assert.Equal("removed", removed.Snapshot());

        var residue = new BlockSourceArtifactTracker(sourceApplicable: true);
        residue.BeforeCreateFromFile();
        residue.AfterCreateFromFileReturned();
        residue.AfterDeleteAttempt(removed: false);
        Assert.Equal("residue_possible", residue.Snapshot());
    }

    [Fact]
    public void SourceArtifactTracker_InvalidOrDuplicateMarkersFailClosed()
    {
        var tracker = new BlockSourceArtifactTracker(sourceApplicable: true);
        Assert.Throws<InvalidOperationException>(() => tracker.AfterCreateFromFileReturned());
        Assert.Throws<InvalidOperationException>(() => tracker.AfterDeleteAttempt(removed: true));

        tracker.BeforeCreateFromFile();
        Assert.Throws<InvalidOperationException>(() => tracker.BeforeCreateFromFile());
        tracker.AfterCreateFromFileReturned();
        Assert.Throws<InvalidOperationException>(() => tracker.AfterCreateFromFileReturned());
        tracker.AfterDeleteAttempt(removed: false);
        Assert.Throws<InvalidOperationException>(() => tracker.AfterDeleteAttempt(removed: true));
    }

    [Fact]
    public void Execute_InvokesImportOnceAfterEveryStagedFileExists()
    {
        var importCalls = 0;
        var verificationCalls = 0;

        var result = ExecuteLegacy(
            "fallback.xml",
            "--- FILE: Main.xml ---\n<Main />\n--- FILE: Types.xml ---\n<Types />",
            (directory, bundle) =>
            {
                importCalls++;
                Assert.Equal("Main.xml", bundle.PrimaryDocumentName);
                Assert.Equal(
                    "<Main />\n",
                    File.ReadAllText(Path.Combine(directory.FullName, "Main.xml"))
                );
                Assert.Equal(
                    "<Types />",
                    File.ReadAllText(Path.Combine(directory.FullName, "Types.xml"))
                );
            },
            () =>
            {
                verificationCalls++;
                return new BlockPostconditionEvidence(true, true, "Verified.");
            }
        );

        Assert.Equal(1, importCalls);
        Assert.Equal(1, verificationCalls);
        Assert.Equal("Import succeeded.", result.Payload);
    }

    [Fact]
    public void Execute_ParseFailureCarriesSanitizedNotStartedXmlOutcomeWithoutCleanupOrObservation()
    {
        var importCalls = 0;
        var observationCalls = 0;
        var cleanupCalls = 0;

        var exception = Assert.Throws<WorkerOperationException>(() =>
            ExecuteLegacy(
                "fallback.xml",
                "--- FILE: ../escape.xml ---\n<SECRET_CONTENT />",
                (_, _) => importCalls++,
                () =>
                {
                    observationCalls++;
                    return new BlockPostconditionEvidence(true, true, "Verified.");
                },
                cleanupDirectory: _ => cleanupCalls++
            )
        );

        Assert.Equal(WorkerFailureCategories.ValidationError, exception.FailureCategory);
        Assert.Equal(
            BlockImportDiagnosticSanitizer.Failure(BlockImportDiagnosticContext.Import),
            exception.Message
        );
        Assert.Equal(0, importCalls);
        Assert.Equal(0, observationCalls);
        Assert.Equal(0, cleanupCalls);
        Assert.NotNull(exception.BlockImportOutcome);
        Assert.Equal("not_started", exception.BlockImportOutcome.ImportStage);
        Assert.Equal("unavailable", exception.BlockImportOutcome.ImportResultState);
        Assert.False(exception.BlockImportOutcome.TargetMutationCommitted);
        Assert.Equal("not_started", exception.BlockImportOutcome.CompileStage);
        Assert.Equal("not_started", exception.BlockImportOutcome.FinalReadStage);
        Assert.Equal("not_applicable", exception.BlockImportOutcome.TemporarySourceState);
        Assert.DoesNotContain("SECRET_CONTENT", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Execute_PostconditionFailure_DoesNotRetryImport()
    {
        var importCalls = 0;
        var verificationCalls = 0;

        var exception = Assert.Throws<WorkerOperationException>(() =>
            ExecuteLegacy(
                "Main.xml",
                "<Main />",
                (_, _) => importCalls++,
                () =>
                {
                    verificationCalls++;
                    return new BlockPostconditionEvidence(false, false, "Compile failed.");
                }
            )
        );

        Assert.Equal(WorkerFailureCategories.PostconditionFailed, exception.FailureCategory);
        Assert.Equal(1, importCalls);
        Assert.Equal(1, verificationCalls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Execute_CompileFailureDoesNotFailCompletedImport(bool unavailable)
    {
        var calls = new List<string>();
        var compile = unavailable
            ? BlockCompileObservation.Unavailable(report: null)
            : BlockCompileObservation.FromReport(
                new CompileCheckReport
                {
                    Scope = "plc",
                    OverallState = "Error",
                    TotalErrorCount = 2,
                    Plcs =
                    {
                        new PlcCompileInfo
                        {
                            PlcName = "PLC",
                            State = "Error",
                            ErrorCount = 2,
                        },
                    },
                }
            );

        var result = BlockImportCoordinator.Execute(
            "Main.xml",
            "<Main />",
            (_, _, boundary) =>
            {
                calls.Add("import");
                boundary.BeforeSiemensCall();
                boundary.AfterSiemensCallReturned();
                boundary.RecordReturnedResult(BlockImportReturnedState.Success);
            },
            compileAllowed =>
            {
                Assert.True(compileAllowed);
                calls.Add("compileAndReadBack");
                return BlockPostconditionEvidence.Import(compile, "succeeded", targetPresent: true);
            }
        );

        Assert.Equal(new[] { "import", "compileAndReadBack" }, calls);
        Assert.Equal("Import succeeded.", result.Payload);
        Assert.Equal("success", result.Outcome.ImportResultState);
        Assert.True(result.Outcome.TargetMutationCommitted);
        Assert.Equal(unavailable ? "unavailable" : "failed", result.Outcome.CompileStage);
        Assert.Equal(unavailable ? null : 2, result.Outcome.CompileReport?.TotalErrorCount);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public void CoordinatorKeepsValidationErrorForMalformedBundle()
    {
        var targetCalls = 0;

        var exception = Assert.Throws<WorkerOperationException>(() =>
            BlockImportCoordinator.Execute(
                "Main.xml",
                "--- FILE: bad\n<x/>",
                (_, _, _) => targetCalls++,
                _ =>
                    BlockPostconditionEvidence.Import(
                        BlockCompileObservation.Unavailable(report: null),
                        finalReadStage: "unavailable",
                        targetPresent: null
                    )
            )
        );

        Assert.Equal(WorkerFailureCategories.ValidationError, exception.FailureCategory);
        Assert.Equal(0, targetCalls);
    }

    [Fact]
    public void Execute_StartedTargetThrowRunsOneFinalObservationWithoutCompileOrRetry()
    {
        var targetCalls = 0;
        var observations = 0;
        var compileRequests = 0;

        var exception = Assert.Throws<WorkerOperationException>(() =>
            BlockImportCoordinator.Execute(
                "Main.xml",
                "<Main />",
                (_, _, boundary) =>
                {
                    boundary.BeforeSiemensCall();
                    targetCalls++;
                    throw new InvalidOperationException("C:\\private\\Fixture.ap21");
                },
                compileAllowed =>
                {
                    observations++;
                    if (compileAllowed)
                        compileRequests++;
                    return BlockPostconditionEvidence.Import(
                        BlockCompileObservation.Unavailable(report: null),
                        finalReadStage: "unavailable",
                        targetPresent: null
                    );
                }
            )
        );

        Assert.Equal(WorkerFailureCategories.WorkerOperationFailed, exception.FailureCategory);
        Assert.Equal(1, targetCalls);
        Assert.Equal(1, observations);
        Assert.Equal(0, compileRequests);
        Assert.Equal("unknown", exception.BlockImportOutcome!.ImportStage);
        Assert.Null(exception.BlockImportOutcome.TargetMutationCommitted);
        Assert.Equal("unavailable", exception.BlockImportOutcome.FinalReadStage);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NativeThrowAfterMatchingFreshReadbackRemainsFailed(bool sourceRoute)
    {
        var nativeCalls = 0;
        var observations = 0;
        string? observedMarker = null;
        string? staging = null;
        var nativeFailure = new Siemens.Engineering.EngineeringException(
            "Native mutation threw after changing the target."
        );

        void InvokeNative(BlockImportInvocationBoundary boundary)
        {
            boundary.BeforeSiemensCall();
            nativeCalls++;
            observedMarker = "ProbeAdded";
            throw nativeFailure;
        }

        BlockPostconditionEvidence Observe(bool compileAllowed)
        {
            observations++;
            Assert.False(compileAllowed);
            Assert.Equal("ProbeAdded", observedMarker);
            return BlockPostconditionEvidence.Import(
                BlockCompileObservation.Unavailable(null),
                "succeeded",
                targetPresent: true
            );
        }

        var exception = Assert.Throws<WorkerOperationException>(() =>
        {
            if (sourceRoute)
            {
                BlockImportCoordinator.ExecuteSource(
                    (boundary, tracker) =>
                    {
                        tracker.BeforeCreateFromFile();
                        tracker.AfterCreateFromFileReturned();
                        try
                        {
                            InvokeNative(boundary);
                        }
                        finally
                        {
                            tracker.AfterDeleteAttempt(removed: true);
                        }
                    },
                    Observe
                );
            }
            else
            {
                BlockImportCoordinator.Execute(
                    "Main.xml",
                    "<Document />",
                    (_, _, boundary) => InvokeNative(boundary),
                    Observe,
                    createStagingDirectory: path =>
                    {
                        staging = path;
                        Directory.CreateDirectory(path);
                    }
                );
            }
        });

        Assert.Equal(WorkerFailureCategories.WorkerOperationFailed, exception.FailureCategory);
        Assert.Equal(1, nativeCalls);
        Assert.Equal(1, observations);
        Assert.Equal("unknown", exception.BlockImportOutcome!.ImportStage);
        Assert.Equal("unavailable", exception.BlockImportOutcome.ImportResultState);
        Assert.Null(exception.BlockImportOutcome.TargetMutationCommitted);
        Assert.Equal("unavailable", exception.BlockImportOutcome.CompileStage);
        Assert.Equal("succeeded", exception.BlockImportOutcome.FinalReadStage);
        Assert.True(exception.BlockImportOutcome.TargetPresent);
        Assert.Equal(
            sourceRoute ? "removed" : "not_applicable",
            exception.BlockImportOutcome.TemporarySourceState
        );
        if (!sourceRoute)
        {
            Assert.NotNull(staging);
            Assert.False(Directory.Exists(staging));
        }
    }

    [Fact]
    public void Execute_ReturnedTargetWithoutResultMarkerRetainsObservedEvidenceAndCleansOnce()
    {
        var targetCalls = 0;
        var observationCalls = 0;
        var cleanupCalls = 0;
        bool? observedCompileAllowed = null;
        string? stagingPath = null;

        try
        {
            var exception = Assert.Throws<WorkerOperationException>(() =>
                BlockImportCoordinator.Execute(
                    "Main.xml",
                    "<Main />",
                    (directory, _, boundary) =>
                    {
                        stagingPath = directory.FullName;
                        boundary.BeforeSiemensCall();
                        targetCalls++;
                        boundary.AfterSiemensCallReturned();
                    },
                    compileAllowed =>
                    {
                        observationCalls++;
                        observedCompileAllowed = compileAllowed;
                        return BlockPostconditionEvidence.Import(
                            BlockCompileObservation.Unavailable(report: null),
                            finalReadStage: "succeeded",
                            targetPresent: true
                        );
                    },
                    cleanupDirectory: path =>
                    {
                        cleanupCalls++;
                        Directory.Delete(path, recursive: true);
                    }
                )
            );

            Assert.Equal(WorkerFailureCategories.WorkerOperationFailed, exception.FailureCategory);
            Assert.Equal(
                BlockImportDiagnosticSanitizer.Failure(BlockImportDiagnosticContext.Import),
                exception.Message
            );
            Assert.Equal(1, targetCalls);
            Assert.Equal(1, observationCalls);
            Assert.False(observedCompileAllowed);
            Assert.Equal(1, cleanupCalls);
            Assert.NotNull(stagingPath);
            Assert.False(Directory.Exists(stagingPath));
            Assert.Empty(exception.Warnings);
            Assert.NotNull(exception.BlockImportOutcome);
            Assert.Equal("unknown", exception.BlockImportOutcome.ImportStage);
            Assert.Equal("unavailable", exception.BlockImportOutcome.ImportResultState);
            Assert.Null(exception.BlockImportOutcome.TargetMutationCommitted);
            Assert.Equal("unavailable", exception.BlockImportOutcome.CompileStage);
            Assert.Null(exception.BlockImportOutcome.CompileReport);
            Assert.Equal("succeeded", exception.BlockImportOutcome.FinalReadStage);
            Assert.True(exception.BlockImportOutcome.TargetPresent);
            Assert.Equal("not_applicable", exception.BlockImportOutcome.TemporarySourceState);
        }
        finally
        {
            if (stagingPath is not null && Directory.Exists(stagingPath))
                Directory.Delete(stagingPath, recursive: true);
        }
    }

    [Fact]
    public void Execute_SnapshotFailureCarriesClosedCleanupWarningWhenDeletionFails()
    {
        var cleanupCalls = 0;
        string? stagingPath = null;

        try
        {
            var exception = Assert.Throws<WorkerOperationException>(() =>
                BlockImportCoordinator.Execute(
                    "Main.xml",
                    "<Main />",
                    (directory, _, boundary) =>
                    {
                        stagingPath = directory.FullName;
                        boundary.BeforeSiemensCall();
                        boundary.AfterSiemensCallReturned();
                    },
                    _ =>
                        BlockPostconditionEvidence.Import(
                            BlockCompileObservation.Unavailable(report: null),
                            finalReadStage: "succeeded",
                            targetPresent: false
                        ),
                    cleanupDirectory: _ =>
                    {
                        cleanupCalls++;
                        throw new IOException("C:\\private\\Fixture.ap21");
                    }
                )
            );

            Assert.Equal(1, cleanupCalls);
            Assert.Equal(
                BlockImportDiagnosticSanitizer.StagingCleanupWarning(),
                Assert.Single(exception.Warnings)
            );
            Assert.DoesNotContain("Fixture.ap21", exception.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(
                "Fixture.ap21",
                string.Join(" ", exception.Warnings),
                StringComparison.Ordinal
            );
            Assert.Equal("succeeded", exception.BlockImportOutcome!.FinalReadStage);
            Assert.False(exception.BlockImportOutcome.TargetPresent);
        }
        finally
        {
            if (stagingPath is not null && Directory.Exists(stagingPath))
                Directory.Delete(stagingPath, recursive: true);
        }
    }

    [Fact]
    public void ExecuteSource_SnapshotAndObservationFailureRetainsTruthfulSourceAndFallbackEvidence()
    {
        var observationCalls = 0;
        bool? observedCompileAllowed = null;

        var exception = Assert.Throws<WorkerOperationException>(() =>
            BlockImportCoordinator.ExecuteSource(
                (boundary, sourceTracker) =>
                {
                    sourceTracker.BeforeCreateFromFile();
                    sourceTracker.AfterCreateFromFileReturned();
                    sourceTracker.AfterDeleteAttempt(removed: true);
                    boundary.BeforeSiemensCall();
                    boundary.AfterSiemensCallReturned();
                },
                compileAllowed =>
                {
                    observationCalls++;
                    observedCompileAllowed = compileAllowed;
                    throw new IOException("Project/PLC/SecretNode C:\\private\\Fixture.ap21");
                }
            )
        );

        Assert.Equal(WorkerFailureCategories.WorkerOperationFailed, exception.FailureCategory);
        Assert.Equal(
            BlockImportDiagnosticSanitizer.Failure(BlockImportDiagnosticContext.Generation),
            exception.Message
        );
        Assert.Equal(1, observationCalls);
        Assert.False(observedCompileAllowed);
        Assert.Equal(
            "Block import reported additional sanitized diagnostic information.",
            Assert.Single(exception.Warnings)
        );
        Assert.DoesNotContain("SecretNode", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "Fixture.ap21",
            string.Join(" ", exception.Warnings),
            StringComparison.Ordinal
        );
        Assert.NotNull(exception.BlockImportOutcome);
        Assert.Equal("unknown", exception.BlockImportOutcome.ImportStage);
        Assert.Equal("unavailable", exception.BlockImportOutcome.ImportResultState);
        Assert.Null(exception.BlockImportOutcome.TargetMutationCommitted);
        Assert.Equal("unavailable", exception.BlockImportOutcome.CompileStage);
        Assert.Null(exception.BlockImportOutcome.CompileReport);
        Assert.Equal("unavailable", exception.BlockImportOutcome.FinalReadStage);
        Assert.Null(exception.BlockImportOutcome.TargetPresent);
        Assert.Equal("removed", exception.BlockImportOutcome.TemporarySourceState);
    }

    [Fact]
    public void Execute_NormalTargetReturnCompilesAndObservesFinalStateOnce()
    {
        var targetCalls = 0;
        var observations = 0;

        var result = BlockImportCoordinator.Execute(
            "Main.xml",
            "<Main />",
            (_, _, boundary) =>
            {
                boundary.BeforeSiemensCall();
                targetCalls++;
                boundary.AfterSiemensCallReturned();
                boundary.RecordReturnedResult(BlockImportReturnedState.Success);
            },
            compileAllowed =>
            {
                observations++;
                Assert.True(compileAllowed);
                return BlockPostconditionEvidence.Import(
                    BlockCompileObservation.FromReport(CleanReport()),
                    finalReadStage: "succeeded",
                    targetPresent: true
                );
            }
        );

        Assert.Equal(1, targetCalls);
        Assert.Equal(1, observations);
        Assert.Equal("completed", result.Outcome.ImportStage);
        Assert.Equal("success", result.Outcome.ImportResultState);
        Assert.True(result.Outcome.TargetMutationCommitted);
        Assert.Equal("not_applicable", result.Outcome.TemporarySourceState);
    }

    [Fact]
    public void ExecuteSource_FailureBeforeCreateMarkerIsNotCreated()
    {
        var exception = Assert.Throws<WorkerOperationException>(() =>
            BlockImportCoordinator.ExecuteSource(
                (_, _) =>
                    throw new WorkerOperationException(
                        WorkerFailureCategories.WorkerOperationFailed,
                        BlockImportDiagnosticSanitizer.Failure(
                            BlockImportDiagnosticContext.SourceNodeCreation
                        )
                    ),
                _ => throw new InvalidOperationException("Observation must not run.")
            )
        );

        Assert.Equal("not_started", exception.BlockImportOutcome!.ImportStage);
        Assert.False(exception.BlockImportOutcome.TargetMutationCommitted);
        Assert.Equal("not_created", exception.BlockImportOutcome.TemporarySourceState);
    }

    [Fact]
    public void ExecuteWithPreTargetOutcome_SourcePreflightPreservesCategoryAndSanitizesEvidence()
    {
        var exception = Assert.Throws<WorkerOperationException>(() =>
            BlockImportCoordinator.ExecuteWithPreTargetOutcome<BlockImportResult>(
                () =>
                    throw new WorkerOperationException(
                        WorkerFailureCategories.ValidationError,
                        "Project/PLC/SecretNode submitted-snippet",
                        new[] { "C:\\private\\Fixture.ap21" }
                    ),
                sourceApplicable: true
            )
        );

        Assert.Equal(WorkerFailureCategories.ValidationError, exception.FailureCategory);
        Assert.Equal(
            BlockImportDiagnosticSanitizer.Failure(BlockImportDiagnosticContext.Generation),
            exception.Message
        );
        Assert.DoesNotContain("SecretNode", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "Fixture.ap21",
            string.Join(" ", exception.Warnings),
            StringComparison.Ordinal
        );
        Assert.NotNull(exception.BlockImportOutcome);
        Assert.Equal("not_started", exception.BlockImportOutcome.ImportStage);
        Assert.Equal("unavailable", exception.BlockImportOutcome.ImportResultState);
        Assert.False(exception.BlockImportOutcome.TargetMutationCommitted);
        Assert.Equal("not_started", exception.BlockImportOutcome.CompileStage);
        Assert.Equal("not_started", exception.BlockImportOutcome.FinalReadStage);
        Assert.Equal("not_created", exception.BlockImportOutcome.TemporarySourceState);
    }

    [Theory]
    [InlineData(SourceFormatNames.Source, true)]
    [InlineData(SourceFormatNames.Xml, false)]
    public void ExecuteWithPreTargetOutcome_StaleContentHashKeepsItsRefusalMessage(
        string format,
        bool sourceApplicable
    )
    {
        var staleHash = format + ":sha256:" + new string('0', 64);

        var exception = Assert.Throws<WorkerOperationException>(() =>
            BlockImportCoordinator.ExecuteWithPreTargetOutcome<BlockImportResult>(
                () =>
                {
                    PlcWritePreconditions.RequireContentHash(staleHash, format, "current content");
                    throw new InvalidOperationException("The stale hash must refuse first.");
                },
                sourceApplicable
            )
        );

        Assert.Equal(WorkerFailureCategories.StateChanged, exception.FailureCategory);
        Assert.Equal(PlcWritePreconditions.ContentHashMismatchMessage, exception.Message);
        Assert.Equal("not_started", exception.BlockImportOutcome!.ImportStage);
        Assert.False(exception.BlockImportOutcome.TargetMutationCommitted);
    }

    [Fact]
    public void ExecuteSource_StaleTargetKeepsItsRefusalMessage()
    {
        var exception = Assert.Throws<WorkerOperationException>(() =>
            BlockImportCoordinator.ExecuteSource(
                (_, _) =>
                    throw new WorkerOperationException(
                        WorkerFailureCategories.StateChanged,
                        BlockImportDiagnosticSanitizer.StaleTargetRefusal
                    ),
                _ => throw new InvalidOperationException("Observation must not run.")
            )
        );

        Assert.Equal(WorkerFailureCategories.StateChanged, exception.FailureCategory);
        Assert.Equal(BlockImportDiagnosticSanitizer.StaleTargetRefusal, exception.Message);
        Assert.Equal("not_started", exception.BlockImportOutcome!.ImportStage);
        Assert.False(exception.BlockImportOutcome.TargetMutationCommitted);
    }

    [Fact]
    public void Execute_DirectoryCreationFailureIsSanitizedWithoutCleanupTargetOrObservation()
    {
        var targetCalls = 0;
        var observationCalls = 0;
        var cleanupCalls = 0;

        var exception = Assert.Throws<WorkerOperationException>(() =>
            BlockImportCoordinator.Execute(
                "Main.xml",
                "<Main />",
                (_, _, _) => targetCalls++,
                _ =>
                {
                    observationCalls++;
                    return BlockPostconditionEvidence.Import(
                        BlockCompileObservation.NotStarted(),
                        "not_started",
                        null
                    );
                },
                cleanupDirectory: _ => cleanupCalls++,
                createStagingDirectory: _ => throw new IOException("C:\\private\\Fixture.ap21")
            )
        );

        Assert.Equal(WorkerFailureCategories.WorkerOperationFailed, exception.FailureCategory);
        Assert.Equal(
            BlockImportDiagnosticSanitizer.Failure(BlockImportDiagnosticContext.Import),
            exception.Message
        );
        Assert.Equal(0, targetCalls);
        Assert.Equal(0, observationCalls);
        Assert.Equal(0, cleanupCalls);
        AssertNotStartedXml(exception);
    }

    [Fact]
    public void Execute_StagingFailurePreservesCategoryAndSanitizedCleanupWarning()
    {
        var targetCalls = 0;
        var observationCalls = 0;

        var exception = Assert.Throws<WorkerOperationException>(() =>
            BlockImportCoordinator.Execute(
                "Main.xml",
                "<Main />",
                (_, _, _) => targetCalls++,
                _ =>
                {
                    observationCalls++;
                    return BlockPostconditionEvidence.Import(
                        BlockCompileObservation.NotStarted(),
                        "not_started",
                        null
                    );
                },
                cleanupDirectory: path =>
                {
                    Directory.Delete(path, recursive: true);
                    throw new IOException("\\\\server\\share\\Fixture.ap21");
                },
                stageDocuments: (_, _) =>
                    throw new WorkerOperationException(
                        WorkerFailureCategories.ValidationError,
                        "submitted-snippet"
                    )
            )
        );

        Assert.Equal(WorkerFailureCategories.ValidationError, exception.FailureCategory);
        Assert.Equal(
            BlockImportDiagnosticSanitizer.Failure(BlockImportDiagnosticContext.Import),
            exception.Message
        );
        Assert.Equal(0, targetCalls);
        Assert.Equal(0, observationCalls);
        Assert.Equal(
            BlockImportDiagnosticSanitizer.StagingCleanupWarning(),
            Assert.Single(exception.Warnings)
        );
        AssertNotStartedXml(exception);
    }

    [Fact]
    public void Execute_StagedDocumentVerificationFailureIsSanitizedBeforeTarget()
    {
        var targetCalls = 0;
        var observationCalls = 0;
        var cleanupCalls = 0;

        var exception = Assert.Throws<WorkerOperationException>(() =>
            BlockImportCoordinator.Execute(
                "Main.xml",
                "<Main />",
                (_, _, _) => targetCalls++,
                _ =>
                {
                    observationCalls++;
                    return BlockPostconditionEvidence.Import(
                        BlockCompileObservation.NotStarted(),
                        "not_started",
                        null
                    );
                },
                cleanupDirectory: path =>
                {
                    cleanupCalls++;
                    Directory.Delete(path, recursive: true);
                },
                stageDocuments: (_, _) => Array.Empty<string>()
            )
        );

        Assert.Equal(WorkerFailureCategories.WorkerOperationFailed, exception.FailureCategory);
        Assert.Equal(
            BlockImportDiagnosticSanitizer.Failure(BlockImportDiagnosticContext.Import),
            exception.Message
        );
        Assert.Equal(0, targetCalls);
        Assert.Equal(0, observationCalls);
        Assert.Equal(1, cleanupCalls);
        Assert.Empty(exception.Warnings);
        AssertNotStartedXml(exception);
    }

    [Fact]
    public void ExecuteSource_CreateFromFileThrowIsUnknown()
    {
        var exception = Assert.Throws<WorkerOperationException>(() =>
            BlockImportCoordinator.ExecuteSource(
                (_, source) =>
                {
                    source.BeforeCreateFromFile();
                    throw new WorkerOperationException(
                        WorkerFailureCategories.WorkerOperationFailed,
                        BlockImportDiagnosticSanitizer.Failure(
                            BlockImportDiagnosticContext.SourceNodeCreation
                        )
                    );
                },
                _ => throw new InvalidOperationException("Observation must not run.")
            )
        );

        Assert.Equal("not_started", exception.BlockImportOutcome!.ImportStage);
        Assert.Equal("unknown", exception.BlockImportOutcome.TemporarySourceState);
    }

    [Fact]
    public void Execute_CleansStagingAfterSuccessAndFailure()
    {
        string? successfulStagingPath = null;
        ExecuteLegacy(
            "Main.xml",
            "<Main />",
            (directory, _) => successfulStagingPath = directory.FullName,
            () => new BlockPostconditionEvidence(true, true, "Verified.")
        );

        Assert.NotNull(successfulStagingPath);
        Assert.False(Directory.Exists(successfulStagingPath));

        string? failedStagingPath = null;
        var exception = Assert.Throws<WorkerOperationException>(() =>
            ExecuteLegacy(
                "Main.xml",
                "<Main />",
                (directory, _) =>
                {
                    failedStagingPath = directory.FullName;
                    throw new InvalidOperationException("Import failed.");
                },
                () => new BlockPostconditionEvidence(true, true, "Verified.")
            )
        );

        Assert.Equal(WorkerFailureCategories.WorkerOperationFailed, exception.FailureCategory);
        Assert.NotNull(failedStagingPath);
        Assert.False(Directory.Exists(failedStagingPath));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Execute_CleanupFailure_AddsCappedWarningWithoutChangingOutcome(bool importFails)
    {
        var cleanupFailure = new string('x', 600);

        if (importFails)
        {
            var exception = Assert.Throws<WorkerOperationException>(() =>
                ExecuteLegacy(
                    "Main.xml",
                    "<Main />",
                    (_, _) => throw new InvalidOperationException("Import failed."),
                    () => new BlockPostconditionEvidence(true, true, "Verified."),
                    cleanupDirectory: _ => throw new IOException(cleanupFailure)
                )
            );

            Assert.Equal(WorkerFailureCategories.WorkerOperationFailed, exception.FailureCategory);
            var warning = Assert.Single(exception.Warnings);
            Assert.Equal(BlockImportDiagnosticSanitizer.StagingCleanupWarning(), warning);
            Assert.DoesNotContain(cleanupFailure, warning, StringComparison.Ordinal);
            return;
        }

        var result = ExecuteLegacy(
            "Main.xml",
            "<Main />",
            (_, _) => { },
            () => new BlockPostconditionEvidence(true, true, "Verified."),
            cleanupDirectory: _ => throw new IOException(cleanupFailure)
        );

        Assert.Equal("Import succeeded.", result.Payload);
        var successWarning = Assert.Single(result.Warnings);
        Assert.Equal(BlockImportDiagnosticSanitizer.StagingCleanupWarning(), successWarning);
        Assert.DoesNotContain(cleanupFailure, successWarning, StringComparison.Ordinal);
    }

    [Fact]
    public void Execute_TargetInvocationRejectionIsEngineeringRejectedWithEngineeringError()
    {
        var nativeFailure = new Siemens.Engineering.EngineeringTargetInvocationException(
            "Portal refused the import.",
            new InvalidOperationException("Inner reason.")
        );

        var exception = ExecuteWithTargetFailure(nativeFailure);

        Assert.Equal(WorkerFailureCategories.EngineeringRejected, exception.FailureCategory);
        Assert.Equal(
            BlockImportDiagnosticSanitizer.Failure(
                BlockImportDiagnosticContext.Import,
                nativeFailure
            ),
            exception.Message
        );
        Assert.NotNull(exception.EngineeringError);
        Assert.Equal("EngineeringTargetInvocationException", exception.EngineeringError!.Type);
        Assert.Equal("Portal refused the import.", exception.EngineeringError.Message);
        Assert.Single(exception.EngineeringError.Inner);
        Assert.Equal("unknown", exception.BlockImportOutcome!.ImportStage);
    }

    [Fact]
    public void ExecuteSource_PlainEngineeringFailureIsWorkerOperationFailedWithEngineeringError()
    {
        var nativeFailure = new Siemens.Engineering.EngineeringException("Generation failed.");

        var exception = Assert.Throws<WorkerOperationException>(() =>
            BlockImportCoordinator.ExecuteSource(
                (boundary, tracker) =>
                {
                    tracker.BeforeCreateFromFile();
                    tracker.AfterCreateFromFileReturned();
                    boundary.BeforeSiemensCall();
                    throw nativeFailure;
                },
                _ => UnavailableEvidence()
            )
        );

        Assert.Equal(WorkerFailureCategories.WorkerOperationFailed, exception.FailureCategory);
        Assert.Equal(
            BlockImportDiagnosticSanitizer.Failure(
                BlockImportDiagnosticContext.Generation,
                nativeFailure
            ),
            exception.Message
        );
        Assert.Equal("EngineeringException", exception.EngineeringError!.Type);
        Assert.Equal("Generation failed.", exception.EngineeringError.Message);
        Assert.Equal("unknown", exception.BlockImportOutcome!.ImportStage);
    }

    [Fact]
    public void Execute_ObservationOnlyEngineeringFailureHasNoEngineeringError()
    {
        var exception = Assert.Throws<WorkerOperationException>(() =>
            BlockImportCoordinator.Execute(
                "Main.xml",
                "<Main />",
                (_, _, boundary) =>
                {
                    boundary.BeforeSiemensCall();
                    boundary.AfterSiemensCallReturned();
                    boundary.RecordReturnedResult(BlockImportReturnedState.Success);
                },
                _ =>
                    throw new Siemens.Engineering.EngineeringTargetInvocationException(
                        "Re-export refused."
                    )
            )
        );

        Assert.Equal(WorkerFailureCategories.WorkerOperationFailed, exception.FailureCategory);
        Assert.Null(exception.EngineeringError);
        Assert.Equal("completed", exception.BlockImportOutcome!.ImportStage);
    }

    [Fact]
    public void Execute_RewrappedWorkerFailureKeepsEngineeringError()
    {
        var engineeringError = new EngineeringErrorInfo
        {
            Type = "EngineeringTargetInvocationException",
            Message = "Portal refused.",
        };
        var workerFailure = new WorkerOperationException(
            WorkerFailureCategories.EngineeringRejected,
            "TIA Portal rejected the operation.",
            engineeringError: engineeringError
        );

        var exception = ExecuteWithTargetFailure(workerFailure);

        Assert.Equal(WorkerFailureCategories.EngineeringRejected, exception.FailureCategory);
        Assert.Same(engineeringError, exception.EngineeringError);
        Assert.NotNull(exception.BlockImportOutcome);
    }

    [Fact]
    public void Execute_NonRecoverableTargetFailureEscapesUnchanged()
    {
        var fatal = new Siemens.Engineering.NonRecoverableException("Portal closed.");

        var escaped = Assert.Throws<Siemens.Engineering.NonRecoverableException>(() =>
            BlockImportCoordinator.Execute(
                "Main.xml",
                "<Main />",
                (_, _, boundary) =>
                {
                    boundary.BeforeSiemensCall();
                    throw fatal;
                },
                _ => UnavailableEvidence()
            )
        );

        Assert.Same(fatal, escaped);
    }

    [Fact]
    public void ExecuteSource_NativeFailureWithAmbiguousBoundaryKeepsClassification()
    {
        var nativeFailure = new Siemens.Engineering.EngineeringTargetInvocationException(
            "Portal refused the generation.",
            new InvalidOperationException("Inner reason.")
        );

        var exception = Assert.Throws<WorkerOperationException>(() =>
            BlockImportCoordinator.ExecuteSource(
                (boundary, tracker) =>
                {
                    tracker.BeforeCreateFromFile();
                    tracker.AfterCreateFromFileReturned();
                    boundary.BeforeSiemensCall();
                    // The returned state is never recorded, so the boundary snapshot is ambiguous.
                    boundary.AfterSiemensCallReturned();
                    throw nativeFailure;
                },
                _ => UnavailableEvidence()
            )
        );

        Assert.Equal(WorkerFailureCategories.EngineeringRejected, exception.FailureCategory);
        Assert.Equal("EngineeringTargetInvocationException", exception.EngineeringError!.Type);
        Assert.Equal("unknown", exception.BlockImportOutcome!.ImportStage);
    }

    [Theory]
    [InlineData(true, "removed")]
    [InlineData(false, "not_applicable")]
    public void ExecuteDirect_CompletedImportSucceedsWithFinalRead(
        bool sourceApplicable,
        string temporarySourceState
    )
    {
        var cleanups = 0;
        var result = BlockImportCoordinator.ExecuteDirect(
            sourceApplicable,
            (boundary, tracker) =>
            {
                if (sourceApplicable)
                {
                    tracker.BeforeCreateFromFile();
                    tracker.AfterCreateFromFileReturned();
                }
                boundary.BeforeSiemensCall();
                boundary.AfterSiemensCallReturned();
                boundary.RecordReturnedResult(BlockImportReturnedState.Success);
                if (sourceApplicable)
                    tracker.AfterDeleteAttempt(removed: true);
            },
            compileAllowed =>
            {
                Assert.True(compileAllowed);
                return BlockPostconditionEvidence.Import(
                    BlockCompileObservation.Unavailable(null),
                    "succeeded",
                    targetPresent: true
                );
            },
            () =>
            {
                cleanups++;
                return null;
            }
        );

        Assert.Equal(1, cleanups);
        Assert.Equal("completed", result.Outcome.ImportStage);
        Assert.Equal("succeeded", result.Outcome.FinalReadStage);
        Assert.True(result.Outcome.TargetPresent);
        Assert.Equal(temporarySourceState, result.Outcome.TemporarySourceState);
    }

    [Theory]
    [InlineData(true, "Block source generation did not complete.")]
    [InlineData(false, "Block import did not complete.")]
    public void ExecuteDirect_TargetFailureCarriesOutcomeAndContextMessage(
        bool sourceApplicable,
        string message
    )
    {
        var cleanups = 0;
        var exception = Assert.Throws<WorkerOperationException>(() =>
            BlockImportCoordinator.ExecuteDirect(
                sourceApplicable,
                (boundary, _) =>
                {
                    boundary.BeforeSiemensCall();
                    throw new InvalidOperationException("Import failed.");
                },
                _ => UnavailableEvidence(),
                () =>
                {
                    cleanups++;
                    return null;
                }
            )
        );

        Assert.Equal(1, cleanups);
        Assert.Equal(WorkerFailureCategories.WorkerOperationFailed, exception.FailureCategory);
        Assert.StartsWith(message, exception.Message);
        Assert.Equal("unknown", exception.BlockImportOutcome!.ImportStage);
    }

    [Fact]
    public void ExecuteDirect_NonRecoverableObservationFailureEscapesAfterCleanup()
    {
        var fatal = new Siemens.Engineering.NonRecoverableException("Portal closed.");
        var cleanups = 0;

        var escaped = Assert.Throws<Siemens.Engineering.NonRecoverableException>(() =>
            BlockImportCoordinator.ExecuteDirect(
                sourceApplicable: false,
                (boundary, _) =>
                {
                    boundary.BeforeSiemensCall();
                    boundary.AfterSiemensCallReturned();
                    boundary.RecordReturnedResult(BlockImportReturnedState.Success);
                },
                _ => throw fatal,
                () =>
                {
                    cleanups++;
                    return null;
                }
            )
        );

        Assert.Same(fatal, escaped);
        Assert.Equal(1, cleanups);
    }

    [Fact]
    public void ExecuteDirect_NonRecoverableObservationOnAmbiguousBoundaryEscapesAfterCleanup()
    {
        var fatal = new Siemens.Engineering.NonRecoverableException("Portal closed.");
        var cleanups = 0;

        var escaped = Assert.Throws<Siemens.Engineering.NonRecoverableException>(() =>
            BlockImportCoordinator.ExecuteDirect(
                sourceApplicable: false,
                (boundary, _) =>
                {
                    boundary.BeforeSiemensCall();
                    // The returned state is never recorded, so the boundary snapshot is ambiguous.
                    boundary.AfterSiemensCallReturned();
                    throw new InvalidOperationException("Import failed.");
                },
                _ => throw fatal,
                () =>
                {
                    cleanups++;
                    return null;
                }
            )
        );

        Assert.Same(fatal, escaped);
        Assert.Equal(1, cleanups);
    }

    private static WorkerOperationException ExecuteWithTargetFailure(Exception failure) =>
        Assert.Throws<WorkerOperationException>(() =>
            BlockImportCoordinator.Execute(
                "Main.xml",
                "<Main />",
                (_, _, boundary) =>
                {
                    boundary.BeforeSiemensCall();
                    throw failure;
                },
                _ => UnavailableEvidence()
            )
        );

    private static BlockPostconditionEvidence UnavailableEvidence() =>
        BlockPostconditionEvidence.Import(
            BlockCompileObservation.Unavailable(null),
            "unavailable",
            targetPresent: null
        );

    // Adapts the pre-boundary test shape: an import that always returns successfully and a
    // compile+re-export evidence callback, mapped onto the production boundary overload.
    private static BlockImportResult ExecuteLegacy(
        string documentName,
        string rawContent,
        Action<DirectoryInfo, ParsedBlockImportBundle> importDocuments,
        Func<BlockPostconditionEvidence> verifyPostcondition,
        Action<string>? cleanupDirectory = null
    ) =>
        BlockImportCoordinator.Execute(
            documentName,
            rawContent,
            (directory, bundle, boundary) =>
            {
                boundary.BeforeSiemensCall();
                importDocuments(directory, bundle);
                boundary.AfterSiemensCallReturned();
                boundary.RecordReturnedResult(BlockImportReturnedState.Success);
            },
            compileAllowed =>
                compileAllowed
                    ? UpgradeLegacyEvidence(verifyPostcondition())
                    : BlockPostconditionEvidence.Import(
                        BlockCompileObservation.Unavailable(null),
                        "unavailable",
                        null
                    ),
            cleanupDirectory
        );

    private static BlockPostconditionEvidence UpgradeLegacyEvidence(
        BlockPostconditionEvidence evidence
    )
    {
        var report = new CompileCheckReport
        {
            Scope = "block",
            OverallState = evidence.CompileSucceeded ? "Success" : "Error",
            TotalErrorCount = evidence.CompileSucceeded ? 0 : 1,
        };
        return BlockPostconditionEvidence.Import(
            BlockCompileObservation.FromReport(report),
            evidence.ReExportSucceeded ? "succeeded" : "unavailable",
            evidence.ReExportSucceeded ? true : null,
            evidence.Warnings
        );
    }

    private static CompileCheckReport CleanReport() =>
        new()
        {
            Scope = "block",
            BlockPath = "PLC/Blocks/Main",
            OverallState = "Success",
            Plcs =
            {
                new PlcCompileInfo { PlcName = "PLC", State = "Success" },
            },
        };

    private static void AssertNotStartedXml(WorkerOperationException exception)
    {
        Assert.NotNull(exception.BlockImportOutcome);
        Assert.Equal("not_started", exception.BlockImportOutcome.ImportStage);
        Assert.Equal("unavailable", exception.BlockImportOutcome.ImportResultState);
        Assert.False(exception.BlockImportOutcome.TargetMutationCommitted);
        Assert.Equal("not_started", exception.BlockImportOutcome.CompileStage);
        Assert.Equal("not_started", exception.BlockImportOutcome.FinalReadStage);
        Assert.Equal("not_applicable", exception.BlockImportOutcome.TemporarySourceState);
    }
}
