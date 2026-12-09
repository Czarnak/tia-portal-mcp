using Siemens.Engineering.VersionControl;
using TiaMcpServer.Contracts.Paths;
using TiaMcpServer.Contracts.Vci;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OpennessWorker.Worker;

namespace TiaMcpServer.OpennessWorker.Openness.Vci;

internal static class VciWorkspaceRoot
{
    public static (string Root, string? Conflict) InspectCreate(
        VersionControlInterface service,
        VciWriteRequestInfo write
    )
    {
        if (
            string.IsNullOrWhiteSpace(write.WorkspaceName)
            || string.IsNullOrWhiteSpace(write.RootPath)
        )
            throw new WorkerOperationException(
                WorkerFailureCategories.ValidationError,
                "workspaceName and rootPath are required."
            );

        string root;
        try
        {
            if (VciPathPolicy.HasInvalidRootCharacters(write.RootPath!))
                throw new ArgumentException();
            root = WindowsPath.TrimEndingSeparators(WindowsPath.GetFullPath(write.RootPath!));
        }
        catch (Exception ex)
            when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new WorkerOperationException(
                WorkerFailureCategories.ValidationError,
                "workspace_root_invalid"
            );
        }

        foreach (var candidate in service.WorkspaceGroup.Workspaces)
        {
            var candidateRoot = candidate.RootPath;
            if (
                candidateRoot is not null
                && string.Equals(
                    WindowsPath.TrimEndingSeparators(
                        WindowsPath.GetFullPath(WindowsPath.RequiredFullNameOf(candidateRoot))
                    ),
                    root,
                    StringComparison.OrdinalIgnoreCase
                )
            )
                return (root, "An existing workspace uses this root: " + candidate.Name);
        }

        return (root, null);
    }
}
