using Siemens.Engineering;
using TiaMcpServer.Contracts.Plc;

namespace TiaMcpServer.OpennessWorker.Openness.Plc;

public static class PlcTypeMutationService
{
    public static PlcTypeMutationResultInfo DeleteType(ProjectBase project, string typePath)
    {
        var address = PlcTypeAddress.Parse(typePath);
        var target = PlcTypeTargetResolver.ResolveForExport(
            project,
            address,
            includeCanonicalIdentity: true
        );
        // ResolveForExport throws target_not_found on a miss.
        var type = target.Type!;
        var typeName = type.Name;

        target.CaptureExecutionTarget(typeName);
        PlcWriteExecutionScope.MarkPossible();
        type.Delete();

        return new PlcTypeMutationResultInfo
        {
            Success = true,
            Operation = "delete_type",
            PlcName = target.PlcName!,
            TypePath = typePath,
            TypeName = typeName,
        };
    }
}
