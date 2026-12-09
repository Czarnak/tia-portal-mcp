using TiaMcpServer.Safety.Pipeline;

namespace TiaMcpServer.Vci;

public static class VciGuardDefinitions
{
    public const string NameNotRepresentable = "vci_name_not_representable";
    public const string WorkspaceExists = "vci_workspace_exists";
    public const string StateUnverifiable = "vci_state_unverifiable";
    public const string FilesRemain = "vci_files_remain";
    public const string ImportUnvalidated = "vci_import_unvalidated";
    public const string SimaticSdSafetyFobExport = "vci_simatic_sd_safety_fob_export";
    public static IReadOnlyList<WriteGuardDefinition> Definitions { get; } =
        WriteGuardCatalog.NonInteractive(
            new[]
            {
                new WriteGuardDefinition(
                    NameNotRepresentable,
                    WriteGuardSeverities.Block,
                    "A mirrored name or path cannot be represented on disk."
                ),
                new WriteGuardDefinition(
                    WorkspaceExists,
                    WriteGuardSeverities.Block,
                    "An existing workspace uses the requested root."
                ),
                new WriteGuardDefinition(
                    StateUnverifiable,
                    WriteGuardSeverities.Block,
                    "A safe export format or export directory could not be established."
                ),
                new WriteGuardDefinition(
                    FilesRemain,
                    WriteGuardSeverities.Info,
                    "Deleting a workspace or mapping leaves its files on disk."
                ),
                new WriteGuardDefinition(
                    ImportUnvalidated,
                    WriteGuardSeverities.Info,
                    "Imported content is not validated; run compile_check."
                ),
                new WriteGuardDefinition(
                    SimaticSdSafetyFobExport,
                    WriteGuardSeverities.Info,
                    "SIMATIC SD export of an identified Safety runtime-group OB will be refused."
                ),
            },
            "VCI"
        );
}
