using System.Text.Json.Serialization;

namespace TiaMcpServer.Contracts.Plc;

public class PlcTagStateInfo
{
    public string Name { get; set; } = string.Empty;
    public string DataTypeName { get; set; } = string.Empty;
    public string LogicalAddress { get; set; } = string.Empty;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? ExternalAccessible { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? ExternalVisible { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? ExternalWritable { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PlcComment[]? Comment { get; set; }
}
