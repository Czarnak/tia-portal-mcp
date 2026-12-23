namespace TiaMcpServer.Contracts.Project;

/// <summary>
/// The only list of supported TIA Portal V21 and V21.1 file extensions, shared by host, worker and
/// payload contracts. A file's version is never compared with the running Portal: Portal decides
/// whether it opens the file.
/// </summary>
public static class TiaFileExtensions
{
    // Every array is { V21, V21.1 }.
    private static readonly string[] Project = { ".ap21", ".ap21_1" };

    // .amc21_1 is inferred from the naming pattern; Siemens documents the other V21.1 extensions.
    private static readonly string[] MultiuserProject = { ".amc21", ".amc21_1" };
    private static readonly string[] LocalSession = { ".als21", ".als21_1" };
    private static readonly string[] GlobalLibrary = { ".al21", ".al21_1" };
    private static readonly string[] ProjectArchive = { ".zap21", ".zap21_1" };
    private static readonly string[] LibraryArchive = { ".zal21", ".zal21_1" };

    public static bool IsProject(string? path) => HasAny(path, Project);

    /// <summary>The engineering file of a multiuser project inside a local session.</summary>
    public static bool IsMultiuserProject(string? path) => HasAny(path, MultiuserProject);

    public static bool IsLocalSession(string? path) => HasAny(path, LocalSession);

    public static bool IsGlobalLibrary(string? path) => HasAny(path, GlobalLibrary);

    public static bool IsLibraryArchive(string? path) => HasAny(path, LibraryArchive);

    /// <summary>The archive name with the suffix that matches the archived project's version.</summary>
    public static string EnsureProjectArchiveExtension(string archiveName, string? projectPath) =>
        EnsureArchiveExtension(
            archiveName,
            ProjectArchive,
            Has(projectPath, Project[1]) || Has(projectPath, MultiuserProject[1])
        );

    /// <summary>The archive name with the suffix that matches the archived library's version.</summary>
    public static string EnsureLibraryArchiveExtension(string archiveName, string? libraryPath) =>
        EnsureArchiveExtension(archiveName, LibraryArchive, Has(libraryPath, GlobalLibrary[1]));

    private static string EnsureArchiveExtension(string name, string[] extensions, bool isV21_1)
    {
        var expected = extensions[isV21_1 ? 1 : 0];
        if (Has(name, expected))
            return name;
        var other = extensions[isV21_1 ? 0 : 1];
        return (Has(name, other) ? name.Substring(0, name.Length - other.Length) : name) + expected;
    }

    private static bool HasAny(string? path, string[] extensions) =>
        Has(path, extensions[0]) || Has(path, extensions[1]);

    // Same result as comparing WindowsPath.GetExtension, which on .NET Framework also throws for
    // invalid path characters.
    private static bool Has(string? path, string extension) =>
        path is not null && path.EndsWith(extension, StringComparison.OrdinalIgnoreCase);
}
