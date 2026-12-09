using TiaMcpServer.Contracts.Network;

namespace TiaMcpServer.OpennessWorker.Openness.Network;

/// <summary>Captures write evidence for one synchronous worker request without post-failure native reads.</summary>
internal sealed class NetworkWriteExecutionScope : IDisposable
{
    [ThreadStatic]
    private static NetworkWriteExecutionScope? _current;

    private readonly NetworkWriteExecutionScope? _previous;
    private bool _enabled;
    private bool _possible;
    private bool _disposed;
    private NetworkWriteExecutionTargetInfo? _target;

    private NetworkWriteExecutionScope(string? method)
    {
        _previous = _current;
        _current = this;
        EnableMethod(method);
    }

    internal static NetworkWriteExecutionScope Begin(string? method = null) => new(method);

    internal void EnableMethod(string? method) =>
        _enabled = NetworkWriteExecutionMethods.Contains(method);

    internal static void MarkPossible()
    {
        if (_current is { _enabled: true } scope)
            scope._possible = true;
    }

    internal static void SetDevice(string? name)
    {
        if (_current is { _enabled: true } scope && !string.IsNullOrWhiteSpace(name))
            scope._target = new()
            {
                Kind = NetworkWriteExecutionTargetInfo.Device,
                DeviceName = name,
            };
    }

    internal static void SetNode(NetworkObjectSelectorInfo target)
    {
        if (_current is { _enabled: true } scope)
        {
            scope._target = new()
            {
                Kind = NetworkWriteExecutionTargetInfo.Node,
                DeviceName = target.DeviceName,
                NodeId = target.NodeId,
                InterfacePath = target
                    .InterfacePath!.Select(segment => new NetworkInterfacePathSegmentInfo
                    {
                        Name = segment.Name,
                        PositionNumber = segment.PositionNumber,
                        TypeIdentifier = segment.TypeIdentifier,
                    })
                    .ToList(),
            };
        }
    }

    internal static void SetSubnet(string? subnetId)
    {
        if (_current is { _enabled: true } scope && !string.IsNullOrWhiteSpace(subnetId))
            scope._target = new()
            {
                Kind = NetworkWriteExecutionTargetInfo.Subnet,
                SubnetId = subnetId,
            };
    }

    internal NetworkWriteExecutionInfo? Snapshot() =>
        !_enabled
            ? null
            : new()
            {
                Target = _target,
                MutationState = _possible
                    ? NetworkWriteExecutionInfo.Possible
                    : NetworkWriteExecutionInfo.None,
            };

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _current = _previous;
    }
}
