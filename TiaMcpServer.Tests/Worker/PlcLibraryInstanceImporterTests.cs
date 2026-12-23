using Siemens.Engineering;
using Siemens.Engineering.Compiler;
using Siemens.Engineering.HW;
using Siemens.Engineering.HW.Features;
using Siemens.Engineering.Library.Types;
using Siemens.Engineering.SW;
using Siemens.Engineering.SW.Blocks;
using Siemens.Engineering.SW.ExternalSources;
using Siemens.Engineering.SW.Types;
using TiaMcpServer.Contracts.Block;
using TiaMcpServer.Contracts.Plc;
using TiaMcpServer.Contracts.Shared;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OpennessWorker.Openness.Block;
using TiaMcpServer.OpennessWorker.Openness.Plc;
using TiaMcpServer.OpennessWorker.Worker;
using Xunit;
using SiemensProject = Siemens.Engineering.Project;

namespace TiaMcpServer.Tests.Worker;

public sealed class PlcLibraryInstanceImporterTests
{
    public static TheoryData<string, string> Routes =>
        new()
        {
            { "FB", "xml" },
            { "FC", "xml" },
            { "FB", "simaticSd" },
            { "FC", "simaticSd" },
            { "FB", "source" },
            { "FC", "source" },
            { "UDT", "xml" },
            { "UDT", "source" },
        };

    public static IEnumerable<object[]> LinkedRoutes =>
        from route in Routes
        from state in new[] { LibraryTypeVersionState.InWork, LibraryTypeVersionState.Committed }
        from nativeRefuses in new[] { false, true }
        select new object[] { route[0], route[1], state, nativeRefuses };

    public static IEnumerable<object[]> XmlIdentityCases =>
        from kind in new[] { "FB", "FC" }
        from route in new[] { "xmlOnly", "xml", "simaticSd" }
        from drift in new[] { "target", "group", "owner" }
        select new object[] { kind, route, drift };

