using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using TiaMcpServer.Contracts.Plc;
using TiaMcpServer.Contracts.Shared;
using TiaMcpServer.OperationBatches;

namespace TiaMcpServer.Plc;

/// <summary>Strict request shape for one dedicated PLC operation; the catalog restricts fields per operation.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class PlcOperationRequest : IOperationBatchItem
{
    [Description(
        "Client-supplied unique identifier for this PLC operation; returned results are keyed by it."
    )]
    public string OperationId { get; set; } = string.Empty;

    [Description(
        "PLC operation to run. Reads (plc_read): get_block_content, get_type_content, list_tag_tables, list_opcua_server_interfaces. Writes (plc_write): update_block_logic, patch_block_logic, update_type_content, create_type, delete_type, create_tag_table, delete_tag_table, create_tag, update_tag, delete_tag, create_user_constant, update_user_constant, delete_user_constant, create_block, delete_block, create_block_group, delete_block_group, create_type_group, delete_type_group."
    )]
    public string Operation { get; set; } = string.Empty;

    [Description(
        "PLC block path, e.g. PLC_1/Main or PLC_1/Blocks/Folder/Block. Required by get_block_content, update_block_logic, patch_block_logic, create_block, delete_block, create_block_group and delete_block_group. create_block, create_block_group and delete_block_group also accept PLC/Name (the PLC root group)."
    )]
    public string? BlockPath { get; set; }

    [Description(
        "Required by get_type_content, update_type_content, create_type, delete_type, create_type_group and delete_type_group. For create_type, use PLC/Types/[folder/...]/Name or PLC/Units/Unit/Types/[folder/...]/Name. create_type_group and delete_type_group name the group itself the same way, or PLC/Name for a group directly in the PLC's data types root. In any typePath segment, write a '/' inside a name as %2F and a literal %2F or %25 as %252F or %2525. Every other % is literal. For example, use PLC_1/Types/A%2FB for the type A/B and keep A/B in the source or XML declaration."
    )]
    public string? TypePath { get; set; }

    [Description(
        "Document format. Valid values: source, xml. When expectedContentHash is required, it must be in the same format. Block reads, update_block_logic and patch_block_logic default to xml; type content operations default to source. Block source export is supported for global data blocks and SCL-language FB/FC/OB. XML patch anchors match only the authoritative .xml document."
    )]
    public string? Format { get; set; }

    [Description(
        "Include the object's dependency closure in the exported source. Optional for get_block_content and get_type_content; only meaningful when format is source. The result is context only and carries no contentHash."
    )]
    public bool? WithDependencies { get; set; }

    [Description(
        "Optional PLC software name. For list_tag_tables, when omitted every PLC is read. For plc_write tag, tag-table and user-constant operations it scopes the target; an omitted name that matches several PLCs fails with target_ambiguous."
    )]
    public string? PlcName { get; set; }

    [Description(
        "Tag table name (case-insensitive). Optional for list_tag_tables (returns only that table; no match fails the item with target_not_found); required by the tag, tag-table and user-constant write operations."
    )]
    public string? TableName { get; set; }

    [Description(
        "Optional tag table folder for list_tag_tables and the plc_write tag, tag-table and user-constant operations, as the inventory emits it in folderPath (\"/\" for the root, e.g. /Line/Cell; case-insensitive). Returns only tables directly in that folder; no match fails the item with target_not_found."
    )]
    public string? FolderPath { get; set; }

    [Description(
        "Only for list_tag_tables. Set true to include multilingual comment entries on tags and user constants. Omitted or false skips comments."
    )]
    public bool? IncludeComments { get; set; }

    [Description(
        "Full Simatic ML XML or external-source document in the write format. Required by update_block_logic, update_type_content and create_type."
    )]
    public string? Content { get; set; }

    private PlcTextEdit[]? _edits;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [Description(
        "One or more unique text replacements, required only by patch_block_logic. All anchors refer to the unchanged original base. XML patches target only the authoritative .xml document; source patches target the complete source. Bundle delimiter lines cannot be inserted."
    )]
    public PlcTextEdit[]? Edits
    {
        get => _edits;
        set =>
            _edits =
                value is null || value.Any(edit => edit is null)
                    ? throw new JsonException("edits must be an array of non-null edit objects.")
                    : value;
    }

    [Description(
        "Format-tagged contentHash from a plc_read of the same object in the same format (xml:sha256:<hex> or source:sha256:<hex>). Required by update_block_logic, patch_block_logic and update_type_content. The hash covers the whole served export, including XML bundle companions and separators; a changed object fails with state_changed before patch anchors are resolved."
    )]
    public string? ExpectedContentHash { get; set; }

    [Description(
        "Tag or user-constant name. Required by create/update/delete tag and user-constant operations."
    )]
    public string? Name { get; set; }

    [Description(
        "Optional new name when renaming a tag; only update_tag applies it. Renaming user constants is not supported."
    )]
    public string? NewName { get; set; }

    [Description("Data type, e.g. Bool or Int. Required by create_tag and create_user_constant.")]
    public string? DataType { get; set; }

    [Description("Optional logical address, e.g. %I0.0.")]
    public string? LogicalAddress { get; set; }

    [Description(
        "Constant value. Required by create_user_constant; optional for update_user_constant."
    )]
    public string? Value { get; set; }

    private PlcComment[]? _comment;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [Description(
        "Optional for create_tag, update_tag, create_user_constant and update_user_constant. Supply one or more {culture, text} entries with distinct project languages, e.g. en-US. Empty text clears that language. Unlisted languages stay unchanged."
    )]
    public PlcComment[]? Comment
    {
        get => _comment;
        set =>
            _comment = value
                ?.Select(entry =>
                    entry is not null
                    && CultureNameRules.CanonicalName(entry.Culture) is { } culture
                        ? entry with
                        {
                            Culture = culture,
                        }
                        : entry!
                )
                .ToArray()
                ?? throw new JsonException("comment must be an array of culture and text objects.");
    }

    [Description("Optional tag attribute: external accessibility.")]
    public bool? ExternalAccessible { get; set; }

    [Description("Optional tag attribute: external visibility.")]
    public bool? ExternalVisible { get; set; }

    [Description("Optional tag attribute: external writability.")]
    public bool? ExternalWritable { get; set; }

    [Description("Block type for create_block. Valid values: FB, FC, OB, GlobalDB.")]
    public string? BlockType { get; set; }

    [Description(
        "Programming language for create_block (FB/FC/OB only). Valid values: LAD, FBD, STL, SCL, GRAPH (FB only). Defaults to LAD. Omit for blockType=GlobalDB, which always uses DB."
    )]
    public string? Language { get; set; }

    [Description(
        "OB event class for create_block when blockType=OB; defaults to ProgramCycle. The server assigns the OB number."
    )]
    public string? ObEventClass { get; set; }

    [Description(
        "Required by list_opcua_server_interfaces: absolute local directory the exported NodeSet XML files are written to. Must not be the user profile root or a drive root and must not traverse outside itself ('..'); created if missing."
    )]
    public string? ExportDirectory { get; set; }
}
