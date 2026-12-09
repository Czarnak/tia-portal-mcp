using TiaMcpServer.Contracts.Safety;

namespace TiaMcpServer.Worker;

/// <summary>Host-only check and send evidence for the first mutation of a reference apply.</summary>
internal sealed class PreviewMutationDispatch(
    Func<bool> canSend,
    Action mutationSendStarted,
    CancellationToken cancellationToken
)
{
    private bool _mutationStarted;

    // Lifecycle access also covers read-only probes and verification. Only real writes
    // can start the mutation attempt or satisfy the first-send expiry/context check.
    internal static bool IsMutationRequest(string method) =>
        OperationPolicyCatalog.GetCapability(method) == OperationCapability.ProjectMutation
        || method
            is "open_project"
                or "create_project"
                or "save_project"
                or "save_project_as"
                or "archive_project"
                or "close_project";

    internal CancellationToken PreSendCancellation =>
        _mutationStarted ? default : cancellationToken;

    internal void CheckBeforeSend()
    {
        if (_mutationStarted)
            return;
        cancellationToken.ThrowIfCancellationRequested();
        if (!canSend())
            throw new PreviewDispatchRefusedException();
        cancellationToken.ThrowIfCancellationRequested();
    }

    internal void MarkSending()
    {
        if (_mutationStarted)
            return;
        _mutationStarted = true;
        mutationSendStarted();
    }
}

internal sealed class PreviewDispatchRefusedException : Exception { }
