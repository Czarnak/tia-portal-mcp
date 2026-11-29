using TiaMcpServer.Contracts.Plc;
using TiaMcpServer.Contracts.Worker;

namespace TiaMcpServer.OpennessWorker.Openness.Plc;

/// <summary>
/// Cached execution evidence for one synchronous worker request. No native getter runs while
/// a response is attached, including after Portal loss. Nested scopes and later requests are isolated.
/// </summary>
internal sealed class PlcWriteExecutionScope : IDisposable
{
    [ThreadStatic]
    private static PlcWriteExecutionScope? _current;

    private readonly PlcWriteExecutionScope? _previous;
    private bool _enabled;
    private bool _possible;
    private bool _disposed;
    private PlcWriteExecutionTargetInfo? _target;

    internal PlcWriteExecutionScope(string? method = null)
    {
        _previous = _current;
        _current = this;
        EnableMethod(method);
    }

    internal static bool IsEnabled => _current?._enabled == true;

    internal void EnableMethod(string? method)
        => _enabled = method is "update_block_logic" or "update_type_content"
            or "create_tag_table" or "delete_tag_table" or "create_tag" or "update_tag" or "delete_tag"
            or "create_user_constant" or "update_user_constant" or "delete_user_constant"
            or "create_block" or "delete_block" or "create_block_group" or "delete_block_group";

    internal static void SetTarget(PlcWriteExecutionTargetInfo target)
    {
        if (_current is { _enabled: true } scope)
            scope._target = Copy(target);
    }

    /// <summary>A rename can invalidate the cached name before its fresh value can be observed.</summary>
    internal static void ClearTarget()
    {
        if (_current is { _enabled: true } scope)
            scope._target = null;
    }

    /// <summary>Called before the first native mutation; cleanup never resets possible mutation.</summary>
    internal static void MarkPossible()
    {
        if (_current is { _enabled: true } scope)
            scope._possible = true;
    }

    internal PlcWriteExecutionInfo? Snapshot()
        => !_enabled ? null : new PlcWriteExecutionInfo
        {
            Target = _target is null ? null : Copy(_target),
            MutationState = _possible ? PlcWriteMutationStates.Possible : PlcWriteMutationStates.None
        };

    internal WorkerResponse Complete(WorkerResponse response)
    {
        if (_enabled)
            response.PlcWriteExecution = Snapshot();
        return response;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _current = _previous;
    }

    private static PlcWriteExecutionTargetInfo Copy(PlcWriteExecutionTargetInfo target)
        => new()
        {
            Kind = target.Kind,
            DeviceName = target.DeviceName,
            PlcName = target.PlcName,
            FolderPath = target.FolderPath,
            TableName = target.TableName,
            Name = target.Name,
            BlockPath = target.BlockPath,
            TypePath = target.TypePath
        };
}
