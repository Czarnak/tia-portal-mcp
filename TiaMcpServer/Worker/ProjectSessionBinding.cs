using TiaMcpServer.Contracts.Multiuser;
using TiaMcpServer.Contracts.Paths;
using TiaMcpServer.Contracts.Worker;

namespace TiaMcpServer.Contracts.Project;

/// <summary>
/// Process-local project binding state. A configured path is only a caller assertion; guarded
/// writes require a complete identity observed from the worker and stored in the Verified state.
/// </summary>
public sealed class ProjectSessionBinding
{
    private readonly object _gate = new();
    private string? _configuredProjectPath;
    private WorkerSessionIdentity? _verifiedIdentity;
    private string _state;
    private string _bindingId = Guid.NewGuid().ToString("N");
    private long _revision;
    private string? _invalidatedReason;

    public ProjectSessionBinding(string? startupProjectPath)
    {
        _configuredProjectPath = ProjectPathNormalization.Canonicalize(startupProjectPath);
        _state = _configuredProjectPath is null
            ? ProjectBindingSnapshot.UnboundState
            : ProjectBindingSnapshot.ConfiguredUnverifiedState;
    }

    public bool IsVerified
    {
        get
        {
            lock (_gate)
            {
                return _state == ProjectBindingSnapshot.VerifiedState
                    && _verifiedIdentity is not null;
            }
        }
    }

    /// <summary>The single bind-first refusal for every project-scoped call on a non-verified session.</summary>
    public const string BindFirstMessage =
        "A worker-verified project binding is required. Call bind_project first, or configure --project and verify it. "
        + "In read-write/full mode, you can also call open_project explicitly.";

    private const string RebindInstruction =
        "Call bind_project with forceRebind=true to rebind this session to an already-open project, "
        + "or call open_project with forceRebind=true in read-write/full mode. You can also start a new MCP session for a different TIA project.";

    private static string AlreadyBoundError(string boundProjectPath, string requestedProjectPath) =>
        $"This MCP session is already bound to project '{boundProjectPath}' and cannot use '{requestedProjectPath}'. {RebindInstruction}";

    public ProjectBindingSnapshot CaptureSnapshot()
    {
        lock (_gate)
        {
            return SnapshotNoLock();
        }
    }

    /// <summary>Reports whether a deliberate open/bind transition would be allowed.</summary>
    public bool CanBind(string? projectPath, bool forceRebind, out string? error)
    {
        lock (_gate)
        {
            error = null;
            var requested = Normalize(projectPath);
            if (requested is null)
            {
                error = "Project path is required.";
                return false;
            }

            if (_state == ProjectBindingSnapshot.InvalidatedState && !forceRebind)
            {
                error =
                    $"This MCP session binding was invalidated ({_invalidatedReason ?? "session identity changed"}). {RebindInstruction}";
                return false;
            }

            var current = _verifiedIdentity?.ProjectPath ?? _configuredProjectPath;
            if (current is null || IsSameProject(current, requested) || forceRebind)
            {
                return true;
            }

            error = AlreadyBoundError(current, requested);
            return false;
        }
    }

    /// <summary>
    /// Atomically captures the binding revision and resolves the request path against that same
    /// revision. Callers use the returned snapshot as the exact worker precondition, avoiding a
    /// capture/resolve race when another request rebinds the host session.
    /// </summary>
    public bool TryResolveWithSnapshot(
        string? requestedProjectPath,
        out ProjectBindingSnapshot snapshot,
        out string? effectiveProjectPath,
        out string? error
    )
    {
        lock (_gate)
        {
            snapshot = SnapshotNoLock();
            effectiveProjectPath = null;
            error = null;

            if (_state == ProjectBindingSnapshot.InvalidatedState)
            {
                error =
                    $"This MCP session binding was invalidated ({_invalidatedReason ?? "session identity changed"}). {RebindInstruction}";
                return false;
            }

            var requested = Normalize(requestedProjectPath);
            var current = _verifiedIdentity?.ProjectPath ?? _configuredProjectPath;
            if (requested is null)
            {
                effectiveProjectPath = current;
                return true;
            }

            if (current is null)
            {
                error = BindFirstMessage;
                return false;
            }

            if (IsSameProject(current, requested))
            {
                effectiveProjectPath = current;
                return true;
            }

            error = AlreadyBoundError(current, requested);
            return false;
        }
    }

