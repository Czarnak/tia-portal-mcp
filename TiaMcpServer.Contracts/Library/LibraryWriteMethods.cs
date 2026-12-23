using TiaMcpServer.Contracts.Project;
using TiaMcpServer.Contracts.Shared;

namespace TiaMcpServer.Contracts.Library;

/// <summary>Reachable worker methods and closed selectors for library_write.</summary>
public static class LibraryWriteMethods
{
    public const string GlobalPlan = "library_global_plan";
    public const string ProjectPlan = "library_project_plan";

    public static string[] LifecycleOperations { get; } =
        {
            "create_global",
            "open_global",
            "retrieve_global",
            "save_global",
            "close_global",
            "archive_global",
        };

    public static string[] TypeOperations { get; } =
        {
            "create_type",
            "create_type_version",
            "release_type_version",
            "set_default_type_version",
            "synchronize_type",
            "instantiate_type_version",
            "delete_type",
            "delete_type_version",
        };

    public static string[] MetadataOperations { get; } = { "set_comments", "set_languages" };

    public static string[] Operations { get; } =
        LifecycleOperations
            .Concat(
                new[]
                {
                    "create_folder",
                    "delete_folder",
                    "create_master_copy",
                    "copy_master_copy",
                    "instantiate_master_copy",
                    "delete_master_copy",
                }
            )
            .Concat(TypeOperations)
            .Concat(MetadataOperations)
            .ToArray();

    public static string[] GlobalLibraryWrites { get; } =
        Operations
            .Where(operation => !AlwaysTouchesProject(operation))
            .Select(operation => "library_global_" + operation)
            .ToArray();

    public static string[] ProjectLibraryWrites { get; } =
        Operations
            .Skip(LifecycleOperations.Length)
            .Where(operation => !MetadataOperations.Contains(operation, StringComparer.Ordinal))
            .Select(operation => "library_project_" + operation)
            .ToArray();

    public static string[] All { get; } =
        GlobalLibraryWrites
            .Concat(ProjectLibraryWrites)
            .Concat(new[] { GlobalPlan, ProjectPlan })
            .ToArray();

    public static bool TouchesProject(LibraryWriteRequestInfo item) =>
        item.Scope == "project"
        || item.SourceScope == "project"
        || AlwaysTouchesProject(item.Operation);

    private static bool AlwaysTouchesProject(string operation) =>
        operation
            is "create_master_copy"
                or "instantiate_master_copy"
                or "create_type"
                or "create_type_version"
                or "release_type_version"
                or "instantiate_type_version";

    public static string ForItem(LibraryWriteRequestInfo item) =>
        "library_" + (TouchesProject(item) ? "project" : "global") + "_" + item.Operation;

    public static string PlanFor(LibraryWriteRequestInfo item) =>
        TouchesProject(item) ? ProjectPlan : GlobalPlan;

    public static string? OperationFor(string method) =>
        !All.Contains(method, StringComparer.Ordinal) ? null
        : method.StartsWith("library_project_", StringComparison.Ordinal) ? "library_project_write"
        : "library_write";

