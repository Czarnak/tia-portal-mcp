using Siemens.Engineering;
using TiaMcpServer.Contracts.Plc;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OpennessWorker.Openness.Infrastructure;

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
    private readonly Func<long>? _portalDisposalRevision;
    private readonly long? _initialDisposalRevision;
    private bool _enabled;
    private bool _possible;
    private bool _disposed;
    private PlcWriteExecutionTargetInfo? _target;
    private PlcTagUpdateEvidenceInfo? _tagUpdate;

    internal PlcWriteExecutionScope(
        string? method = null,
        Func<long>? portalDisposalRevision = null
    )
    {
        _previous = _current;
        _portalDisposalRevision = portalDisposalRevision;
        _initialDisposalRevision = portalDisposalRevision?.Invoke();
        _current = this;
        EnableMethod(method);
    }

    internal static bool IsEnabled => _current?._enabled == true;

    internal static bool IsRecoverable(Exception exception) =>
        OpennessExceptions.IsRecoverable(exception)
        && (
            exception is not EngineeringException
            || _current is not { _enabled: true, _portalDisposalRevision: { } revision } scope
            || revision() == scope._initialDisposalRevision
        );

    internal void EnableMethod(string? method) =>
        _enabled = PlcWriteExecutionMethods.Contains(method);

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

    /// <summary>States already read around a failed update_tag; nothing is read here.</summary>
    internal static void SetFailedTagUpdate(PlcTagStateInfo before, PlcTagStateInfo observed)
    {
        if (_current is { _enabled: true } scope)
            scope._tagUpdate = new PlcTagUpdateEvidenceInfo
            {
                Before = before,
                Observed = observed,
            };
    }

    internal PlcWriteExecutionInfo? Snapshot() =>
        !_enabled
            ? null
            : new PlcWriteExecutionInfo
            {
                Target = _target is null ? null : Copy(_target),
                MutationState = _possible
                    ? PlcWriteMutationStates.Possible
                    : PlcWriteMutationStates.None,
                TagUpdate = _tagUpdate,
            };

    internal WorkerResponse Complete(WorkerResponse response)
    {
        if (_enabled)
            response.PlcWriteExecution = Snapshot();
        return response;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _current = _previous;
    }

    private static PlcWriteExecutionTargetInfo Copy(PlcWriteExecutionTargetInfo target) =>
        new()
        {
            Kind = target.Kind,
            DeviceName = target.DeviceName,
            PlcName = target.PlcName,
            FolderPath = target.FolderPath,
            TableName = target.TableName,
            Name = target.Name,
            BlockPath = target.BlockPath,
            TypePath = target.TypePath,
        };
}