    /// <summary>
    /// Backward-compatible path assertion. It creates ConfiguredUnverified state; it is not
    /// sufficient for a guarded write until <see cref="TryPromoteConfigured"/> succeeds.
    /// </summary>
    public bool Bind(string projectPath, bool forceRebind, out string? error)
    {
        lock (_gate)
        {
            if (!CanBind(projectPath, forceRebind, out error))
            {
                return false;
            }

            var canonical = ProjectPathNormalization.Canonicalize(projectPath);
            if (canonical is null)
            {
                error = "Project path is required.";
                return false;
            }

            var current = _verifiedIdentity?.ProjectPath ?? _configuredProjectPath;
            if (
                !forceRebind
                && (
                    _state == ProjectBindingSnapshot.ConfiguredUnverifiedState
                    || _state == ProjectBindingSnapshot.VerifiedState
                )
                && current is not null
                && IsSameProject(current, canonical)
            )
            {
                // Reasserting the same path must not discard a complete worker identity. A real
                // rebind (different path or forceRebind) still creates a new unverified revision.
                return true;
            }

            _configuredProjectPath = canonical;
            _verifiedIdentity = null;
            TransitionTo(ProjectBindingSnapshot.ConfiguredUnverifiedState, invalidatedReason: null);
            return true;
        }
    }

    /// <summary>Adopts a complete worker identity against the expected binding revision.</summary>
    public bool TryAdoptVerified(
        ProjectBindingSnapshot expected,
        WorkerSessionIdentity? identity,
        out string? error
    )
    {
        lock (_gate)
        {
            if (!TryValidateCompleteIdentity(identity, out var canonicalPath, out error))
            {
                return false;
            }

            if (
                _state == ProjectBindingSnapshot.VerifiedState
                && _verifiedIdentity is not null
                && SameIdentity(_verifiedIdentity, identity!, canonicalPath!)
            )
            {
                return TryRefreshContext(identity!.Context, out error);
            }

            if (!expected.SameBinding(SnapshotNoLock()))
            {
                error =
                    "The project binding changed before the selected worker identity could be adopted.";
                return false;
            }

            SetVerified(identity!, canonicalPath!);
            return true;
        }
    }

    /// <summary>Binds atomically to worker-reported ground truth after open/create/save-as.</summary>
    public bool BindVerified(WorkerSessionIdentity? identity, bool forceRebind, out string? error)
    {
        lock (_gate)
        {
            if (!TryValidateCompleteIdentity(identity, out var canonicalPath, out error))
            {
                return false;
            }

            if (!CanBind(canonicalPath, forceRebind, out error))
            {
                return false;
            }

            if (
                _state == ProjectBindingSnapshot.VerifiedState
                && _verifiedIdentity is not null
                && SameIdentity(_verifiedIdentity, identity!, canonicalPath!)
            )
                return TryRefreshContext(identity!.Context, out error);

            SetVerified(identity!, canonicalPath!);
            return true;
        }
    }

