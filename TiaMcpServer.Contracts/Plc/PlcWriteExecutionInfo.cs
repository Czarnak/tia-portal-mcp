using System.Text.Json.Serialization;

namespace TiaMcpServer.Contracts.Plc;

/// <summary>Execution identity and conservative mutation provenance for one PLC worker call.</summary>
public sealed class PlcWriteExecutionInfo
{
    /// <summary>Resolved native identity, or null if no complete target identity was captured.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public PlcWriteExecutionTargetInfo? Target { get; set; }

    /// <summary>None before the first native mutation boundary; possible from that boundary onward.</summary>
    public string MutationState { get; set; } = PlcWriteMutationStates.None;

    /// <summary>
    /// Failed update_tag only: the tag before the first setter and after the failure. Absent when
    /// either state could not be read; a successful update reports its states in its payload.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PlcTagUpdateEvidenceInfo? TagUpdate { get; set; }
}

/// <summary>Observed tag states around a failed update_tag, separate from the native failure.</summary>
public sealed class PlcTagUpdateEvidenceInfo
{
    public PlcTagStateInfo Before { get; set; } = new();
    public PlcTagStateInfo Observed { get; set; } = new();
}

/// <summary>
/// The worker methods that carry PLC execution evidence: every public plc_write operation after
/// patch resolution. Worker evidence capture and host dispatch provenance share this one list.
/// </summary>
public static class PlcWriteExecutionMethods
{
    private static readonly HashSet<string> Methods = new(StringComparer.Ordinal)
    {
        "update_block_logic",
        "update_type_content",
        "create_type",
        "delete_type",
        "create_tag_table",
        "delete_tag_table",
        "create_tag",
        "update_tag",
        "delete_tag",
        "create_user_constant",
        "update_user_constant",
        "delete_user_constant",
        "create_block",
        "delete_block",
        "create_block_group",
        "delete_block_group",
        "create_type_group",
        "delete_type_group",
    };

    public static IReadOnlyCollection<string> All => Methods;

    public static bool Contains(string? method) => method is not null && Methods.Contains(method);
}

public static class PlcWriteMutationStates
{
    public const string None = "none";
    public const string Possible = "possible";
}

/// <summary>Canonical resolved owner and target placement; inapplicable members are explicit nulls.</summary>
public sealed class PlcWriteExecutionTargetInfo
{
    public string Kind { get; set; } = string.Empty;
    public string DeviceName { get; set; } = string.Empty;
    public string PlcName { get; set; } = string.Empty;

    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public string? FolderPath { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public string? TableName { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public string? Name { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public string? BlockPath { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public string? TypePath { get; set; }
}
