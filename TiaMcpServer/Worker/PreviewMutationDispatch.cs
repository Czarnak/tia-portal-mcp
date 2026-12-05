namespace TiaMcpServer.Worker;

/// <summary>Host-only check and send evidence for the first mutation of a reference apply.</summary>
internal sealed class PreviewMutationDispatch(
    Func<bool> canSend,
    Action mutationSendStarted,
    CancellationToken cancellationToken)
{
    private bool _mutationStarted;

    internal CancellationToken PreSendCancellation => _mutationStarted ? default : cancellationToken;

    internal void CheckBeforeSend()
    {
        if (_mutationStarted) return;
        cancellationToken.ThrowIfCancellationRequested();
        if (!canSend()) throw new PreviewDispatchRefusedException();
        cancellationToken.ThrowIfCancellationRequested();
    }

    internal void MarkSending()
    {
        if (_mutationStarted) return;
        _mutationStarted = true;
        mutationSendStarted();
    }
}

internal sealed class PreviewDispatchRefusedException : Exception { }
