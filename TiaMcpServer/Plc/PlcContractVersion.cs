namespace TiaMcpServer.Plc;

/// <summary>Version of the active PLC read JSON contract.</summary>
public static class PlcContractVersion
{
    public const string Current = "1.0";
}

/// <summary>Version of plc_write. Version 3.1 adds observational tagState verification for update_tag.</summary>
public static class PlcWriteContractVersion
{
    public const string Current = "3.1";
}
