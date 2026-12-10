using TiaMcpServer.Tests.TestSupport;
using Xunit;

namespace TiaMcpServer.Tests.Worker;

public sealed class UpdateBlockLogicWorkerSourceContractTests
{
    private static string ReadWorkerProgram(string fileName = "Program.cs") =>
        File.ReadAllText(RepositoryFiles.Path("TiaMcpServer.OpennessWorker", fileName));

    // Content updates whose dispatch method is pinned: the method, the next method (the slice
    // end), its required-path text, its format default and the importer it calls.
    public static TheoryData<string, string, string, string, string> ContentUpdates =>
        new()
        {
            {
                "UpdateBlockLogic",
                "GetTypeContent",
                "BlockPath is required",
                "NormalizeFormat(request.Format, SourceFormatNames.Xml)",
                "BlockImporter.Import"
            },
            {
                "UpdateTypeContent",
                "NormalizeFormat(string? format",
                "TypePath is required",
                "NormalizeFormat(request.Format, SourceFormatNames.Source)",
                "PlcTypeImporter.Import"
            },
        };

    private static string DispatchMethod(string name, string next)
    {
        var source = ReadWorkerProgram("Program.PlcDispatch.cs");
        var start = source.IndexOf(
            "public static WorkerResponse " + name,
            StringComparison.Ordinal
        );
        var end = source.IndexOf(next, start, StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start);
        return source[start..end];
    }

    [Fact]
    public void AuthorizationDenial_IsDecoratedOnlyForContentUpdatesBeforeDispatch()
    {
        var source = ReadWorkerProgram();
        var authorization = source.IndexOf(
            "WorkerOperationAuthorization.Authorize",
            StringComparison.Ordinal
        );
        var decoration = source.IndexOf(
            "BlockUpdateOutcomeDecorator.Decorate",
            authorization,
            StringComparison.Ordinal
        );
        // The first arm of the method dispatch switch marks where dispatch begins.
        var dispatch = source.IndexOf(
            "\"list_tia_portal_processes\" => ListPortalProcesses",
            authorization,
            StringComparison.Ordinal
        );

        Assert.True(authorization >= 0);
        Assert.True(decoration > authorization && decoration < dispatch);
        var denial = source[authorization..dispatch];
        Assert.Contains("\"update_block_logic\" =>", denial, StringComparison.Ordinal);
        Assert.Contains("\"update_type_content\" =>", denial, StringComparison.Ordinal);
        Assert.Contains("_ => denial", denial, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(ContentUpdates))]
    public void ContentUpdate_WrapsValidationNormalizationAndWholeProjectCall(
        string name,
        string next,
        string requiredPath,
        string normalization,
        string importer
    )
    {
        var method = DispatchMethod(name, next);

        var tryIndex = method.IndexOf("try", StringComparison.Ordinal);
        Assert.True(tryIndex >= 0);
        Assert.True(method.IndexOf(requiredPath, StringComparison.Ordinal) > tryIndex);
        Assert.True(method.IndexOf(normalization, StringComparison.Ordinal) > tryIndex);
        Assert.True(method.IndexOf("WithEngineeringRoot", StringComparison.Ordinal) > tryIndex);
        Assert.Contains("catch (WorkerOperationException", method, StringComparison.Ordinal);
        Assert.Contains("catch (Exception", method, StringComparison.Ordinal);
        Assert.Contains("BlockUpdateOutcomeDecorator.Decorate", method, StringComparison.Ordinal);
        Assert.Contains("result.Outcome", method, StringComparison.Ordinal);
        Assert.Contains("result.Warnings", method, StringComparison.Ordinal);
        Assert.Contains(importer, method, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("UpdateBlockLogic", "GetTypeContent", "BlockImporter.Import")]
    [InlineData("UpdateTypeContent", "NormalizeFormat(string? format", "PlcTypeImporter.Import")]
    public void ImporterEntered_IsSetImmediatelyBeforeImporterCall(
        string name,
        string next,
        string importer
    )
    {
        var method = DispatchMethod(name, next);
        var entered = method.IndexOf("importerEntered = true;", StringComparison.Ordinal);
        var import = method.IndexOf(importer, StringComparison.Ordinal);

        Assert.True(entered >= 0 && import > entered);
        // Only the deconstruction target may sit between the flag and the call.
        Assert.DoesNotContain(';', method[(entered + "importerEntered = true;".Length)..import]);
    }

    [Fact]
    public void OuterWorkerExceptionCatch_CopiesTypedOutcomeToResponse()
    {
        var source = ReadWorkerProgram();
        var catchIndex = source.IndexOf(
            "catch (WorkerOperationException ex)",
            StringComparison.Ordinal
        );
        var nextCatch = source.IndexOf(
            "catch (Exception ex)",
            catchIndex,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "ex.BlockImportOutcome",
            source[catchIndex..nextCatch],
            StringComparison.Ordinal
        );
    }
}
