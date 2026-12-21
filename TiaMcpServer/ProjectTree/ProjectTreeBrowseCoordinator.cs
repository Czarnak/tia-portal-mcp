using TiaMcpServer.Contracts.Project;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.Cursors;
using TiaMcpServer.Json;
using TiaMcpServer.Worker;

namespace TiaMcpServer.ProjectTree;

/// <summary>
/// Owns the public project-tree browse lifecycle: one worker observation creates an immutable
/// snapshot, while cursor continuations project only from the process-local cache.
/// </summary>
public sealed class ProjectTreeBrowseCoordinator
{
    private const int MaximumSnapshotChars = 4_000_000;

    private readonly ProjectTreeCursorCodec _cursorCodec;
    private readonly ProjectTreeSnapshotStore _store;
    private readonly ProjectTreePageProjector _projector;
    private readonly TimeProvider _timeProvider;
    private readonly Func<
        IReadOnlyList<ProjectTreeSelectorSegment>?,
        int?,
        bool,
        Task<ProjectTreeSnapshotCallResult>
    > _browseSnapshot;
    private readonly Func<ProjectBindingSnapshot> _captureBinding;

    internal ProjectTreeBrowseCoordinator(
        OpennessWorkerClient workerClient,
        ProjectTreeCursorCodec cursorCodec,
        ProjectTreeSnapshotStore store,
        ProjectTreePageProjector projector,
        TimeProvider timeProvider
    )
        : this(
            cursorCodec,
            store,
            projector,
            timeProvider,
            (startSelector, depth, includeChangeState) =>
                workerClient.BrowseProjectTreeV3SnapshotAsync(
                    startSelector: startSelector,
                    depth: depth,
                    includeChangeState: includeChangeState
                ),
            () => workerClient.BindingSnapshot
        )
    {
        ArgumentNullException.ThrowIfNull(workerClient);
    }

    internal ProjectTreeBrowseCoordinator(
        ProjectTreeCursorCodec cursorCodec,
        ProjectTreeSnapshotStore store,
        ProjectTreePageProjector projector,
        TimeProvider timeProvider,
        Func<
            IReadOnlyList<ProjectTreeSelectorSegment>?,
            int?,
            bool,
            Task<ProjectTreeSnapshotCallResult>
        > browseSnapshot,
        Func<ProjectBindingSnapshot> captureBinding
    )
    {
        _cursorCodec = cursorCodec ?? throw new ArgumentNullException(nameof(cursorCodec));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _projector = projector ?? throw new ArgumentNullException(nameof(projector));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _browseSnapshot = browseSnapshot ?? throw new ArgumentNullException(nameof(browseSnapshot));
        _captureBinding = captureBinding ?? throw new ArgumentNullException(nameof(captureBinding));
    }

    internal async Task<ProjectTreeRenderedResponse> BrowseAsync(
        ProjectTreeBrowseRequest request,
        CancellationToken cancellationToken = default
    ) => BoundResponse(await BrowseCoreAsync(request, cancellationToken).ConfigureAwait(false));

