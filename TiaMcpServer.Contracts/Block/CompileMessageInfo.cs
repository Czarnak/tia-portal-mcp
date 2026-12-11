using System.Text.Json.Serialization;

namespace TiaMcpServer.Contracts.Block;

public class CompileMessageInfo
{
    public string Description { get; set; } = string.Empty;

    public string Path { get; set; } = string.Empty;

    public string Severity { get; set; } = string.Empty;

    /// <summary>
    /// <c>target</c> or <c>other</c>; present only on import-outcome rows of a PLC whose import
    /// target object node was located in the compiler message tree.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Owner { get; set; }

    /// <summary>
    /// Descriptive label of the object node the row lies in, with its user-group chain
    /// (<c>Group/Sub/Name (FC1)</c>); present only on import-outcome rows inside an object node.
    /// Not a selector.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Object { get; set; }
}