    /// <summary>
    /// Promotes only an explicitly configured path after the worker reports the same project and
    /// a complete session identity. An ordinary unbound read can never bind through this method.
    /// </summary>
    public bool TryPromoteConfigured(WorkerSessionIdentity? identity, out string? error)
    {
        lock (_gate)
        {
            error = null;
            if (_state == ProjectBindingSnapshot.VerifiedState && _verifiedIdentity is not null)
            {
                if (!TryValidateCompleteIdentity(identity, out var verifiedPath, out error))
                {
                    return false;
                }

                if (SameIdentity(_verifiedIdentity, identity!, verifiedPath!))
                {
                    // Two concurrent status probes may both have observed the same configured
                    // revision. Accept the second identical response instead of invalidating the
                    // binding that the first probe has just verified.
                    return TryRefreshContext(identity!.Context, out error);
                }

                error =
                    "The configured project was already verified against a different worker session identity.";
                return false;
            }

            if (
                _state != ProjectBindingSnapshot.ConfiguredUnverifiedState
                || _configuredProjectPath is null
            )
            {
                error = "No explicitly configured project path is waiting for worker verification.";
                return false;
            }

            if (!TryValidateCompleteIdentity(identity, out var canonicalPath, out error))
            {
                return false;
            }

            if (!IsSameProject(_configuredProjectPath, canonicalPath!))
            {
                error = AlreadyBoundError(_configuredProjectPath, canonicalPath!);
                return false;
            }

            SetVerified(identity!, canonicalPath!);
            return true;
        }
    }

    /// <summary>Returns the exact verified binding required for project-mutating operations.</summary>
    public bool TryGetVerified(
        string? requestedProjectPath,
        out ProjectBindingSnapshot? binding,
        out string? error
    )
    {
        lock (_gate)
        {
            binding = null;
            error = null;

            if (_state == ProjectBindingSnapshot.InvalidatedState)
            {
                error =
                    $"The verified project binding was invalidated ({_invalidatedReason ?? "session identity changed"}). {RebindInstruction}";
                return false;
            }

            if (_state != ProjectBindingSnapshot.VerifiedState || _verifiedIdentity is null)
            {
                error = BindFirstMessage;
                return false;
            }

            var requested = Normalize(requestedProjectPath);
            if (requested is not null && !IsSameProject(_verifiedIdentity.ProjectPath!, requested))
            {
                error = AlreadyBoundError(_verifiedIdentity.ProjectPath!, requested);
                return false;
            }

            binding = SnapshotNoLock();
            return true;
        }
    }

    public bool MatchesVerifiedIdentity(WorkerSessionIdentity? identity, out string? error)
    {
        lock (_gate)
        {
            error = null;
            if (_state != ProjectBindingSnapshot.VerifiedState || _verifiedIdentity is null)
            {
                error = "This MCP session has no verified project identity.";
                return false;
            }

            if (!TryValidateCompleteIdentity(identity, out var path, out error))
            {
                return false;
            }

            if (!SameIdentity(_verifiedIdentity, identity!, path!))
            {
                error =
                    $"The worker session identity changed. Expected worker '{_verifiedIdentity.WorkerSessionId}', "
                    + $"generation {_verifiedIdentity.SessionGeneration}, Portal PID {_verifiedIdentity.PortalProcessId}, "
                    + $"project '{_verifiedIdentity.ProjectPath}', but observed worker '{identity!.WorkerSessionId}', "
                    + $"generation {identity.SessionGeneration}, Portal PID {identity.PortalProcessId}, project '{path}'.";
                return false;
            }

            return TryRefreshContext(identity!.Context, out error);
        }
    }

    public void Invalidate(string reason)
    {
        lock (_gate)
        {
            _configuredProjectPath = _verifiedIdentity?.ProjectPath ?? _configuredProjectPath;
            _verifiedIdentity = null;
            TransitionTo(ProjectBindingSnapshot.InvalidatedState, reason);
        }
    }

    /// <summary>
    /// Invalidates only if the binding is still the exact revision that a failed request used.
    /// A late response from an older request must never invalidate a newer, valid rebind.
    /// </summary>
    public bool TryInvalidate(ProjectBindingSnapshot expected, string reason)
    {
        lock (_gate)
        {
            if (!expected.SameBinding(SnapshotNoLock()))
            {
                return false;
            }

            _configuredProjectPath = _verifiedIdentity?.ProjectPath ?? _configuredProjectPath;
            _verifiedIdentity = null;
            TransitionTo(ProjectBindingSnapshot.InvalidatedState, reason);
            return true;
        }
    }