    [Theory]
    [InlineData("FB", "source")]
    [InlineData("FC", "source")]
    [InlineData("UDT", "source")]
    [InlineData("UDT", "xml")]
    public void EmptyCurrentExportCannotAuthorizeReplacementEvenWithItsMatchingHash(
        string kind,
        string route
    )
    {
        var fixture = new Fixture(kind, route, nested: true);
        // Keep the submitted replacement valid; only the fresh native export becomes empty.
        fixture.ReplaceExportedText(string.Empty);
        Assert.Empty(fixture.FreshExport());
        var matchingEmptyHash = ContentHashRules.Compute(route, string.Empty);
        using var scope = new PlcWriteExecutionScope(
            fixture.IsType ? "update_type_content" : "update_block_logic"
        );

        var failure = Record.Exception(() => fixture.ImportWithExpectedHash(matchingEmptyHash));

        Assert.Equal(0, fixture.NativeMutationCalls);
        Assert.Equal(0, fixture.SourceCreateCalls);
        fixture.AssertPreMutationFailure(failure, WorkerFailureCategories.WorkerOperationFailed);
        AssertExecutionTarget(scope, fixture.IsType, PlcWriteMutationStates.None, nested: true);
        fixture.AssertSourcesRemoved();
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public void ExecutionEvidence_UsesResolvedOwnerAndNestedPathForLegacyAlias(
        string kind,
        string route
    )
    {
        var fixture = new Fixture(kind, route, nested: true);
        fixture.Plc.BlockGroup.Groups.Items.Add(
            new PlcBlockUserGroup
            {
                Name = "Unrelated",
                NameFailure = new EngineeringException(
                    "unrelated folder name is not target evidence"
                ),
            }
        );
        fixture.Plc.TypeGroup.Groups.Items.Add(
            new PlcTypeUserGroup
            {
                Name = "Unrelated",
                NameFailure = new EngineeringException(
                    "unrelated folder name is not target evidence"
                ),
            }
        );
        using var scope = new PlcWriteExecutionScope(
            fixture.IsType ? "update_type_content" : "update_block_logic"
        );

        fixture.ImportAtPath("Station/Object");

        AssertExecutionTarget(scope, fixture.IsType, PlcWriteMutationStates.Possible, nested: true);
        Assert.Equal(1, fixture.NativeMutationCalls);
        fixture.AssertSourcesRemoved();
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public void ExecutionEvidence_StaleHashRetainsTargetWithoutPossibleMutation(
        string kind,
        string route
    )
    {
        var fixture = new Fixture(kind, route, nested: true);
        fixture.CommitRequestedMarker();
        using var scope = new PlcWriteExecutionScope(
            fixture.IsType ? "update_type_content" : "update_block_logic"
        );

        fixture.AssertPreMutationFailure(
            Record.Exception(fixture.Import),
            WorkerFailureCategories.StateChanged
        );

        AssertExecutionTarget(scope, fixture.IsType, PlcWriteMutationStates.None, nested: true);
        Assert.Equal(0, fixture.SourceCreateCalls);
        Assert.Equal(0, fixture.NativeMutationCalls);
    }

    [Theory]
    [InlineData("FB")]
    [InlineData("UDT")]
    public void ExecutionEvidence_CleanedSourceStillRecordsPossibleMutationAfterLateRefusal(
        string kind
    )
    {
        var fixture = new Fixture(kind, "source", nested: true);
        fixture.AfterSourceCreated = fixture.RemoveTarget;
        using var scope = new PlcWriteExecutionScope(
            fixture.IsType ? "update_type_content" : "update_block_logic"
        );

        fixture.AssertPreMutationFailure(
            Record.Exception(fixture.Import),
            WorkerFailureCategories.TargetNotFound
        );

        AssertExecutionTarget(scope, fixture.IsType, PlcWriteMutationStates.Possible, nested: true);
        Assert.Equal(1, fixture.SourceCreateCalls);
        Assert.Equal(0, fixture.NativeMutationCalls);
        fixture.AssertSourcesRemoved();
    }

    [Theory]
    [InlineData("FB")]
    [InlineData("UDT")]
    public void ExecutionEvidence_ThrowingSourceRegistrationRetainsPossibleMutationAndTarget(
        string kind
    )
    {
        var fixture = new Fixture(kind, "source", nested: true);
        var nativeFailure = new EngineeringTargetInvocationException(
            "source registration did not return"
        );
        fixture.AfterSourceCreated = () => throw nativeFailure;
        using var scope = new PlcWriteExecutionScope(
            fixture.IsType ? "update_type_content" : "update_block_logic"
        );

        var error = Record.Exception(fixture.Import);

        Assert.IsType<WorkerOperationException>(error);
        AssertExecutionTarget(scope, fixture.IsType, PlcWriteMutationStates.Possible, nested: true);
        Assert.Equal(1, fixture.SourceCreateCalls);
        Assert.Equal(0, fixture.NativeMutationCalls);
    }

    [Theory]
    [InlineData("FB")]
    [InlineData("UDT")]
    public void ExecutionEvidence_LateSourceRefusalWithCleanupResidueRetainsPossibleMutation(
        string kind
    )
    {
        var fixture = new Fixture(kind, "source", nested: true);
        fixture.AfterSourceCreated = fixture.RemoveTarget;
        fixture.SourceDeleteFailure = new EngineeringException("source cleanup refused");
        using var scope = new PlcWriteExecutionScope(
            fixture.IsType ? "update_type_content" : "update_block_logic"
        );

        var failure = Assert.IsType<WorkerOperationException>(Record.Exception(fixture.Import));

        Assert.Equal(WorkerFailureCategories.WorkerOperationFailed, failure.FailureCategory);
        Assert.Contains(
            BlockImportDiagnosticSanitizer.SourceNodeCleanupWarning(),
            failure.Warnings
        );
        AssertExecutionTarget(scope, fixture.IsType, PlcWriteMutationStates.Possible, nested: true);
        Assert.Equal(1, fixture.SourceCreateCalls);
        Assert.Equal(0, fixture.NativeMutationCalls);
        Assert.Single(fixture.Plc.ExternalSourceGroup.ExternalSources.Items);
        Assert.Equal(1, Assert.Single(fixture.Sources).DeleteCalls);
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public void ExecutionEvidence_NativeFailureRetainsPossibleMutationAndCanonicalTarget(
        string kind,
        string route
    )
    {
        var fixture = new Fixture(kind, route, nested: true);
        var nativeFailure = new EngineeringTargetInvocationException(
            "native call failed after possible change"
        );
        fixture.AtNativeMutation = () =>
        {
            fixture.CommitRequestedMarker();
            throw nativeFailure;
        };
        using var scope = new PlcWriteExecutionScope(
            fixture.IsType ? "update_type_content" : "update_block_logic"
        );

        fixture.AssertNativeFailure(Record.Exception(fixture.Import), nativeFailure);

        AssertExecutionTarget(scope, fixture.IsType, PlcWriteMutationStates.Possible, nested: true);
        Assert.Equal(1, fixture.NativeMutationCalls);
        fixture.AssertSourcesRemoved();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExecutionEvidence_DisabledForReadsDoesNotDemandLegacyAncestorNames(bool isType)
    {
        var fixture = new Fixture(isType ? "UDT" : "FB", "xml", nested: true);
        var unreadable = new EngineeringException(
            "legacy reads did not need the selected ancestor name"
        );
        if (isType)
            fixture.Plc.TypeGroup.Groups.Single().NameFailure = unreadable;
        else
            fixture.Plc.BlockGroup.Groups.Single().NameFailure = unreadable;
        using var scope = new PlcWriteExecutionScope(
            isType ? "get_type_content" : "get_block_content"
        );

        NamedObject actual = isType
            ? PlcTypeTargetResolver
                .ResolveForExport(fixture.Project, PlcTypeAddress.Parse("Station/Object"))
                .Type!
            : BlockTargetResolver
                .ResolveForExport(fixture.Project, BlockAddress.Parse("Station/Object"))
                .Block!;

        Assert.Same(fixture.Target, actual);
        Assert.Null(scope.Snapshot());
        Assert.Equal(0, fixture.NativeMutationCalls);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ExecutionEvidence_ResolverRetainsActualSoftwareUnitPlacement(
        bool isType,
        bool deterministic
    )
    {
        var fixture = new Fixture(isType ? "UDT" : "FB", "xml", nested: true);
        var unit = new Siemens.Engineering.SW.Units.PlcUnit { Name = "UnitA" };
        fixture.Plc.UnitProvider = new Siemens.Engineering.SW.Units.PlcUnitProvider();
        fixture.Plc.UnitProvider.UnitGroup.Units.Items.Add(unit);
        unit.BlockGroup.Groups.Items.Add(fixture.Plc.BlockGroup.Groups.Single());
        fixture.Plc.BlockGroup.Groups.Items.Clear();
        unit.TypeGroup.Groups.Items.Add(fixture.Plc.TypeGroup.Groups.Single());
        fixture.Plc.TypeGroup.Groups.Items.Clear();
        using var scope = new PlcWriteExecutionScope(
            isType ? "update_type_content" : "update_block_logic"
        );
        var targetPath = deterministic
            ? "station/Units/unita/" + (isType ? "Types/" : "Blocks/") + "nested/Object"
            : "station/Object";
        (string? DeviceName, string? PlcName, string? GroupPath) actual;

        if (isType)
        {
            var target = PlcTypeTargetResolver.ResolveForImport(
                fixture.Project,
                PlcTypeAddress.Parse(targetPath)
            );
            Assert.Same(fixture.Target, target.Type);
            Assert.Same(unit.ExternalSourceGroup, target.ExternalSourceGroup);
            actual = (target.DeviceName, target.PlcName, target.CanonicalGroupPath);
        }
        else
        {
            var target = BlockTargetResolver.ResolveForImport(
                fixture.Project,
                BlockAddress.Parse(targetPath)
            );
            Assert.Same(fixture.Target, target.Block);
            actual = (target.DeviceName, target.PlcName, target.CanonicalGroupPath);
        }

        Assert.Equal("Station", actual.DeviceName);
        Assert.Equal("PLC", actual.PlcName);
        Assert.Equal(
            "PLC/Units/UnitA/" + (isType ? "Types/" : "Blocks/") + "Nested",
            actual.GroupPath
        );
        Assert.Equal(PlcWriteMutationStates.None, scope.Snapshot()!.MutationState);
        Assert.Equal(0, fixture.NativeMutationCalls);
    }

    private static void AssertExecutionTarget(
        PlcWriteExecutionScope scope,
        bool isType,
        string mutationState,
        bool nested
    )
    {
        var execution = Assert.IsType<PlcWriteExecutionInfo>(scope.Snapshot());
        Assert.Equal(mutationState, execution.MutationState);
        var target = Assert.IsType<PlcWriteExecutionTargetInfo>(execution.Target);
        Assert.Equal("Station", target.DeviceName);
        Assert.Equal("PLC", target.PlcName);
        Assert.Equal(isType ? "Type" : "Block", target.Kind);
        Assert.Equal("Object", target.Name);
        var expected =
            "PLC/" + (isType ? "Types/" : "Blocks/") + (nested ? "Nested/" : "") + "Object";
        Assert.Equal(expected, isType ? target.TypePath : target.BlockPath);
    }

    [Theory]
    [InlineData("FB")]
    [InlineData("FC")]
    [InlineData("UDT")]
    // The hash is valid and PlainControlsReachRealImportOrGeneration imports the same document under
    // its own name, so only the declared name can cause this refusal.
    public void SourceDeclaringAnotherNameIsRefusedBeforeAnyMutation(string kind)
    {
        var fixture = new Fixture(kind, "source");
        fixture.SubmitSourceDeclaring("Other");

        var error = Record.Exception(fixture.Import);

        fixture.AssertPreMutationFailure(error, WorkerFailureCategories.ValidationError);
        Assert.Equal(0, fixture.SourceCreateCalls);
        Assert.Equal(0, fixture.NativeMutationCalls);
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public void PlainControlsReachRealImportOrGeneration(string kind, string route)
    {
        var fixture = new Fixture(kind, route);

        var error = Record.Exception(fixture.Import);

        Assert.Null(error);
        Assert.Equal(1, fixture.NativeMutationCalls);
        Assert.Equal(route == "source" ? 1 : 0, fixture.SourceCreateCalls);
        fixture.AssertSourcesRemoved();
    }

    [Theory]
    [MemberData(nameof(LinkedRoutes))]
    public void LinkedInWorkAndCommittedDeferAcceptanceToRealNativeMutation(
        string kind,
        string route,
        LibraryTypeVersionState state,
        bool nativeRefuses
    )
    {
        var fixture = new Fixture(kind, route);
        fixture.Link(state);
        var nativeFailure = new EngineeringException(
            "Native mutation refused this library instance."
        );
        if (nativeRefuses)
            fixture.AtNativeMutation = () => throw nativeFailure;

        var error = Record.Exception(fixture.Import);

        Assert.Equal(1, fixture.NativeMutationCalls);
        Assert.Equal(route == "source" ? 1 : 0, fixture.SourceCreateCalls);
        Assert.Equal(0, fixture.Target.LibraryTypeInstanceInfoRequests);
        if (nativeRefuses)
            fixture.AssertNativeFailure(error, nativeFailure);
        else
            Assert.Null(error);
        fixture.AssertSourcesRemoved();
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public void LinkAppearingDuringFreshExportDoesNotPreventNativeDispatch(
        string kind,
        string route
    )
    {
        var fixture = new Fixture(kind, route);
        fixture.AfterExport = () => fixture.Link(LibraryTypeVersionState.InWork);

        var error = Record.Exception(fixture.Import);

        Assert.Null(error);
        Assert.Equal(1, fixture.NativeMutationCalls);
        Assert.Equal(0, fixture.Target.LibraryTypeInstanceInfoRequests);
        fixture.AssertSourcesRemoved();
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public void MissingAfterFreshExportNeverCreatesThroughImportOrGeneration(
        string kind,
        string route
    )
    {
        var fixture = new Fixture(kind, route);
        fixture.AfterExport = fixture.RemoveTarget;

        var error = Record.Exception(fixture.Import);

        Assert.Equal(0, fixture.SourceCreateCalls);
        Assert.Equal(0, fixture.NativeMutationCalls);
        fixture.AssertPreMutationFailure(error, WorkerFailureCategories.TargetNotFound);
        fixture.AssertSourcesRemoved();
    }

    [Theory]
    [MemberData(nameof(XmlIdentityCases))]
    public void XmlTargetOrOwnerDriftAfterExportRefusesBothNativeImportRoutes(
        string kind,
        string route,
        string drift
    )
    {
        var fixture = new Fixture(kind, route, nested: true);
        fixture.AssertXmlRouteShape();
        fixture.AfterExport = drift switch
        {
            "target" => fixture.ReplaceTarget,
            "group" => fixture.ReplaceBlockGroup,
            _ => fixture.ReplaceOwner,
        };

        var error = Record.Exception(fixture.Import);

        Assert.Equal(0, fixture.NativeMutationCalls);
        Assert.Equal(0, fixture.SourceCreateCalls);
        fixture.AssertPreMutationFailure(error, WorkerFailureCategories.StateChanged);
        fixture.AssertSourcesRemoved();
    }

    [Theory]
    [InlineData("FB", "source", false)]
    [InlineData("FC", "source", true)]
    [InlineData("UDT", "xml", false)]
    [InlineData("UDT", "source", true)]
    public void ReplacementAfterFreshExportIsRefusedBeforeStaging(
        string kind,
        string route,
        bool nested
    )
    {
        var fixture = new Fixture(kind, route, nested);
        fixture.AfterExport = fixture.ReplaceTarget;

        var error = Record.Exception(fixture.Import);

        Assert.Equal(0, fixture.SourceCreateCalls);
        Assert.Equal(0, fixture.NativeMutationCalls);
        fixture.AssertPreMutationFailure(error, WorkerFailureCategories.StateChanged);
    }

    [Theory]
    [InlineData("FB", "source", false)]
    [InlineData("FC", "source", true)]
    [InlineData("UDT", "xml", false)]
    [InlineData("UDT", "source", true)]
    public void OwnerDriftAfterFreshExportIsRefusedBeforeStaging(
        string kind,
        string route,
        bool nested
    )
    {
        var fixture = new Fixture(kind, route, nested);
        fixture.AfterExport = fixture.ReplaceOwner;

        var error = Record.Exception(fixture.Import);

        Assert.Equal(0, fixture.SourceCreateCalls);
        Assert.Equal(0, fixture.NativeMutationCalls);
        fixture.AssertPreMutationFailure(error, WorkerFailureCategories.StateChanged);
    }

    [Theory]
    [InlineData("FB", false, "missing")]
    [InlineData("FC", true, "replacement")]
    [InlineData("UDT", false, "missing")]
    [InlineData("UDT", true, "replacement")]
    [InlineData("FB", true, "owner")]
    [InlineData("UDT", true, "owner")]
    public void DriftAfterSourceRegistrationRefusesGenerationAndCleansUp(
        string kind,
        bool nested,
        string drift
    )
    {
        var fixture = new Fixture(kind, "source", nested);
        fixture.AfterSourceCreated = drift switch
        {
            "missing" => fixture.RemoveTarget,
            "replacement" => fixture.ReplaceTarget,
            _ => fixture.ReplaceOwner,
        };

        var error = Record.Exception(fixture.Import);

        Assert.Equal(1, fixture.SourceCreateCalls);
        Assert.Equal(0, fixture.NativeMutationCalls);
        fixture.AssertPreMutationFailure(
            error,
            drift == "missing"
                ? WorkerFailureCategories.TargetNotFound
                : WorkerFailureCategories.StateChanged
        );
        fixture.AssertSourcesRemoved();
    }

    [Theory]
    [InlineData("FB", "missing")]
    [InlineData("FB", "replacement")]
    [InlineData("UDT", "missing")]
    [InlineData("UDT", "replacement")]
    public void LateRefusalWithFailedSourceCleanupIsNotReportedAsUnmutated(
        string kind,
        string drift
    )
    {
        // A precondition refusal tells the host this item changed nothing. A temporary source
        // node that could not be removed is a change, so the refusal must not keep that category.
        var fixture = new Fixture(kind, "source");
        fixture.AfterSourceCreated =
            drift == "missing" ? fixture.RemoveTarget : fixture.ReplaceTarget;
        fixture.SourceDeleteFailure = new EngineeringException("Source cleanup refused.");

        var error = Record.Exception(fixture.Import);

        Assert.Equal(0, fixture.NativeMutationCalls);
        var failure = Assert.IsType<WorkerOperationException>(error);
        Assert.Equal(WorkerFailureCategories.WorkerOperationFailed, failure.FailureCategory);
        Assert.Contains(
            BlockImportDiagnosticSanitizer.SourceNodeCleanupWarning(),
            failure.Warnings
        );
        Assert.Equal("not_started", failure.BlockImportOutcome!.ImportStage);
        Assert.False(failure.BlockImportOutcome.TargetMutationCommitted);
        Assert.Equal("residue_possible", failure.BlockImportOutcome.TemporarySourceState);
        Assert.Single(fixture.Plc.ExternalSourceGroup.ExternalSources.Items);
        Assert.Equal(1, Assert.Single(fixture.Sources).DeleteCalls);
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public void NativeThrowAfterRequestedMarkerBecomesExportableRemainsFailed(
        string kind,
        string route
    )
    {
        var fixture = new Fixture(kind, route);
        fixture.RequestMarker();
        var nativeFailure = new EngineeringException(
            "Native mutation threw after an observable change."
        );
        fixture.AtNativeMutation = () =>
        {
            fixture.CommitRequestedMarker();
            throw nativeFailure;
        };

        var error = Record.Exception(fixture.Import);

        Assert.Equal(1, fixture.NativeMutationCalls);
        var failure = fixture.AssertNativeFailure(error, nativeFailure);
        Assert.True(fixture.FinalExportReads > 0);
        Assert.Equal("unknown", failure.BlockImportOutcome!.ImportStage);
        Assert.Equal("succeeded", failure.BlockImportOutcome.FinalReadStage);
        Assert.True(failure.BlockImportOutcome.TargetPresent);
        Assert.Null(failure.BlockImportOutcome.TargetMutationCommitted);
        Assert.Contains("ProbeAdded", fixture.FreshExport(), StringComparison.Ordinal);
        fixture.AssertSourcesRemoved();
    }

    [Theory]
    [InlineData("FB", "xml", false)]
    [InlineData("FB", "source", false)]
    [InlineData("UDT", "xml", false)]
    [InlineData("UDT", "source", false)]
    [InlineData("FB", "xml", true)]
    [InlineData("FB", "source", true)]
    [InlineData("UDT", "xml", true)]
    [InlineData("UDT", "source", true)]
    public void InitialTargetReadFatalLossEscapesOriginalBeforeMutation(
        string kind,
        string route,
        bool wrapped
    )
    {
        var fixture = new Fixture(kind, route);
        var failure = Fatal(wrapped);
        fixture.Target.NameFailure = failure;

        var actual = Record.Exception(fixture.Import);

        Assert.Equal(0, fixture.NativeMutationCalls);
        Assert.Equal(0, fixture.SourceCreateCalls);
        Assert.Same(failure, actual);
    }

    [Theory]
    [InlineData("FB", false)]
    [InlineData("UDT", false)]
    [InlineData("FB", true)]
    [InlineData("UDT", true)]
    public void AdjacentSourceTargetReadFatalLossEscapesOriginalAfterCleanup(
        string kind,
        bool wrapped
    )
    {
        var fixture = new Fixture(kind, "source");
        var failure = Fatal(wrapped);
        fixture.AfterSourceCreated = () => fixture.Target.NameFailure = failure;

        var actual = Record.Exception(fixture.Import);

        Assert.Equal(0, fixture.NativeMutationCalls);
        Assert.Equal(1, fixture.SourceCreateCalls);
        fixture.AssertSourcesRemoved();
        Assert.Same(failure, actual);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AdjacentFatalTargetFailureCleansXmlStagingAndEscapesOriginal(bool wrapped)
    {
        var failure = Fatal(wrapped);
        string? staging = null;

        var actual = Record.Exception(() =>
            BlockImportCoordinator.Execute(
                "Object.xml",
                "<Document />",
                (_, _, _) => throw failure,
                _ => throw new InvalidOperationException("A refused import must not verify."),
                createStagingDirectory: path =>
                {
                    staging = path;
                    Directory.CreateDirectory(path);
                }
            )
        );

        Assert.NotNull(staging);
        Assert.False(Directory.Exists(staging));
        Assert.Same(failure, actual);
    }

    [Fact]
    public void BlockUpdate_PortalLostWhileRegisteringSourceCleansStaging()
    {
        var fixture = new Fixture("FB", "source")
        {
            AtSourceCreation = () => throw new NonRecoverableException("Portal closed."),
        };

        var response = fixture.ImportThroughWorkerExecution();

        Assert.Equal(1, fixture.SourceCreateCalls);
        Assert.Equal(0, fixture.NativeMutationCalls);
        fixture.AssertSourcesRemoved();
        Assert.False(response.Success);
        Assert.Equal(WorkerFailureCategories.PortalLost, response.FailureCategory);
        Assert.Null(response.EngineeringError);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BlockUpdate_PortalLostWhileDeletingSourceCleansStaging(bool useDisposalEvent)
    {
        var fixture = new Fixture("FB", "source");
        var portalDisposalRevision = 0L;
        fixture.AtSourceDeletion = () =>
        {
            if (useDisposalEvent)
            {
                portalDisposalRevision++;
                throw new EngineeringException("Source deletion failed.");
            }
            throw new NonRecoverableException("Portal closed.");
        };
        long ReadRevision() => portalDisposalRevision;
        using var execution = new PlcWriteExecutionScope("update_block_logic", ReadRevision);

        var response = fixture.ImportThroughWorkerExecution(ReadRevision);

        Assert.Equal(1, fixture.NativeMutationCalls);
        Assert.Equal(1, Assert.Single(fixture.Sources).DeleteCalls);
        fixture.AssertSourceStagingCleaned();
        Assert.False(response.Success);
        Assert.Equal(WorkerFailureCategories.PortalLost, response.FailureCategory);
        Assert.Null(response.EngineeringError);
    }

    [Theory]
    [InlineData("FB")]
    [InlineData("UDT")]
    public void SourceImport_PortalLostDuringGenerationPreservesFailureAndCleansStaging(string kind)
    {
        var generationFailure = new NonRecoverableException("Portal closed during generation.");
        var fixture = new Fixture(kind, "source")
        {
            AtNativeMutation = () => throw generationFailure,
            AtSourceDeletion = () => throw new NonRecoverableException("Deletion also failed."),
        };

        var actual = Record.Exception(fixture.Import);

        Assert.Same(generationFailure, actual);
        Assert.Equal(1, fixture.NativeMutationCalls);
        Assert.Equal(1, Assert.Single(fixture.Sources).DeleteCalls);
        fixture.AssertSourceStagingCleaned();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BlockUpdate_PortalLostDuringCompilePreservesImportEvidenceAndSkipsFinalRead(
        bool useDisposalEvent
    )
    {
        var fixture = new Fixture("FB", "xml");
        var portalDisposalRevision = 0L;
        Assert.IsType<FB>(fixture.Target).CompilerService = new ThrowingCompiler(() =>
        {
            if (useDisposalEvent)
            {
                portalDisposalRevision++;
                return new EngineeringException("Compile failed.");
            }
            return new NonRecoverableException("Portal closed.");
        });
        long ReadRevision() => portalDisposalRevision;
        using var execution = new PlcWriteExecutionScope("update_block_logic", ReadRevision);

        var response = fixture.ImportThroughWorkerExecution(ReadRevision);

        Assert.Equal(1, fixture.NativeMutationCalls);
        Assert.Equal(0, fixture.FinalExportReads);
        Assert.False(response.Success);
        Assert.Equal(WorkerFailureCategories.PortalLost, response.FailureCategory);
        Assert.Null(response.EngineeringError);
        var outcome = Assert.IsType<BlockImportOutcomeInfo>(response.BlockImportOutcome);
        Assert.Equal("completed", outcome.ImportStage);
        Assert.True(outcome.TargetMutationCommitted);
        Assert.Equal("unavailable", outcome.CompileStage);
        Assert.Equal("unavailable", outcome.FinalReadStage);
        Assert.Null(outcome.TargetPresent);
    }

    [Fact]
    public void BlockUpdate_PortalLostResolvingFinalTargetSkipsExport()
    {
        var fixture = new Fixture("FB", "source") { DeferBlockCompilation = true };
        fixture.AtNativeMutation = () =>
            fixture.Target.NameFailure = new NonRecoverableException("Portal closed.");

        var response = fixture.ImportThroughWorkerExecution();

        Assert.Equal(1, fixture.NativeMutationCalls);
        Assert.Equal(0, fixture.FinalExportReads);
        fixture.AssertSourcesRemoved();
        Assert.False(response.Success);
        Assert.Equal(WorkerFailureCategories.PortalLost, response.FailureCategory);
        Assert.Null(response.EngineeringError);
    }

    [Theory]
    [InlineData("xml")]
    [InlineData("source")]
    public void BlockUpdate_PortalLostDuringFinalExportCleansVerificationStaging(string route)
    {
        var fixture = new Fixture("FB", route)
        {
            FinalExportFailure = new NonRecoverableException("Portal closed."),
        };

        var response = fixture.ImportThroughWorkerExecution();

        Assert.Equal(1, fixture.NativeMutationCalls);
        Assert.Equal(1, fixture.FinalExportReads);
        Assert.NotNull(fixture.FinalExportStagingDirectory);
        Assert.False(Directory.Exists(fixture.FinalExportStagingDirectory));
        fixture.AssertSourcesRemoved();
        Assert.False(response.Success);
        Assert.Equal(WorkerFailureCategories.PortalLost, response.FailureCategory);
        Assert.Null(response.EngineeringError);
    }

    private static Exception Fatal(bool wrapped) =>
        wrapped
            ? new WorkerOperationException(
                WorkerFailureCategories.PortalLost,
                "Portal lost during target access."
            )
            : new NonRecoverableException("Portal lost during target access.");

    [Theory]
    [InlineData("xml", "not_applicable")]
    [InlineData("source", "removed")]
    public void TypeUpdate_UnrelatedCompileErrorsDoNotFailAnAppliedUpdate(
        string route,
        string temporarySourceState
    )
    {
        // #261: another block is broken, so the whole-PLC compile reports errors.
        var fixture = new Fixture("UDT", route, nested: true);
        fixture.Plc.CompilerService = new FailingCompiler();

        fixture.Import();

        var (info, result) = fixture.TypeResult!.Value;
        Assert.Equal("update_type_content", info.Operation);
        Assert.Equal("completed", result.Outcome.ImportStage);
        Assert.Equal("failed", result.Outcome.CompileStage);
        Assert.Equal("succeeded", result.Outcome.FinalReadStage);
        Assert.True(result.Outcome.TargetPresent);
        Assert.Equal(temporarySourceState, result.Outcome.TemporarySourceState);
        Assert.True(fixture.FinalExportReads > 0);
        fixture.AssertSourcesRemoved();
    }

    [Theory]
    [InlineData("xml")]
    [InlineData("source")]
    public void TypeUpdate_RefusedFinalReadFailsPostconditionWithOutcome(string route)
    {
        var fixture = new Fixture("UDT", route, nested: true);
        fixture.FinalExportFailure = new EngineeringException("Type is inconsistent.");

        var failure = Assert.IsType<WorkerOperationException>(Record.Exception(fixture.Import));

        Assert.Equal(WorkerFailureCategories.PostconditionFailed, failure.FailureCategory);
        Assert.Equal("completed", failure.BlockImportOutcome!.ImportStage);
        Assert.Equal("succeeded", failure.BlockImportOutcome.CompileStage);
        Assert.Equal("unavailable", failure.BlockImportOutcome.FinalReadStage);
        Assert.DoesNotContain("inconsistent", failure.Message, StringComparison.Ordinal);
        Assert.Null(failure.EngineeringError);
        fixture.AssertSourcesRemoved();
    }

    [Theory]
    [InlineData("xml")]
    [InlineData("source")]
    public void TypeUpdate_NonRecoverableFinalReadEscapesUnchanged(string route)
    {
        var fixture = new Fixture("UDT", route, nested: true);
        var fatal = new NonRecoverableException("Portal closed.");
        fixture.FinalExportFailure = fatal;

        Assert.Same(fatal, Record.Exception(fixture.Import));
        fixture.AssertSourcesRemoved();
    }

    [Theory]
    [InlineData("xml")]
    [InlineData("source")]
    public void TypeUpdate_PreflightRefusalsCarryNotStartedOutcome(string route)
    {
        // The dispatch decorator would otherwise stamp "unknown" on a refusal that changed nothing.
        var stale = new Fixture("UDT", route);
        stale.CommitRequestedMarker();
        var staleFailure = stale.AssertPreMutationFailure(
            Record.Exception(stale.Import),
            WorkerFailureCategories.StateChanged
        );
        Assert.Equal(
            route == "source" ? "not_created" : "not_applicable",
            staleFailure.BlockImportOutcome!.TemporarySourceState
        );

        var missing = new Fixture("UDT", route);
        missing.AssertPreMutationFailure(
            Record.Exception(() => missing.ImportAtPath("PLC/Types/Absent")),
            WorkerFailureCategories.TargetNotFound
        );
        Assert.Equal(0, missing.NativeMutationCalls);
    }

    private sealed class SuccessCompiler : ICompilable
    {
        public CompilerResult Compile() => new() { State = CompilerResultState.Success };
    }

    private sealed class FailingCompiler : ICompilable
    {
        public CompilerResult Compile() =>
            new() { State = CompilerResultState.Error, ErrorCount = 1 };
    }

    private sealed class ThrowingCompiler(Func<Exception> failure) : ICompilable
    {
        public CompilerResult Compile() => throw failure();
    }

    private sealed class Fixture
    {
        private readonly string kind;
        private readonly string route;
        private string content;
        private readonly string expectedHash;
        private readonly string path;
        private string xml;
        private string sourceText;
        private readonly PlcBlockGroup blockGroup;
        private readonly PlcTypeGroup typeGroup;
        private readonly DeviceItem ownerItem;
        private readonly bool nested;
        private readonly List<PlcBlockGroup> blockGroups = new();
        private readonly List<PlcTypeGroup> typeGroups = new();
        private readonly List<PlcExternalSourceSystemGroup> sourceGroups = new();
        public SiemensProject Project { get; } =
            new() { Path = new FileInfo(@"C:\fixture\fixture.ap21") };
        public PlcSoftware Plc { get; } =
            new() { Name = "PLC", CompilerService = new SuccessCompiler() };
        public NamedObject Target { get; }
        public bool IsType => kind == "UDT";
        public Action? AfterExport { get; set; }
        public Action? AtSourceCreation { get; set; }
        public Action? AtSourceDeletion { get; set; }
        public Action? AfterSourceCreated { get; set; }
        public Action? AtNativeMutation { get; set; }
        public bool DeferBlockCompilation { get; set; }
        public Exception? SourceDeleteFailure { get; set; }
        public List<PlcExternalSource> Sources { get; } = new();
        public int FinalExportReads { get; private set; }
        public string? FinalExportStagingDirectory { get; private set; }

        /// <summary>Thrown by every export once a native mutation ran (the final read).</summary>
        public Exception? FinalExportFailure { get; set; }

        public (PlcTypeImportResultInfo Info, BlockImportResult Result)? TypeResult
        {
            get;
            private set;
        }
        public int SourceCreateCalls =>
            sourceGroups.Sum(group => group.ExternalSources.CreateFromFileCalls.Count);
        public int NativeMutationCalls =>
            blockGroups.Sum(group =>
                group.Blocks.ImportCalls.Count + group.Blocks.ImportFromDocumentsCalls.Count
            )
            + typeGroups.Sum(group => group.Types.ImportCalls.Count)
            + Sources.Sum(source => source.GenerateCalls);

        public Fixture(string kind, string route, bool nested = false)
        {
            this.kind = kind;
            this.route = route;
            this.nested = nested;
            Target = CreateTarget();
            var device = new Device { Name = "Station" };
            ownerItem = new DeviceItem { Container = new SoftwareContainer { Software = Plc } };
            device.DeviceItems.Items.Add(ownerItem);
            Project.Devices.Items.Add(device);
            blockGroup = nested ? Plc.BlockGroup.Groups.Create("Nested") : Plc.BlockGroup;
            var typeChild = new PlcTypeUserGroup { Name = "Nested" };
            if (nested)
                Plc.TypeGroup.Groups.Items.Add(typeChild);
            typeGroup = nested ? typeChild : Plc.TypeGroup;
            RegisterGroups(blockGroup, typeGroup, Plc.ExternalSourceGroup);
            path = "PLC/" + (IsType ? "Types/" : "Blocks/") + (nested ? "Nested/" : "") + "Object";
            var xmlKind = IsType ? "SW.Types.PlcStruct" : "SW.Blocks." + kind;
            xml =
                $"<Document><{xmlKind}><AttributeList><Name>Object</Name></AttributeList></{xmlKind}></Document>";
            sourceText = kind switch
            {
                "FB" => "FUNCTION_BLOCK \"Object\"\nBEGIN\nEND_FUNCTION_BLOCK",
                "FC" => "FUNCTION \"Object\" : Void\nBEGIN\nEND_FUNCTION",
                _ => "TYPE \"Object\"\nSTRUCT\nField : Bool;\nEND_STRUCT;\nEND_TYPE",
            };
            ConfigureExports(Target, Plc.ExternalSourceGroup);
            if (IsType)
                typeGroup.Types.Items.Add((PlcType)Target);
            else
                blockGroup.Blocks.Items.Add((PlcBlock)Target);
            content = FreshExport();
            expectedHash = ContentHashRules.Compute(route == "source" ? "source" : "xml", content);
        }

        private NamedObject CreateTarget() =>
            kind switch
            {
                "FB" => new FB { Name = "Object" },
                "FC" => new FC { Name = "Object" },
                _ => new PlcType { Name = "Object" },
            };

        private void RegisterGroups(
            PlcBlockGroup blocks,
            PlcTypeGroup types,
            PlcExternalSourceSystemGroup sources
        )
        {
            blockGroups.Add(blocks);
            typeGroups.Add(types);
            sourceGroups.Add(sources);
            blocks.Blocks.ImportAction = (_, _) =>
            {
                AtNativeMutation?.Invoke();
                return blocks.Blocks.Items.ToList();
            };
            blocks.Blocks.ImportFromDocumentsAction = (_, _, _) =>
            {
                AtNativeMutation?.Invoke();
                return new() { State = DocumentResultState.Success };
            };
            types.Types.ImportAction = (_, _) =>
            {
                AtNativeMutation?.Invoke();
                return types.Types.Items.ToList();
            };
            sources.ExternalSources.CreateFromFileAction = (_, _) =>
            {
                AtSourceCreation?.Invoke();
                var source = new PlcExternalSource
                {
                    GenerateAction = (_, _) =>
                    {
                        AtNativeMutation?.Invoke();
                        return new List<IEngineeringObject> { Target };
                    },
                };
                source.DeleteAction = () =>
                {
                    AtSourceDeletion?.Invoke();
                    if (SourceDeleteFailure is not null)
                        throw SourceDeleteFailure;
                    sources.ExternalSources.Items.Remove(source);
                };
                Sources.Add(source);
                AfterSourceCreated?.Invoke();
                return source;
            };
        }

        private void ConfigureExports(NamedObject target, PlcExternalSourceSystemGroup sources)
        {
            sources.GenerateSourceAction = (_, file, _) =>
            {
                File.WriteAllText(file.FullName, sourceText);
                OnExport(file.DirectoryName!);
            };
            if (target is PlcType type)
            {
                type.ExportAction = (file, _) =>
                {
                    File.WriteAllText(file.FullName, xml);
                    OnExport(file.DirectoryName!);
                };
                return;
            }
            var block = (PlcBlock)target;
            block.CompilerService = new SuccessCompiler();
            block.ExportAction = (file, _) =>
            {
                if (route == "simaticSd")
                    throw new EngineeringNotSupportedException("Companion-only export.");
                File.WriteAllText(file.FullName, xml);
                OnExport(file.DirectoryName!);
            };
            block.ExportAsDocumentsAction = (directory, name) =>
            {
                if (route == "xmlOnly")
                    return new()
                    {
                        State = DocumentResultState.Success,
                        ExportedDocuments = new List<FileInfo>(),
                    };
                var document = new FileInfo(Path.Combine(directory.FullName, name + ".s7dcl"));
                File.WriteAllText(document.FullName, sourceText);
                OnExport(directory.FullName);
                return new()
                {
                    State = DocumentResultState.Success,
                    ExportedDocuments = new List<FileInfo> { document },
                };
            };
        }

        private void OnExport(string stagingDirectory)
        {
            if (NativeMutationCalls > 0)
            {
                FinalExportReads++;
                FinalExportStagingDirectory = stagingDirectory;
                if (FinalExportFailure is not null)
                    throw FinalExportFailure;
            }
            var action = AfterExport;
            AfterExport = null;
            action?.Invoke();
        }

        public void RemoveTarget()
        {
            blockGroup.Blocks.Items.Clear();
            typeGroup.Types.Items.Clear();
        }

        public void ReplaceTarget()
        {
            RemoveTarget();
            var replacement = CreateTarget();
            ConfigureExports(replacement, Plc.ExternalSourceGroup);
            if (IsType)
                typeGroup.Types.Items.Add((PlcType)replacement);
            else
                blockGroup.Blocks.Items.Add((PlcBlock)replacement);
        }

        public void ReplaceOwner()
        {
            var replacement = new PlcSoftware
            {
                Name = "PLC",
                CompilerService = new SuccessCompiler(),
            };
            PlcBlockGroup blocks = nested
                ? replacement.BlockGroup.Groups.Create("Nested")
                : replacement.BlockGroup;
            var types = (PlcTypeGroup)replacement.TypeGroup;
            if (nested)
            {
                types = new PlcTypeUserGroup { Name = "Nested" };
                replacement.TypeGroup.Groups.Items.Add(types);
            }
            RegisterGroups(blocks, types, replacement.ExternalSourceGroup);
            ConfigureExports(Target, replacement.ExternalSourceGroup);
            if (IsType)
                types.Types.Items.Add((PlcType)Target);
            else
                blocks.Blocks.Items.Add((PlcBlock)Target);
            ownerItem.Container!.Software = replacement;
        }

        public void ReplaceBlockGroup()
        {
            if (!nested || IsType)
                throw new InvalidOperationException(
                    "A block group replacement requires a nested block fixture."
                );
            Plc.BlockGroup.Groups.Items.Remove(blockGroup);
            var replacement = Plc.BlockGroup.Groups.Create("Nested");
            RegisterGroups(replacement, typeGroup, Plc.ExternalSourceGroup);
            replacement.Blocks.Items.Add((PlcBlock)Target);
        }

        public void AssertXmlRouteShape()
        {
            var bundle = BlockImportBundleParser.Parse("Object.xml", content);
            Assert.Equal(
                route == "simaticSd" ? BlockImportRoute.SimaticSd : BlockImportRoute.SimaticMl,
                BlockImportRouting.SelectRoute(bundle)
            );
            Assert.Equal(route == "xml" ? 2 : 1, bundle.Documents.Count);
        }

        public void SubmitSourceDeclaring(string name) =>
            content = content.Replace("\"Object\"", $"\"{name}\"", StringComparison.Ordinal);

        public void RequestMarker()
        {
            content =
                route == "source" ? content + "\n// ProbeAdded"
                : route == "simaticSd"
                    ? content.Replace(
                        sourceText,
                        sourceText + "\n// ProbeAdded",
                        StringComparison.Ordinal
                    )
                : content.Replace(
                    xml,
                    xml.Replace(
                        "</Document>",
                        "<!-- ProbeAdded --></Document>",
                        StringComparison.Ordinal
                    ),
                    StringComparison.Ordinal
                );
        }

        public void CommitRequestedMarker()
        {
            xml = xml.Replace(
                "</Document>",
                "<!-- ProbeAdded --></Document>",
                StringComparison.Ordinal
            );
            sourceText += "\n// ProbeAdded";
        }

        public void Link(LibraryTypeVersionState state) =>
            Target.LibraryTypeInstanceInfo = new LibraryTypeInstanceInfo
            {
                LibraryTypeVersion = new LibraryTypeVersion { State = state },
            };

        public string FreshExport() =>
            IsType
                ? PlcTypeExporter.Export(Project, path, route == "source" ? "source" : "xml")
                : BlockExporter.Export(Project, path, route == "source" ? "source" : "xml");

        public void Import() => ImportAtPath(path);

        public WorkerResponse ImportThroughWorkerExecution(
            Func<long>? portalDisposalRevision = null
        )
        {
            try
            {
                return WorkerExecution.Execute(
                    () =>
                    {
                        Import();
                        return new WorkerResponse { Success = true };
                    },
                    portalDisposalRevision ?? (() => 0L),
                    mutates: true
                );
            }
            catch (WorkerOperationException failure)
            {
                return BlockUpdateOutcomeDecorator.Decorate(
                    failure,
                    route == "source" ? "source" : "xml",
                    importerEntered: true
                );
            }
        }

        public void ReplaceExportedText(string exportedText)
        {
            xml = exportedText;
            sourceText = exportedText;
        }

        public void ImportWithExpectedHash(string suppliedHash) => ImportAtPath(path, suppliedHash);

        public void ImportAtPath(string targetPath) => ImportAtPath(targetPath, expectedHash);

        private void ImportAtPath(string targetPath, string suppliedHash)
        {
            if (IsType)
                TypeResult = PlcTypeImporter.Import(
                    Project,
                    new PlcTypeImportRequest(
                        targetPath,
                        content,
                        route == "source" ? "source" : "xml",
                        suppliedHash,
                        PlcTypeImportMode.Update
                    )
                );
            else
                BlockImporter.Import(
                    Project,
                    targetPath,
                    content,
                    route == "source" ? "source" : "xml",
                    suppliedHash,
                    DeferBlockCompilation
                );
        }

        public WorkerOperationException AssertPreMutationFailure(Exception? error, string category)
        {
            var failure = Assert.IsType<WorkerOperationException>(error);
            Assert.Equal(category, failure.FailureCategory);
            Assert.Equal("not_started", failure.BlockImportOutcome!.ImportStage);
            Assert.False(failure.BlockImportOutcome.TargetMutationCommitted);
            return failure;
        }

        public WorkerOperationException AssertNativeFailure(
            Exception? error,
            Exception nativeFailure
        )
        {
            var failure = Assert.IsType<WorkerOperationException>(error);
            Assert.Equal(
                nativeFailure is EngineeringTargetInvocationException
                    ? WorkerFailureCategories.EngineeringRejected
                    : WorkerFailureCategories.WorkerOperationFailed,
                failure.FailureCategory
            );
            if (nativeFailure is EngineeringException)
                Assert.Equal(nativeFailure.GetType().Name, failure.EngineeringError!.Type);
            else
                Assert.Null(failure.EngineeringError);
            Assert.Equal("unknown", failure.BlockImportOutcome!.ImportStage);
            Assert.Null(failure.BlockImportOutcome.TargetMutationCommitted);
            return failure;
        }

        public void AssertSourcesRemoved()
        {
            Assert.All(Sources, source => Assert.Equal(1, source.DeleteCalls));
            Assert.All(sourceGroups, group => Assert.Empty(group.ExternalSources.Items));
            AssertSourceStagingCleaned();
        }

        public void AssertSourceStagingCleaned()
        {
            Assert.All(
                sourceGroups.SelectMany(group => group.ExternalSources.CreateFromFileCalls),
                call => Assert.False(Directory.Exists(Path.GetDirectoryName(call.Path)))
            );
        }
    }
}