    private async Task<ProjectTreeRenderedResponse> BrowseCoreAsync(
        ProjectTreeBrowseRequest request,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            request.Validate();
            var pageSize = request.ResolvePageSize();
            return request.Cursor is null
                ? await BrowseInitialAsync(request, pageSize).ConfigureAwait(false)
                : BrowseContinuation(request, pageSize);
        }
        catch (ProjectTreeRequestException exception)
        {
            return Failure(exception.Category, exception.Message);
        }
        catch (ProjectTreeSelectionException exception)
        {
            return Failure(exception.Category, exception.Message);
        }
        catch (CursorException exception)
            when (exception.InnerException is AuthenticatedCursorSizeException size)
        {
            return Failure(
                WorkerFailureCategories.ResultMetadataTooLarge,
                $"The project-tree continuation cursor requires {size.CursorChars} characters and exceeds the {size.LimitChars}-character limit. "
                    + "Shorten the project path and start a new sequence, or narrow the request until it fits one terminal page."
            );
        }
        catch (CursorException exception)
        {
            return Failure(exception.Category, exception.Message);
        }
        catch (ProjectTreeProtocolException exception)
        {
            return Failure(exception.Category, exception.Message);
        }
    }

    private async Task<ProjectTreeRenderedResponse> BrowseInitialAsync(
        ProjectTreeBrowseRequest request,
        int pageSize
    )
    {
        ProjectTreeNodeTypes.Validate(request.StartSelector);
        var includeChangeState = request.IncludeChangeState ?? false;
        var call = await _browseSnapshot(request.StartSelector, request.Depth, includeChangeState)
            .ConfigureAwait(false);
        var worker = call.WorkerResult;
        if (!worker.Success)
        {
            return Failure(
                worker.FailureCategory ?? WorkerFailureCategories.WorkerOperationFailed,
                worker.Error ?? "The project-tree worker operation failed.",
                worker.Warnings
            );
        }

        var observation = ProjectTreeWorkerPayloadContract.Decode(
            worker,
            request.StartSelector,
            request.Depth
        );
        var query = new ProjectTreeQuery(
            observation.ResolvedProjectPath,
            observation.CanonicalStartSelector,
            observation.Depth,
            includeChangeState
        );
        var nodes = ProjectTreeFlattener.Flatten(observation.Roots);
        var content = new ProjectTreeSnapshotContent(query, nodes);
        var chars = CanonicalJson.Serialize(content).Length;
        if (chars > MaximumSnapshotChars)
        {
            return Failure(
                WorkerFailureCategories.SnapshotTooLarge,
                "The filtered project-tree snapshot exceeds the 4,000,000-character limit."
            );
        }

        var candidate = new ProjectTreeSnapshotCandidate(
            _store.CreateSnapshotId(),
            _timeProvider.GetUtcNow(),
            ProjectTreeBrowseRequest.CreateQueryHash(query),
            content,
            observation.Warnings.ToArray(),
            chars,
            call.HostBinding
        );
        return _store.ProjectInitial(
            candidate,
            view => _projector.Project(view, 0, pageSize),
            projection => projection.IsSuccess && projection.HasNextPage
        );
    }

    private ProjectTreeRenderedResponse BrowseContinuation(
        ProjectTreeBrowseRequest request,
        int pageSize
    )
    {
        var state = _cursorCodec.Decode(request.Cursor!);
        if (!state.HostBinding.Matches(_captureBinding()))
        {
            return Failure(
                WorkerFailureCategories.CursorBindingMismatch,
                "The project binding changed after this project-tree cursor was issued; start again without a cursor."
            );
        }

        var access = _store.Access(
            state.SnapshotId,
            snapshot =>
            {
                if (!string.Equals(state.QueryHash, snapshot.QueryHash, StringComparison.Ordinal))
                {
                    return Failure(
                        WorkerFailureCategories.CursorFilterMismatch,
                        "The cursor query does not match the cached snapshot."
                    );
                }

                var mismatch = request.ValidateRepeatedQuery(snapshot.Content.Query);
                if (mismatch is not null)
                {
                    return Failure(WorkerFailureCategories.CursorFilterMismatch, mismatch);
                }

                return _projector.Project(snapshot, state.Offset, pageSize);
            },
            projection => projection.IsSuccess
        );

        return access.Found
            ? access.Value!
            : Failure(
                WorkerFailureCategories.SnapshotUnavailable,
                "The project-tree snapshot is no longer available; start again without a cursor."
            );
    }

    private static ProjectTreeRenderedResponse BoundResponse(
        ProjectTreeRenderedResponse rendered
    ) =>
        rendered.CanonicalText.Length <= ProjectTreeContract.MaximumResponseChars
            ? rendered
            : Failure(
                WorkerFailureCategories.ResultMetadataTooLarge,
                "The project-tree response metadata exceeds the 60,000-character limit."
            );

    private static ProjectTreeRenderedResponse Failure(
        string category,
        string message,
        IReadOnlyList<string>? warnings = null
    )
    {
        var response = new BrowseProjectTreeResponse(
            ProjectTreeContract.Version,
            ProjectTreeStatuses.Failed,
            Result: null,
            new BrowseProjectTreeFailure(category, message),
            warnings?.ToArray() ?? Array.Empty<string>()
        );
        return new ProjectTreeRenderedResponse(
            response,
            CanonicalJson.Serialize(response),
            IsSuccess: false,
            HasNextPage: false
        );
    }
}
