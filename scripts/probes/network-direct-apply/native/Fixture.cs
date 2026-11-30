using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Siemens.Engineering;

internal static class Fixture
{
    private const string ApiPath = @"C:\Program Files\Siemens\Automation\Portal V21\PublicAPI\V21\net48";

    public static void InstallResolver()
    {
        AppDomain.CurrentDomain.AssemblyResolve += (_, args) =>
        {
            var name = new AssemblyName(args.Name);
            if (name.Name?.StartsWith("Siemens.Engineering.", StringComparison.Ordinal) != true)
                return null;
            var path = Path.Combine(ApiPath, name.Name + ".dll");
            if (!File.Exists(path))
                return null;
            var assembly = Assembly.LoadFrom(path);
            if (!string.Equals(assembly.FullName, name.FullName, StringComparison.Ordinal))
                throw new FileLoadException("Installed Openness assembly identity does not match the probe reference.", path);
            return assembly;
        };
    }

    public static string Hash(string path)
    {
        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var sha = SHA256.Create();
        return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
    }

    public static void RecordRestore(TiaPortal portal, Project project, string projectPath, string expectedHash,
        Action<Project>? verifyRestored = null)
    {
        var current = portal.Projects.Cast<Project>().Single(candidate => SamePath(candidate.Path.FullName, projectPath));
        if (!object.Equals(current, project) || !string.Equals(Hash(projectPath), expectedHash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Fixture identity or saved hash changed before discard.");

        // For an unchanged case, verify the current state without cycling the project.
        var discarded = current.IsModified;
        if (discarded)
        {
            current.Close();
            current = portal.Projects.Open(new FileInfo(projectPath));
        }
        if (!SamePath(current.Path.FullName, projectPath) || current.IsModified
            || !string.Equals(Hash(projectPath), expectedHash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Restored fixture identity, status or saved hash differs.");
        verifyRestored?.Invoke(current);
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            record = "restore", discarded, modified = current.IsModified, savedHashMatches = true,
            projectPathMatches = true, checkedSelectedState = verifyRestored != null
        }));
    }

    private static bool SamePath(string actual, string expected) => string.Equals(
        Path.GetFullPath(actual), Path.GetFullPath(expected), StringComparison.OrdinalIgnoreCase);
}
