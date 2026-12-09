namespace TiaMcpServer.Contracts.Vci;

public static class VciNotes
{
    public const string FilesRemain = "files remain on disk";
    public const string ImportedNotValidated = "imported, not validated; run `compile_check`";
    public const string SaveProject =
        "call `save_project`; unsaved workspaces and mappings are lost on close";
    public const string SimaticSdSafetyFobExportRefusal =
        "SimaticSD export is disabled for this SCL Safety runtime-group OB on TIA Portal V21 because native export can terminate Portal.";
}
