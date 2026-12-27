using System.Text.Json.Serialization;

namespace TiaMcpServer.Contracts.Plc;

public class UserConstantInfo
{
    public string Name { get; set; } = string.Empty;

    public string DataType { get; set; } = string.Empty;

    /// <summary>The constant's value; null when unreadable.</summary>
    public string? Value { get; set; } = string.Empty;

    /// <summary>All comment texts when requested and readable, otherwise omitted.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PlcComment[]? Comment { get; set; }
}
