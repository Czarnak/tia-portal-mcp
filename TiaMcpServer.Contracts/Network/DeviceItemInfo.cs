using System.Text.Json.Serialization;

namespace TiaMcpServer.Contracts.Network;

public class DeviceItemInfo
{
    public string? Name { get; set; }

    public string? TypeIdentifier { get; set; }

    public int? PositionNumber { get; set; }

    /// <summary>
    /// Legacy member, always null: a TIA device item exposes no 'Address' attribute. I/O
    /// addresses are reported under <see cref="IoDetails"/> (<c>ioDetails.addresses</c>).
    /// </summary>
    public string? Address { get; set; }

    /// <summary>
    /// Structured I/O evidence (addresses, channels, and — when requested — tag matches) for this
    /// device item. Only present when the read requested <c>includeIoDetails</c>; a default read
    /// leaves it null and the <see cref="JsonIgnoreCondition.WhenWritingNull"/> decoration keeps
    /// the default response byte-identical to earlier versions. <see cref="Address"/> is a
    /// separate legacy member that is always null.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DeviceItemIoDetailsInfo? IoDetails { get; set; }

    /// <summary>
    /// True when a deterministic selector for this device item was successfully constructed.
    /// False when required evidence (device name, item path) was missing or unreadable.
    /// </summary>
    public bool Selectable { get; set; }

    /// <summary>
    /// Selector that can be forwarded directly into an inspect_network_object request.
    /// Null when <see cref="Selectable"/> is false.
    /// </summary>
    public NetworkObjectSelectorInfo? Selector { get; set; }

    /// <summary>
    /// Diagnostic messages explaining why the selector is absent or degraded.
    /// Empty when <see cref="Selectable"/> is true.
    /// </summary>
    public List<string> SelectorDiagnostics { get; set; } = new();

    /// <summary>
    /// Communication connections owned by this device item, in their composition order.
    /// Always present; a device item without connections reports an empty list.
    /// </summary>
    public List<CommunicationConnectionInfo> CommunicationConnections { get; set; } =
        new List<CommunicationConnectionInfo>();

    /// <summary>
    /// Always present. An item without network interfaces reports an empty list, so a consumer
    /// walking the hardware tree never has to distinguish "none" from "not modelled".
    /// </summary>
    public List<NetworkInterfaceInfo> NetworkInterfaces { get; set; } =
        new List<NetworkInterfaceInfo>();

    /// <summary>Always present. A leaf item reports an empty list rather than null.</summary>
    public List<DeviceItemInfo> Items { get; set; } = new List<DeviceItemInfo>();
}
