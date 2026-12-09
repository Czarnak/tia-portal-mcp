using TiaMcpServer.Tests.TestSupport;
using Xunit;

namespace TiaMcpServer.Tests.Block;

/// <summary>Static wiring evidence only; live Siemens behavior remains unverified.</summary>
public class BlockImporterRouteSourceTests
{
    [Fact]
    public void AllThreeTargetCallsAreBracketedInOrderAndUseOneOutcomeRunner()
    {
        var source = SourcePins.Read(
            "TiaMcpServer.OpennessWorker",
            "Openness",
            "Block",
            "BlockImporter.cs"
        );

        AssertBracketed(
            source,
            "target.Group.Blocks.Import(new FileInfo(xmlPath), ImportOptions.Override);",
            "boundary.RecordReturnedResult(BlockImportReturnedState.Success);"
        );
        AssertBracketed(
            source,
            "target.Group.Blocks.ImportFromDocuments(",
            "boundary.RecordReturnedResult(result.State == DocumentResultState.Success"
        );
        AssertBracketed(
            source,
            "scope.Source.GenerateBlocksFromSource(target.UserGroup, GenerateBlockOption.None);",
            "boundary.RecordReturnedResult(BlockImportReturnedState.Success);"
        );
        AssertBracketed(
            source,
            "scope.Source.GenerateBlocksFromSource(GenerateBlockOption.None);",
            "boundary.RecordReturnedResult(BlockImportReturnedState.Success);"
        );

        SourcePins.Contains("BlockImportCoordinator.Execute(", source);
        SourcePins.Contains("BlockImportCoordinator.ExecuteSource(", source);
        var coordinator = SourcePins.Read(
            "TiaMcpServer.OpennessWorker",
            "Openness",
            "Block",
            "BlockImportCoordinator.cs"
        );
        Assert.Equal(1, Count(coordinator, "private static BlockImportResult RunOutcome"));
        Assert.Equal(3, Count(source, "boundary.BeforeSiemensCall();"));
        Assert.Equal(3, Count(source, "boundary.AfterSiemensCallReturned();"));
    }

    [Fact]
    public void ExternalSourceLifecycleCallbacksBracketCreationAndRecordDeletion()
    {
        var source = SourcePins.Read(
            "TiaMcpServer.OpennessWorker",
            "Openness",
            "Plc",
            "ExternalSourceScope.cs"
        );

        AssertBefore(
            source,
            "observer?.BeforeCreateFromFile();",
            "ExternalSources.CreateFromFile("
        );
        AssertBefore(
            source,
            "ExternalSources.CreateFromFile(",
            "observer?.AfterCreateFromFileReturned();"
        );
        SourcePins.Contains("observer?.AfterDeleteAttempt(ProjectNodeRemoved);", source);
        SourcePins.Contains("BlockSourceArtifactTracker? observer = null", source);
    }

    [Fact]
    public void CompileObservedPreservesBlockNamedAndAllPlcSelectionWithoutProseParsing()
    {
        var source = SourcePins.Read(
            "TiaMcpServer.OpennessWorker",
            "Openness",
            "Block",
            "CompileChecker.cs"
        );

        SourcePins.Contains("CompileObserved(", source);
        SourcePins.Contains("ProjectBase project,", source);
        SourcePins.Contains("string? plcName,", source);
        SourcePins.Contains("string? blockPath)", source);
        SourcePins.Contains("!string.IsNullOrWhiteSpace(blockPath)", source);
        SourcePins.DoesNotContain("DiagnosticNotes.Any", source);
        SourcePins.DoesNotContain("Contains(\"Compilation failed\"", source);
    }

    [Fact]
    public void XmlAndSourceRoutesUseTheCommonFreshFinalReader()
    {
        var source = SourcePins.Read(
            "TiaMcpServer.OpennessWorker",
            "Openness",
            "Block",
            "BlockImporter.cs"
        );

        Assert.Equal(2, Count(source, "compileAllowed => ObservePostconditions("));
        Assert.Equal(1, Count(source, "return ObserveFinalState("));
        Assert.Equal(
            1,
            Count(source, "private static BlockPostconditionEvidence ObserveFinalState(")
        );
        SourcePins.Contains("BlockTargetResolver.ResolveForImport(project, address)", source);
        SourcePins.Contains("BlockExporter.VerifyPrimaryDocument(", source);
        SourcePins.Contains(
            "BlockExporter.Export(project, blockPath, SourceFormatNames.Source)",
            source
        );
    }

    [Fact]
    public void DeferredFlagWithXml_IsValidationErrorBeforeReads()
    {
        var source = SourcePins.Read(
            "TiaMcpServer.OpennessWorker",
            "Openness",
            "Block",
            "BlockImporter.cs"
        );

        const string guard =
            "if (deferCompilation && !string.Equals(format, SourceFormatNames.Source, StringComparison.Ordinal))";
        AssertBefore(source, guard, "return ImportSource(");
        AssertBefore(source, guard, "BlockImportCoordinator.ExecuteWithPreTargetOutcome(");
        var guardStart = SourcePins.IndexOf(source, guard);
        var guardEnd = SourcePins.IndexOf(source, "return ImportSource(", guardStart);
        SourcePins.Contains(
            "WorkerFailureCategories.ValidationError",
            source[guardStart..guardEnd]
        );
    }

