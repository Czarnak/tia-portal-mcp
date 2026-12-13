namespace TiaMcpServer.Contracts.Plc;

public sealed class PlcTypeMutationResultInfo
{
    public bool Success { get; set; }
    public string Operation { get; set; } = string.Empty;
    public string PlcName { get; set; } = string.Empty;
    public string TypePath { get; set; } = string.Empty;
    public string TypeName { get; set; } = string.Empty;
}
