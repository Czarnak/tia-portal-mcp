using System.Text.Json.Serialization;

namespace TiaMcpServer.Contracts.Hmi;

/// <summary>Internal identity and mutation evidence for one HMI write.</summary>
public sealed class HmiWriteExecutionInfo
{
    public const string None = "none";
    public const string Possible = "possible";

    public string MutationState { get; set; } = None;

    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public HmiWriteExecutionTargetInfo? Target { get; set; }
    public List<string> AffectedTagNames { get; set; } = new();
}

public sealed class HmiWriteExecutionTargetInfo
{
    public const string TagTable = "tagTable";
    public const string Tag = "tag";
    public const string Alarm = "alarm";

    public string DeviceName { get; set; } = string.Empty;
    public string SoftwareName { get; set; } = string.Empty;
    public string Kind { get; set; } = string.Empty;

    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public string? AlarmKind { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public string? OriginalName { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public string? AttemptedName { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public string? ResultingName { get; set; }
}

/// <summary>One previously written tag whose current table membership may affect verification.</summary>
public sealed class HmiWriteTagCandidateInfo
{
    public string DeviceName { get; set; } = string.Empty;
    public string SoftwareName { get; set; } = string.Empty;
    public string TagName { get; set; } = string.Empty;
}
