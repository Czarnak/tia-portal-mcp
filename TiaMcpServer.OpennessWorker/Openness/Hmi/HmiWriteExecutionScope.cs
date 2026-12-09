using Siemens.Engineering;
using TiaMcpServer.Contracts.Hmi;
using TiaMcpServer.Contracts.Safety;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OpennessWorker.Openness.Infrastructure;

namespace TiaMcpServer.OpennessWorker.Openness.Hmi;

/// <summary>Collects observations from one synchronous HMI write without querying Portal after failure.</summary>
internal sealed class HmiWriteExecutionScope : IDisposable
{
    [ThreadStatic]
    private static HmiWriteExecutionScope? current;

    private readonly HmiWriteExecutionScope? _previous;
    private readonly Func<long>? _portalDisposalRevision;
    private readonly long? _initialDisposalRevision;
    private readonly List<string> _affectedTags = new();
    private bool _enabled;
    private bool _possible;
    private DiscoveredHmiSoftware? _owner;
    private HmiWriteExecutionTargetInfo? _target;
    private HmiWriteOutcomeInfo? _outcome;

    private HmiWriteExecutionScope(Func<long>? portalDisposalRevision)
    {
        _previous = current;
        _portalDisposalRevision = portalDisposalRevision;
        _initialDisposalRevision = portalDisposalRevision?.Invoke();
        current = this;
    }

    internal static HmiWriteExecutionScope Begin(Func<long>? portalDisposalRevision = null) =>
        new(portalDisposalRevision);

    internal void EnableMethod(string? method) =>
        _enabled =
            method?.StartsWith("hmi_", StringComparison.Ordinal) == true
            && OperationPolicyCatalog.GetCapability(method) == OperationCapability.ProjectMutation;

    internal static void RecordOwner(DiscoveredHmiSoftware owner)
    {
        if (current is { _enabled: true } scope)
            scope._owner = owner;
    }

    internal static HmiWriteOutcomeInfo StartOutcome(string objectName)
    {
        var outcome = new HmiWriteOutcomeInfo { ObjectName = objectName };
        if (current is { _enabled: true } scope)
            scope._outcome = outcome;
        return outcome;
    }

    internal static void RecordTarget(
        string kind,
        Func<string>? originalName,
        string? attemptedName,
        string? alarmKind = null
    )
    {
        if (current is not { _enabled: true, _owner: { } owner } scope)
            return;

        scope._target = new()
        {
            DeviceName = owner.DeviceName,
            SoftwareName = owner.SoftwareName,
            Kind = kind,
            AlarmKind = alarmKind,
            OriginalName = originalName?.Invoke(),
            AttemptedName = attemptedName,
        };
    }

    internal static string? ObserveResultingName(Func<string> readName)
    {
        if (current is not { _enabled: true, _target: { } target })
            return null;

        target.ResultingName = Observe(readName);
        return target.ResultingName;
    }

    internal static T? Observe<T>(Func<T?> observation)
        where T : class
    {
        try
        {
            return observation();
        }
        catch (EngineeringException exception) when (IsRecoverable(exception))
        {
            // Optional verification evidence cannot veto a native write.
            return null;
        }
    }

    internal static bool IsRecoverable(Exception exception) =>
        OpennessExceptions.IsRecoverable(exception)
        && (
            exception is not EngineeringException
            || current is not { _enabled: true, _portalDisposalRevision: { } revision } scope
            || revision() == scope._initialDisposalRevision
        );

    internal static bool MatchesOwner(HmiWriteTagCandidateInfo candidate) =>
        current?._owner is { } owner
        && string.Equals(owner.DeviceName, candidate.DeviceName, StringComparison.OrdinalIgnoreCase)
        && string.Equals(
            owner.SoftwareName,
            candidate.SoftwareName,
            StringComparison.OrdinalIgnoreCase
        );

    internal static void RecordAffectedTag(string name)
    {
        if (
            current is { _enabled: true } scope
            && !scope._affectedTags.Contains(name, StringComparer.OrdinalIgnoreCase)
        )
            scope._affectedTags.Add(name);
    }

    internal static void MarkPossible()
    {
        if (current is { _enabled: true } scope)
            scope._possible = true;
    }

    internal WorkerResponse Complete(WorkerResponse response)
    {
        if (!_enabled)
            return response;

        response.HmiWriteExecution = new()
        {
            MutationState = _possible ? HmiWriteExecutionInfo.Possible : HmiWriteExecutionInfo.None,
            Target = _target,
            AffectedTagNames = _possible ? _affectedTags : new(),
        };
        if (response.FailureCategory == WorkerFailureCategories.PortalLost)
            response.HmiWriteOutcome ??= _outcome;
        return response;
    }

    public void Dispose() => current = _previous;
}
