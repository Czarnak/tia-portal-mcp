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