    /// <summary>Clears only the proved revision and returns that exact transition under the same lock.</summary>
    public bool TryClear(ProjectBindingSnapshot expected, out ProjectBindingSnapshot? cleared)
    {
        lock (_gate)
        {
            cleared = null;
            if (!expected.SameBinding(SnapshotNoLock()))
                return false;
            Clear(expected.ProjectPath, out _);
            cleared = SnapshotNoLock();
            return true;
        }
    }

    public bool Clear(string? projectPath, out string? error)
    {
        lock (_gate)
        {
            error = null;
            var requested = Normalize(projectPath);
            var current = _verifiedIdentity?.ProjectPath ?? _configuredProjectPath;
            if (requested is not null && current is not null && !IsSameProject(current, requested))
            {
                error =
                    $"This MCP session is already bound to project '{current}' and cannot clear '{requested}'.";
                return false;
            }

            _configuredProjectPath = null;
            _verifiedIdentity = null;
            TransitionTo(ProjectBindingSnapshot.UnboundState, invalidatedReason: null);
            return true;
        }
    }

    private void SetVerified(WorkerSessionIdentity identity, string canonicalPath)
    {
        _configuredProjectPath = canonicalPath;
        _verifiedIdentity = new WorkerSessionIdentity
        {
            WorkerSessionId = identity.WorkerSessionId,
            SessionGeneration = identity.SessionGeneration,
            PortalProcessId = identity.PortalProcessId,
            ProjectPath = canonicalPath,
            Context = identity.Context?.DeepCopy(),
        };
        TransitionTo(ProjectBindingSnapshot.VerifiedState, invalidatedReason: null);
    }

    private void TransitionTo(string state, string? invalidatedReason)
    {
        _state = state;
        _invalidatedReason = invalidatedReason;
        _revision = checked(_revision + 1);
        _bindingId = Guid.NewGuid().ToString("N");
    }

    private ProjectBindingSnapshot SnapshotNoLock() =>
        new(
            _state,
            _bindingId,
            _revision,
            _verifiedIdentity?.ProjectPath ?? _configuredProjectPath,
            _verifiedIdentity?.WorkerSessionId,
            _verifiedIdentity is null ? null : _verifiedIdentity.SessionGeneration,
            _verifiedIdentity?.PortalProcessId,
            _invalidatedReason,
            _verifiedIdentity?.Context
        );

