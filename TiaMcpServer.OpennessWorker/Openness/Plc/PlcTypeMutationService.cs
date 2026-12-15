using Siemens.Engineering;
using Siemens.Engineering.SW.Types;
using TiaMcpServer.Contracts.Plc;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OpennessWorker.Worker;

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

    public static PlcTypeMutationResultInfo CreateTypeGroup(ProjectBase project, string typePath)
    {
        var address = PlcTypeAddress.Parse(typePath);
        var parent = PlcTypeTargetResolver.ResolveGroupParent(project, address);

        PlcWriteExecutionScope.MarkPossible();
        var created = parent.Group.Groups.Create(address.TypeName);
        parent.CaptureExecutionTarget(created.Name);

        return new PlcTypeMutationResultInfo
        {
            Success = true,
            Operation = "create_type_group",
            PlcName = parent.PlcName,
            TypePath = typePath,
            TypeName = created.Name,
        };
    }

    public static PlcTypeMutationResultInfo DeleteTypeGroup(ProjectBase project, string typePath)
    {
        var address = PlcTypeAddress.Parse(typePath);
        var parent = PlcTypeTargetResolver.ResolveGroupParent(project, address);

        PlcTypeUserGroup? group = null;
        foreach (PlcTypeUserGroup child in parent.Group.Groups)
        {
            if (string.Equals(child.Name, address.TypeName, StringComparison.OrdinalIgnoreCase))
            {
                group = child;
                break;
            }
        }

        if (group is null)
        {
            throw new WorkerOperationException(
                WorkerFailureCategories.TargetNotFound,
                $"Type group '{address.TypeName}' was not found at '{address.ToDisplayPath()}'."
            );
        }

        var groupName = group.Name;
        parent.CaptureExecutionTarget(groupName);
        PlcWriteExecutionScope.MarkPossible();
        group.Delete();

        return new PlcTypeMutationResultInfo
        {
            Success = true,
            Operation = "delete_type_group",
            PlcName = parent.PlcName,
            TypePath = typePath,
            TypeName = groupName,
        };
    }
}