    public static string? Validate(LibraryWriteRequestInfo item)
    {
        var allowed = item.Operation switch
        {
            "create_global" => "directory name author",
            "open_global" => "filePath openMode",
            "retrieve_global" => "filePath directory openMode",
            "save_global" => "scope libraryPath libraryName",
            "close_global" => "scope libraryPath libraryName closeAction",
            "archive_global" => "scope libraryPath libraryName directory name",
            "set_comments" => "scope libraryPath libraryName comments",
            "set_languages" =>
                "scope libraryPath libraryName activateLanguages editingLanguage referenceLanguage",
            "create_folder" or "delete_folder" =>
                "scope libraryPath libraryName folderKind folderPath name",
            "create_master_copy" =>
                "scope libraryPath libraryName folderPath plcName plcKind plcFolderPath plcObjectName",
            "copy_master_copy" =>
                "scope libraryPath libraryName folderPath sourceScope sourceLibraryPath sourceLibraryName sourceFolderPath name",
            "instantiate_master_copy" =>
                "scope libraryPath libraryName folderPath name plcName plcKind plcFolderPath",
            "delete_master_copy" => "scope libraryPath libraryName folderPath name",
            "create_type" => "plcName plcKind plcObjectName plcFolderPath folderPath",
            "create_type_version" =>
                "plcName plcKind plcObjectName content expectedContentHash plcFolderPath replaceInWork",
            "release_type_version" =>
                "scope typeName typeGuid folderPath versionNumber author comment",
            "set_default_type_version" =>
                "scope libraryPath libraryName typeName typeGuid folderPath versionNumber versionGuid",
            "synchronize_type" =>
                "sourceScope sourceLibraryPath sourceLibraryName scope libraryPath libraryName typeName typeGuid folderPath",
            "instantiate_type_version" =>
                "sourceScope sourceLibraryPath sourceLibraryName typeName typeGuid folderPath versionNumber versionGuid inWork plcName plcFolderPath",
            "delete_type" => "scope libraryPath libraryName typeName typeGuid folderPath",
            "delete_type_version" =>
                "scope libraryPath libraryName typeName typeGuid folderPath versionNumber versionGuid inWork",
            _ => null,
        };
        if (allowed is null)
            return "Unknown library write operation.";
        var members = allowed.Split(' ');
        foreach (
            var member in new (string Name, object? Value)[]
            {
                ("scope", item.Scope),
                ("libraryPath", item.LibraryPath),
                ("libraryName", item.LibraryName),
                ("folderKind", item.FolderKind),
                ("folderPath", item.FolderPath),
                ("name", item.Name),
                ("sourceScope", item.SourceScope),
                ("sourceLibraryPath", item.SourceLibraryPath),
                ("sourceLibraryName", item.SourceLibraryName),
                ("sourceFolderPath", item.SourceFolderPath),
                ("directory", item.Directory),
                ("filePath", item.FilePath),
                ("openMode", item.OpenMode),
                ("closeAction", item.CloseAction),
                ("plcName", item.PlcName),
                ("plcKind", item.PlcKind),
                ("plcFolderPath", item.PlcFolderPath),
                ("plcObjectName", item.PlcObjectName),
                ("typeName", item.TypeName),
                ("typeGuid", item.TypeGuid),
                ("versionNumber", item.VersionNumber),
                ("versionGuid", item.VersionGuid),
                ("inWork", item.InWork),
                ("author", item.Author),
                ("comment", item.Comment),
                ("content", item.Content),
                ("comments", item.Comments),
                ("activateLanguages", item.ActivateLanguages),
                ("editingLanguage", item.EditingLanguage),
                ("referenceLanguage", item.ReferenceLanguage),
                ("expectedContentHash", item.ExpectedContentHash),
                ("replaceInWork", item.ReplaceInWork),
            }
        )
            if (member.Value is not null && !members.Contains(member.Name, StringComparer.Ordinal))
                return $"{member.Name} is not valid for {item.Operation}.";

        if (members.Contains("scope"))
        {
            if (
                (
                    LifecycleOperations.Contains(item.Operation)
                    || MetadataOperations.Contains(item.Operation)
                )
                && item.Scope != "global"
            )
                return "scope must be global.";
            if (item.Operation == "release_type_version" && item.Scope != "project")
                return "scope must be project.";
            if (
                LibrarySelectorRules.Check(
                    item.Scope,
                    item.LibraryPath,
                    item.LibraryName,
                    item.FolderPath,
                    ""
                ) is
                { } error
            )
                return error;
        }
        if (
            members.Contains("sourceScope")
            && LibrarySelectorRules.Check(
                item.SourceScope,
                item.SourceLibraryPath,
                item.SourceLibraryName,
                item.SourceFolderPath,
                "source"
            )
                is { } sourceError
        )
            return sourceError;
        if (item.Operation == "set_comments")
        {
            if (item.Comments is null || item.Comments.Count == 0)
                return "comments must not be empty.";
            var cultures = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var comment in item.Comments)
            {
                if (
                    comment is null
                    || comment.Text is null
                    || CultureNameRules.CanonicalName(comment.Culture) is not { } culture
                )
                    return "comments requires valid non-invariant culture and non-null text.";
                if (!cultures.Add(culture))
                    return "comments contains duplicate culture.";
            }
        }
        if (item.Operation == "set_languages")
        {
            if (
                item.ActivateLanguages is null
                && item.EditingLanguage is null
                && item.ReferenceLanguage is null
            )
                return "set_languages requires activateLanguages, editingLanguage or referenceLanguage.";
            if (item.ActivateLanguages is not null)
            {
                if (item.ActivateLanguages.Count == 0)
                    return "activateLanguages must not be empty.";
                var cultures = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var value in item.ActivateLanguages)
                {
                    if (CultureNameRules.CanonicalName(value) is not { } culture)
                        return "activateLanguages requires valid non-invariant cultures.";
                    if (!cultures.Add(culture))
                        return "activateLanguages contains duplicate culture.";
                }
            }
            if (
                item.EditingLanguage is not null
                && CultureNameRules.CanonicalName(item.EditingLanguage) is null
            )
                return "editingLanguage must be a valid non-invariant culture.";
            if (
                item.ReferenceLanguage is not null
                && CultureNameRules.CanonicalName(item.ReferenceLanguage) is null
            )
                return "referenceLanguage must be a valid non-invariant culture.";
        }
        if (
            TypeOperations.Contains(item.Operation)
            && item.Operation is not ("create_type" or "create_type_version")
        )
        {
            if (
                LibrarySelectorRules.CheckType(item.TypeName, item.TypeGuid, item.FolderPath) is
                { } typeError
            )
                return typeError;
            // set_default_type_version names the exact version to make default; the others fall back to the default version.
            if (
                LibrarySelectorRules.CheckVersion(
                    item.VersionNumber,
                    item.VersionGuid,
                    item.InWork,
                    item.Operation == "set_default_type_version"
                ) is
                { } versionError
            )
                return versionError;
        }
        if (
            item.Operation == "create_type"
            && (
                item.FolderPath is { Count: > 32 }
                || item.FolderPath?.Any(string.IsNullOrWhiteSpace) == true
            )
        )
            return "folderPath must contain at most 32 nonblank exact name segments.";
        if (item.Operation == "create_type_version")
        {
            if (string.IsNullOrWhiteSpace(item.Content))
                return "content must be nonblank SimaticML XML.";
            if (
                !ContentHashRules.TryParse(item.ExpectedContentHash, out var format, out _)
                || format != "xml"
            )
                return "expectedContentHash must be an xml:sha256 content hash from plc_read.";
        }
        if (members.Contains("name") && string.IsNullOrWhiteSpace(item.Name))
            return "name must be nonblank.";
        if (
            members.Contains("author")
            && AuthorMetadataRules.Validate(item.Author) is { } authorError
        )
            return authorError;
        if (
            item.Operation == "create_global"
            && item.Author is not null
            && string.IsNullOrWhiteSpace(item.Author)
        )
            return "author must be nonblank when supplied for create_global.";
        if (members.Contains("directory") && !LibraryReadMethods.IsAbsolutePath(item.Directory))
            return "directory must be absolute.";
        if (members.Contains("filePath"))
        {
            var opens = item.Operation == "open_global";
            if (
                !LibraryReadMethods.IsAbsolutePath(item.FilePath)
                || !(
                    opens
                        ? TiaFileExtensions.IsGlobalLibrary(item.FilePath)
                        : TiaFileExtensions.IsLibraryArchive(item.FilePath)
                )
            )
                return "filePath must be absolute and end with "
                    + (opens ? ".al21 or .al21_1." : ".zal21 or .zal21_1.");
        }
        if (members.Contains("openMode") && item.OpenMode is not ("readOnly" or "readWrite"))
            return "openMode must be readOnly or readWrite.";
        if (members.Contains("closeAction") && item.CloseAction is not ("save" or "discard"))
            return "closeAction must be save or discard.";
        if (members.Contains("folderKind") && item.FolderKind is not ("types" or "masterCopies"))
            return "folderKind must be types or masterCopies.";
        if (members.Contains("plcName"))
        {
            if (string.IsNullOrWhiteSpace(item.PlcName))
                return "plcName must be nonblank.";
            if (
                item.PlcFolderPath is { Count: > 32 }
                || item.PlcFolderPath?.Any(string.IsNullOrWhiteSpace) == true
            )
                return "plcFolderPath must contain at most 32 nonblank name segments.";
            if (item.Operation is "create_type" or "create_type_version")
            {
                if (item.PlcKind is not ("block" or "plcType"))
                    return "plcKind must be block or plcType.";
                if (string.IsNullOrWhiteSpace(item.PlcObjectName))
                    return "plcObjectName must be nonblank.";
            }
            else if (item.Operation == "create_master_copy")
            {
                if (item.PlcKind is not ("block" or "plcType" or "tagTable"))
                    return "plcKind must be block, plcType or tagTable.";
                if (string.IsNullOrWhiteSpace(item.PlcObjectName))
                    return "plcObjectName must be nonblank.";
            }
            else if (
                item.Operation != "instantiate_type_version"
                && item.PlcKind is not ("blockGroup" or "typeGroup" or "tagTableGroup")
            )
                return "plcKind must be blockGroup, typeGroup or tagTableGroup.";
        }
        return null;
    }
}
