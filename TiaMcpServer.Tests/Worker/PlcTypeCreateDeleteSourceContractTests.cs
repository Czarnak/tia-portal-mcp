using TiaMcpServer.Tests.TestSupport;
using Xunit;

namespace TiaMcpServer.Tests.Worker;

public sealed class PlcTypeCreateDeleteSourceContractTests
{
    private static string Importer() =>
        SourcePins.Read("TiaMcpServer.OpennessWorker", "Openness", "Plc", "PlcTypeImporter.cs");

    [Fact]
    public void CreateType_SourceChecksScopeBeforeAndAfterRegistration()
    {
        var importer = Importer();
        var preflight = SourcePins.Member(
            importer,
            "private static (PlcTypeAddress Address, ResolvedTypeTarget Target, string TargetName) Preflight("
        );
        SourcePins.Ordered(importer, "() => Preflight(", "BlockImportCoordinator.ExecuteDirect");
        SourcePins.Contains("FindInScope(target.ScopeTypeGroup, targetName)", preflight);
        var source = SourcePins.Member(importer, "private static ImportOutcome ImportSource(");
        SourcePins.Ordered(
            source,
            "RequireCreateGroup(",
            "ExternalSourceScope.Create(",
            "scope.RecheckAfterRegistration(",
            "RequireAbsentTarget(",
            "GenerateBlocksFromSource("
        );
        var recheck = SourcePins.Member(
            importer,
            "private static ResolvedTypeTarget RequireAbsentTarget("
        );
        SourcePins.Contains("FindInScope(current.ScopeTypeGroup, targetName)", recheck);
    }

    [Fact]
    public void CreateType_XmlDefersCollisionToPortal()
    {
        var importer = Importer();
        var xml = SourcePins.Member(importer, "private static ImportOutcome ImportXml(");
        SourcePins.Contains("ImportOptions.None", xml);
        SourcePins.Contains("ImportOptions.Override", xml);
        SourcePins.DoesNotContain("FindInScope(", xml);
        SourcePins.DoesNotContain("RequireAbsentTarget(", xml);
        var preflight = SourcePins.Member(
            importer,
            "private static (PlcTypeAddress Address, ResolvedTypeTarget Target, string TargetName) Preflight("
        );
        SourcePins.Ordered(preflight, "resolveExisting: !creating", "if (!isXml)", "FindInScope(");
    }

    [Fact]
    public void UpdateType_StillChecksHashAndCurrentIdentity()
    {
        var importer = Importer();
        var preflight = SourcePins.Member(
            importer,
            "private static (PlcTypeAddress Address, ResolvedTypeTarget Target, string TargetName) Preflight("
        );
        SourcePins.Ordered(preflight, "if (!creating)", "RequireContentHash(");
        var xml = SourcePins.Member(importer, "private static ImportOutcome ImportXml(");
        SourcePins.Ordered(xml, "RequireExistingTarget(", "BeforeSiemensCall(", "Types.Import(");
    }

    [Fact]
    public void CreateType_DispatchUsesSourceDefaultForAccessDenial()
    {
        var program = SourcePins.Read("TiaMcpServer.OpennessWorker", "Program.cs");
        var denial = SourcePins.Between(
            program,
            "var denial = WorkerOperationAuthorization.Authorize",
            "\"list_tia_portal_processes\" => ListPortalProcesses"
        );
        SourcePins.Ordered(
            denial,
            "\"create_type\"",
            "BlockUpdateOutcomeDecorator.Decorate(",
            "NormalizeFormatOrNull(request.Format, SourceFormatNames.Source)",
            "importerEntered: false"
        );
        SourcePins.Contains("\"create_type\" => PlcWorkerDispatch.CreateType(request)", program);
    }

    [Fact]
    public void PlcTypeDelete_ResolvesAndMarksPossibleBeforeNativeDelete()
    {
        var source = SourcePins.Read(
            "TiaMcpServer.OpennessWorker",
            "Openness",
            "Plc",
            "PlcTypeMutationService.cs"
        );
        SourcePins.Ordered(
            source,
            "PlcTypeAddress.Parse(typePath)",
            "PlcTypeTargetResolver.ResolveForExport(",
            "CaptureExecutionTarget(",
            "PlcWriteExecutionScope.MarkPossible()",
            "type.Delete()"
        );
    }

    [Fact]
    public void PlcTypeDelete_DispatchRequiresPathAndUsesEngineeringRoot()
    {
        var program = SourcePins.Read("TiaMcpServer.OpennessWorker", "Program.cs");
        SourcePins.Contains("\"delete_type\" => PlcWorkerDispatch.DeleteType(request)", program);
        var dispatch = SourcePins.Member(
            SourcePins.Read("TiaMcpServer.OpennessWorker", "Program.PlcDispatch.cs"),
            "public static WorkerResponse DeleteType(WorkerRequest request)"
        );
        SourcePins.Ordered(
            dispatch,
            "string.IsNullOrWhiteSpace(request.TypePath)",
            "WorkerFailureCategories.ValidationError",
            "WithEngineeringRoot(",
            "PlcTypeMutationService.DeleteType(project, request.TypePath!)"
        );
    }
}
