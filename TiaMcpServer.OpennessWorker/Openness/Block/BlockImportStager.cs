using System.Text;
using TiaMcpServer.Contracts.Block;
using TiaMcpServer.Contracts.Paths;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OpennessWorker.Worker;

namespace TiaMcpServer.OpennessWorker.Openness.Block;

internal static class BlockImportStager
{
    public static IReadOnlyList<string> StageDocuments(
        string stagingRoot,
        ParsedBlockImportBundle bundle
    )
    {
        if (bundle is null)
            throw new ArgumentNullException(nameof(bundle));

        var canonicalRoot = CanonicalizeRoot(stagingRoot);
        if (Directory.EnumerateFileSystemEntries(canonicalRoot).Any())
        {
            throw ValidationFailure(
                "Block import staging root must not contain undeclared entries."
            );
        }

        var stagedPaths = new List<string>(bundle.Documents.Count);

        foreach (var document in bundle.Documents)
        {
            var stagedPath = WindowsPath.GetFullPath(
                WindowsPath.Combine(canonicalRoot, document.SafeFileName)
            );
            if (!IsDirectChildOfRoot(canonicalRoot, stagedPath))
            {
                throw ValidationFailure(
                    "Block import document path must remain directly under the staging root."
                );
            }

            if (File.Exists(stagedPath))
            {
                throw ValidationFailure("Block import staging destination already exists.");
            }

            File.WriteAllText(stagedPath, document.Content, Encoding.UTF8);
            if (!File.Exists(stagedPath))
            {
                throw new IOException("Block import staging did not create the expected document.");
            }

            stagedPaths.Add(stagedPath);
        }

        return stagedPaths.AsReadOnly();
    }

    private static WorkerOperationException ValidationFailure(string message)
    {
        return new WorkerOperationException(WorkerFailureCategories.ValidationError, message);
    }

    private static string CanonicalizeRoot(string stagingRoot)
    {
        if (string.IsNullOrWhiteSpace(stagingRoot))
        {
            throw new ArgumentException(
                "Block import staging root is required.",
                nameof(stagingRoot)
            );
        }

        var canonicalRoot = WindowsPath.GetFullPath(stagingRoot);
        var root = WindowsPath.GetPathRoot(canonicalRoot);
        if (!string.Equals(canonicalRoot, root, StringComparison.OrdinalIgnoreCase))
        {
            canonicalRoot = WindowsPath.TrimEndingSeparators(canonicalRoot);
        }

        return canonicalRoot;
    }

    private static bool IsDirectChildOfRoot(string canonicalRoot, string candidatePath)
    {
        return string.Equals(
            WindowsPath.GetDirectoryName(candidatePath),
            canonicalRoot,
            StringComparison.OrdinalIgnoreCase
        );
    }
}
