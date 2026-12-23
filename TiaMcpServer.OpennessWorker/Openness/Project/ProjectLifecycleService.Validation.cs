using Siemens.Engineering;
using TiaMcpServer.Contracts.Paths;
using TiaMcpServer.Contracts.Project;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OpennessWorker.Worker;

namespace TiaMcpServer.OpennessWorker.Openness.Project;

public static partial class ProjectLifecycleService
{
    internal static void RequireAbsoluteFile(string path, string fieldName)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new WorkerOperationException(
                WorkerFailureCategories.ValidationError,
                $"{fieldName} is required."
            );
        }

        if (!WindowsPath.IsPathRooted(path))
        {
            throw new WorkerOperationException(
                WorkerFailureCategories.ValidationError,
                $"{fieldName} must be an absolute path."
            );
        }

        if (!File.Exists(path))
        {
            throw new WorkerOperationException(
                WorkerFailureCategories.ValidationError,
                "TIA Portal project file was not found."
            );
        }
    }

    internal static void RequireAbsoluteDirectory(string path, string fieldName, bool mustExist)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new WorkerOperationException(
                WorkerFailureCategories.ValidationError,
                $"{fieldName} is required."
            );
        }

        if (!WindowsPath.IsPathRooted(path))
        {
            throw new WorkerOperationException(
                WorkerFailureCategories.ValidationError,
                $"{fieldName} must be an absolute path."
            );
        }

        if (mustExist && !Directory.Exists(path))
        {
            throw new WorkerOperationException(
                WorkerFailureCategories.ValidationError,
                $"{fieldName} '{path}' was not found."
            );
        }
    }

    internal static void RequireName(string? value, string fieldName)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new WorkerOperationException(
                WorkerFailureCategories.ValidationError,
                $"{fieldName} is required."
            );
        }
    }

    internal static void RequireDirectoryExists(string path, string fieldName)
    {
        if (!Directory.Exists(path))
        {
            throw new WorkerOperationException(
                WorkerFailureCategories.ValidationError,
                $"{fieldName} '{path}' was not found."
            );
        }
    }

    // A three-character "*.ap??" matches .ap21_1 on .NET Framework only through 8.3 short names.
    internal static List<string> FindProjectFiles(string directory) =>
        Directory.Exists(directory)
            ? Directory
                .GetFiles(directory, "*.ap*", SearchOption.AllDirectories)
                .Where(TiaFileExtensions.IsProject)
                .ToList()
            : new List<string>();

    internal static ProjectArchivationMode ParseArchiveMode(string archiveMode)
    {
        if (!Enum.TryParse<ProjectArchivationMode>(archiveMode, ignoreCase: true, out var mode))
        {
            throw new WorkerOperationException(
                WorkerFailureCategories.ValidationError,
                $"Invalid archive mode '{archiveMode}'."
            );
        }

        return mode;
    }
}