    [Fact]
    public void DeferredSourceRoute_SkipsCompileAndKeepsFreshFinalReader()
    {
        var source = SourcePins.Read(
            "TiaMcpServer.OpennessWorker",
            "Openness",
            "Block",
            "BlockImporter.cs"
        );

        SourcePins.Contains("bool deferCompilation = false", source);
        SourcePins.Contains("expectedContentHash, deferCompilation)", source);
        SourcePins.Contains("deferCompilation: false,", source);
        var observationStart = SourcePins.IndexOf(source, "var compile = compileAllowed");
        var observationEnd = SourcePins.IndexOf(
            source,
            "return ObserveFinalState(",
            observationStart
        );
        var observation = source[observationStart..observationEnd];
        AssertBefore(observation, "? deferCompilation", "? BlockCompileObservation.Deferred()");
        AssertBefore(
            observation,
            "? BlockCompileObservation.Deferred()",
            ": BlockCompileObservation.Observe(CompileChecker.CompileObserved("
        );
        SourcePins.Contains(": BlockCompileObservation.Unavailable(report: null)", observation);

        var dispatch = SourcePins.Read("TiaMcpServer.OpennessWorker", "Program.PlcDispatch.cs");
        SourcePins.Contains(
            "request.ExpectedContentHash, request.DeferBlockCompilation)",
            dispatch
        );
    }

    [Fact]
    public void XmlAndSourcePreflightDecorationEndsBeforeCoordinatorEntry()
    {
        var source = SourcePins.Read(
            "TiaMcpServer.OpennessWorker",
            "Openness",
            "Block",
            "BlockImporter.cs"
        );

        Assert.Equal(2, Count(source, "BlockImportCoordinator.ExecuteWithPreTargetOutcome("));

        var xmlWrapper = SourcePins.IndexOf(
            source,
            "BlockImportCoordinator.ExecuteWithPreTargetOutcome("
        );
        var xmlPreflight = SourcePins.IndexOf(
            source,
            "BlockWritePreflight.PrepareUpdate(",
            xmlWrapper
        );
        var xmlWrapperEnd = SourcePins.IndexOf(source, "sourceApplicable: false);", xmlPreflight);
        var xmlCoordinator = SourcePins.IndexOf(
            source,
            "return BlockImportCoordinator.Execute(",
            xmlWrapperEnd
        );
        Assert.True(xmlWrapper >= 0 && xmlWrapper < xmlPreflight);
        Assert.True(xmlPreflight < xmlWrapperEnd && xmlWrapperEnd < xmlCoordinator);

        var sourceWrapper = SourcePins.IndexOf(
            source,
            "BlockImportCoordinator.ExecuteWithPreTargetOutcome(",
            xmlWrapper + 1
        );
        var sourcePreflight = SourcePins.IndexOf(
            source,
            "PlcTypeSourcePreflight.TryReadDeclaredName(",
            sourceWrapper
        );
        var sourceWrapperEnd = SourcePins.IndexOf(
            source,
            "sourceApplicable: true);",
            sourcePreflight
        );
        var sourceCoordinator = SourcePins.IndexOf(
            source,
            "return BlockImportCoordinator.ExecuteSource(",
            sourceWrapperEnd
        );
        Assert.True(sourceWrapper > xmlCoordinator && sourceWrapper < sourcePreflight);
        Assert.True(sourcePreflight < sourceWrapperEnd && sourceWrapperEnd < sourceCoordinator);
    }

    [Fact]
    public void OutcomeProjectionBudgetIncludesNullsLikeTheHostValidator()
    {
        var source = SourcePins.Read(
            "TiaMcpServer.OpennessWorker",
            "Openness",
            "Block",
            "BlockImportOutcomeProjection.cs"
        );

        SourcePins.Contains("PropertyNamingPolicy = JsonNamingPolicy.CamelCase", source);
        SourcePins.DoesNotContain("DefaultIgnoreCondition", source);
        SourcePins.DoesNotContain("JsonIgnoreCondition.WhenWritingNull", source);
    }

    private static void AssertBracketed(string source, string call, string resultMarker)
    {
        Assert.Equal(1, Count(source, call));
        var callIndex = SourcePins.IndexOf(source, call);
        Assert.True(callIndex >= 0, $"Expected target call '{call}'.");

        var beforeIndex = SourcePins
            .Compact(source)
            .LastIndexOf(
                SourcePins.Compact("boundary.BeforeSiemensCall();"),
                callIndex,
                StringComparison.Ordinal
            );
        var returnedIndex = SourcePins.IndexOf(
            source,
            "boundary.AfterSiemensCallReturned();",
            callIndex
        );
        var resultIndex = SourcePins.IndexOf(source, resultMarker, returnedIndex);
        Assert.True(beforeIndex >= 0 && beforeIndex < callIndex);
        Assert.True(returnedIndex > callIndex);
        Assert.True(resultIndex > returnedIndex);
    }

    private static void AssertBefore(string source, string first, string second)
    {
        var firstIndex = SourcePins.IndexOf(source, first);
        var secondIndex = SourcePins.IndexOf(source, second);
        Assert.True(firstIndex >= 0, $"Expected '{first}'.");
        Assert.True(secondIndex >= 0, $"Expected '{second}'.");
        Assert.True(firstIndex < secondIndex, $"Expected '{first}' before '{second}'.");
    }

    private static int Count(string source, string value)
    {
        var count = 0;
        var index = 0;
        while ((index = SourcePins.IndexOf(source, value, index)) >= 0)
        {
            count++;
            index += value.Length;
        }
        return count;
    }
}