    private static bool TryValidateCompleteIdentity(
        WorkerSessionIdentity? identity,
        out string? canonicalPath,
        out string? error
    )
    {
        canonicalPath = null;
        error = null;
        if (
            identity is null
            || string.IsNullOrWhiteSpace(identity.WorkerSessionId)
            || identity.SessionGeneration < 0
            || identity.PortalProcessId is null
            || identity.PortalProcessId <= 0
        )
        {
            error =
                "The worker did not return a complete workerSessionId/sessionGeneration/portalProcessId identity.";
            return false;
        }

        canonicalPath = ProjectPathNormalization.Canonicalize(identity.ProjectPath);
        if (canonicalPath is null)
        {
            error = "The worker did not return a project path for the completed project operation.";
            return false;
        }

        var localEngineeringPath = identity.Context?.EngineeringProjectPath;
        var isLocalPath = string.Equals(
            WindowsPath.GetExtension(canonicalPath),
            ".amc21",
            StringComparison.OrdinalIgnoreCase
        );
        if (isLocalPath || identity.Context is not null)
        {
            if (
                !isLocalPath
                || identity.Context is null
                || !string.Equals(
                    identity.Context.ContainerKind,
                    ProjectContainerKinds.LocalSession,
                    StringComparison.Ordinal
                )
                || !IsSameProject(canonicalPath, localEngineeringPath ?? string.Empty)
                || identity.Context.Capabilities is null
                || identity.Context.Capabilities.Any(capability => capability is null)
                || !MultiuserSessionModes.All.Contains(identity.Context.SessionMode)
            )
            {
                error =
                    "The local-session identity did not include a matching typed engineering context.";
                return false;
            }

            var observation = identity.Context.ConnectionObservation;
            var unassociatedInitialUnknown =
                identity.Context.RemoteIdentity is null
                && observation?.State == ProjectServerConnectionStates.Unknown
                && observation.ObservationSource
                    is ProjectServerConnectionObservationSources.SessionBind
                        or ProjectServerConnectionObservationSources.SessionOpen
                && observation.PreviousState is null
                && !observation.Transition;
            if (
                observation is not null
                && !unassociatedInitialUnknown
                && !HasScopedRemoteSessionIdentity(identity.Context.RemoteIdentity)
            )
            {
                error =
                    "A local-session connection observation requires an exact scoped remote session identity.";
                return false;
            }

            var provenance = identity.Context.SessionContainerPath;
            if (
                (
                    identity.Context.OpenedByWorker
                    && (
                        provenance is null
                        || !string.Equals(
                            WindowsPath.GetExtension(provenance),
                            ".als21",
                            StringComparison.OrdinalIgnoreCase
                        )
                    )
                ) || (!identity.Context.OpenedByWorker && provenance is not null)
            )
            {
                error = "The local-session identity has inconsistent exact opener provenance.";
                return false;
            }
        }

        return true;
    }

    private static bool SameIdentity(
        WorkerSessionIdentity expected,
        WorkerSessionIdentity actual,
        string canonicalActualPath
    ) =>
        string.Equals(expected.WorkerSessionId, actual.WorkerSessionId, StringComparison.Ordinal)
        && expected.SessionGeneration == actual.SessionGeneration
        && expected.PortalProcessId == actual.PortalProcessId
        && IsSameProject(expected.ProjectPath!, canonicalActualPath)
        && string.Equals(
            expected.Context?.ContainerKind,
            actual.Context?.ContainerKind,
            StringComparison.Ordinal
        );

    /// <summary>Update passive facts without changing the verified binding epoch.</summary>
    private bool TryRefreshContext(ProjectContextInfo? observed, out string? error)
    {
        error = null;
        if (_verifiedIdentity?.Context is null || observed is null)
            return true;

        var current = _verifiedIdentity.Context;
        if (
            Conflicts(current.RemoteIdentity, observed.RemoteIdentity)
            || (
                current.SessionMode != MultiuserSessionModes.Unknown
                && observed.SessionMode != MultiuserSessionModes.Unknown
                && !string.Equals(
                    current.SessionMode,
                    observed.SessionMode,
                    StringComparison.Ordinal
                )
            )
            || (
                current.SessionContainerPath is not null
                && observed.SessionContainerPath is not null
                && !IsSameProject(current.SessionContainerPath, observed.SessionContainerPath)
            )
        )
        {
            // The owner tuple is still pinned, but endpoint observations cannot be trusted after
            // conflicting identity evidence. Leave prior identity facts for explicit resolution.
            current.ConnectionObservation = null;
            error =
                "The local-session context conflicts with previously verified identity evidence.";
            return false;
        }

        var merged = current.DeepCopy();
        if (merged.SessionMode == MultiuserSessionModes.Unknown)
            merged.SessionMode = observed.SessionMode;
        merged.Capabilities = observed.DeepCopy().Capabilities;
        if (merged.SessionContainerPath is null && observed.SessionContainerPath is not null)
            merged.SessionContainerPath = observed.SessionContainerPath;
        merged.OpenedByWorker |= observed.OpenedByWorker;

        if (observed.RemoteIdentity is not null)
        {
            if (merged.RemoteIdentity is null)
            {
                merged.RemoteIdentity = observed.DeepCopy().RemoteIdentity;
                merged.ConnectionObservation = null;
            }
            else
            {
                MergeRemoteIdentity(merged.RemoteIdentity, observed.RemoteIdentity);
            }
        }

        if (
            observed.ConnectionObservation is not null
            && (
                merged.ConnectionObservation is null
                || observed.ConnectionObservation.ObservedAt
                    >= merged.ConnectionObservation.ObservedAt
            )
        )
            merged.ConnectionObservation = observed.DeepCopy().ConnectionObservation;

        _verifiedIdentity.Context = merged;
        return true;
    }

