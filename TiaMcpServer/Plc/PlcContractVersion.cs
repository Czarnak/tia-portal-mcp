namespace TiaMcpServer.Plc;

/// <summary>Version of the active PLC read JSON contract.</summary>
public static class PlcContractVersion
{
    public const string Current = "1.0";
}

/// <summary>Version of plc_write; 3.0 separates descriptive preview from ordered direct execution.</summary>
public static class PlcWriteContractVersion
{
    public const string Current = "3.0";
}
