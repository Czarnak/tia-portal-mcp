using System.Text.Json.Serialization;

namespace TiaMcpServer.Contracts.Network;

/// <summary>Internal target identity and mutation provenance for a single Network write.</summary>
public sealed class NetworkWriteExecutionInfo
{
    public const string None = "none";
    public const string Possible = "possible";

    public string MutationState { get; set; } = None;

    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public NetworkWriteExecutionTargetInfo? Target { get; set; }
}

/// <summary>Canonical executed identity. Inapplicable identity fields are explicit nulls.</summary>
public sealed class NetworkWriteExecutionTargetInfo
{
    public const string Device = "device";
    public const string Node = NetworkObjectKinds.Node;
    public const string Subnet = NetworkObjectKinds.Subnet;

    public string Kind { get; set; } = string.Empty;

    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public string? DeviceName { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public List<NetworkInterfacePathSegmentInfo>? InterfacePath { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public string? NodeId { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public string? SubnetId { get; set; }
}

public static class NetworkWriteExecutionMethods
{
    public static bool Contains(string? method) =>
        method
            is "add_network_device"
                or "configure_network_device"
                or "create_subnet"
                or "update_subnet"
                or "delete_subnet";
}