    private static bool HasScopedRemoteSessionIdentity(MultiuserRemoteIdentity? remote) =>
        remote is not null
        && !string.IsNullOrWhiteSpace(remote.ServerAlias)
        && !string.IsNullOrWhiteSpace(remote.Host)
        && remote.Port is > 0 and <= 65535
        && remote.Group is not null
        && (
            remote.Group.IsRoot
                ? remote.Group.Name is null
                : !string.IsNullOrWhiteSpace(remote.Group.Name)
        )
        && !string.IsNullOrWhiteSpace(remote.ServerProjectName)
        && remote.LocalSessionId is >= 0;

    private static bool Conflicts(
        MultiuserRemoteIdentity? current,
        MultiuserRemoteIdentity? observed
    ) =>
        current is not null
        && observed is not null
        && (
            DifferentKnown(current.ServerAlias, observed.ServerAlias)
            || DifferentKnown(current.Host, observed.Host)
            || (
                current.Port is not null
                && observed.Port is not null
                && current.Port != observed.Port
            )
            || DifferentKnown(current.Protocol, observed.Protocol)
            || DifferentKnown(current.ServerProjectName, observed.ServerProjectName)
            || (
                current.LocalSessionId is not null
                && observed.LocalSessionId is not null
                && current.LocalSessionId != observed.LocalSessionId
            )
            || DifferentKnown(current.LocalSessionPath, observed.LocalSessionPath)
            || (
                current.Group is not null
                && observed.Group is not null
                && (
                    current.Group.IsRoot != observed.Group.IsRoot
                    || DifferentKnown(current.Group.Name, observed.Group.Name)
                )
            )
        );

    private static bool DifferentKnown(string? current, string? observed) =>
        !string.IsNullOrEmpty(current)
        && !string.IsNullOrEmpty(observed)
        && !string.Equals(current, observed, StringComparison.Ordinal);

    private static void MergeRemoteIdentity(
        MultiuserRemoteIdentity current,
        MultiuserRemoteIdentity observed
    )
    {
        if (string.IsNullOrEmpty(current.ServerAlias))
            current.ServerAlias = observed.ServerAlias;
        current.Host ??= observed.Host;
        current.Port ??= observed.Port;
        current.Protocol ??= observed.Protocol;
        current.ServerProjectName ??= observed.ServerProjectName;
        current.LocalSessionId ??= observed.LocalSessionId;
        current.LocalSessionPath ??= observed.LocalSessionPath;
        if (current.Group is null && observed.Group is not null)
            current.Group = new ProjectServerGroupIdentity
            {
                IsRoot = observed.Group.IsRoot,
                Name = observed.Group.Name,
            };
        else if (current.Group is not null && observed.Group is not null)
            current.Group.Name ??= observed.Group.Name;
    }

    private static bool IsSameProject(string boundProjectPath, string requestedProjectPath) =>
        string.Equals(
            ProjectPathNormalization.Canonicalize(boundProjectPath),
            ProjectPathNormalization.Canonicalize(requestedProjectPath),
            StringComparison.OrdinalIgnoreCase
        );

    private static string? Normalize(string? projectPath) =>
        string.IsNullOrWhiteSpace(projectPath) ? null : projectPath!.Trim();
}
