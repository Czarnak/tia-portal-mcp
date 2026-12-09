using System.Text;
using System.Text.Json;
using ModelContextProtocol.Protocol;
using TiaMcpServer.Contracts.Project;
using TiaMcpServer.Contracts.Shared;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.Json;
using TiaMcpServer.Tools;
using TiaMcpServer.Worker;

namespace TiaMcpServer.Safety.Pipeline;

/// <summary>Restores a reference in the original tool invocation and owns the claim until it exits.</summary>
internal sealed class WritePreviewRequests(
    OpennessWorkerClient worker,
    WritePreviewStore store,
    IWriteAuditSink audit,
    TimeProvider time
) : IWritePreviewInvocation
{
    internal static readonly WriteToolError Unavailable = new(
        WorkerFailureCategories.ValidationError,
        "The preview reference is unavailable for this call. Run a fresh preview to obtain a new reference."
    );

    private static readonly AsyncLocal<Invocation?> Current = new();

    internal static Invocation? ForTool(string toolName) =>
        Current.Value is { } invocation && invocation.ToolName == toolName ? invocation : null;

    public async ValueTask<CallToolResult> InvokeAsync(
        string toolName,
        IReadOnlyDictionary<string, JsonElement> arguments,
        string? previewId,
        Func<
            IDictionary<string, JsonElement>,
            CancellationToken,
            ValueTask<CallToolResult>
        > invokeWrite,
        Func<WriteToolError, CallToolResult> rejectWrite,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        var previous = Current.Value;
        if (previewId is null)
        {
            Current.Value = new Invocation(this, toolName, CanonicalJson.ToElement(arguments));
            try
            {
                return await invokeWrite(
                        new Dictionary<string, JsonElement>(arguments, StringComparer.Ordinal),
                        cancellationToken
                    )
                    .ConfigureAwait(false);
            }
            finally
            {
                Current.Value = previous;
            }
        }

        var startedAt = time.GetUtcNow();
        var startTimestamp = time.GetTimestamp();
        var context = CaptureContext();
        var claim = store.TryClaim(previewId, toolName, context);
        if (claim is null)
        {
            var result = rejectWrite(Unavailable);
            var document = result.StructuredContent!.Value;
            var text = ((TextContentBlock)result.Content.Single()).Text;
            audit.Append(
                new WriteAuditRecord(
                    WriteAuditRecord.Kind,
                    WriteAuditRecord.CurrentVersion,
                    startedAt,
                    toolName,
                    document.GetProperty("contractVersion").GetString()!,
                    WriteAuditRecord.ModeName(worker.AccessPolicy.Mode),
                    new("none", "not_requested"),
                    context.Binding.ProjectPath,
                    WriteAuditBinding.From(context.Binding),
                    RequestedOperations: null,
                    WritePhases.Error,
                    text,
                    "sha256:" + ContentHashRules.Sha256Hex(text),
                    [],
                    [],
                    (long)Math.Ceiling(time.GetElapsedTime(startTimestamp).TotalMilliseconds)
                )
                {
                    PreviewReference = new(previewId, CanonicalJson.ToElement(arguments)),
                }
            );
            return result;
        }

        var invocation = new Invocation(this, toolName, default, claim, context.Binding);
        Current.Value = invocation;
        try
        {
            using var previewRequest = JsonDocument.Parse(claim.RequestUtf8.AsMemory());
            var restored = previewRequest
                .RootElement.EnumerateObject()
                .ToDictionary(
                    member => member.Name,
                    member => member.Value,
                    StringComparer.Ordinal
                );
            restored.Remove("dryRun");
            invocation.RecordRestoration(
                CanonicalJson.ToElement(arguments),
                CanonicalJson.ToElement(restored)
            );

            return await worker
                .RunWithPreviewDispatchCheckAsync(
                    invocation.CanDispatch,
                    invocation.MutationPossible,
                    cancellationToken,
                    () => invokeWrite(restored, cancellationToken).AsTask()
                )
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            invocation.RecordCancellation();
            throw;
        }
        finally
        {
            Current.Value = previous;
            store.Complete(claim, invocation.Disposition, CaptureContext());
        }
    }

    private WritePreviewContext CaptureContext() =>
        new(worker.BindingSnapshot, worker.PreviewRuntimeEpoch);

    internal sealed class Invocation(
        WritePreviewRequests requests,
        string toolName,
        JsonElement previewArguments,
        WritePreviewStore.Claim? claim = null,
        ProjectBindingSnapshot? originalBinding = null
    )
    {
        private WritePreviewContext? _previewContext;
        private WriteAuditPreviewReference? _auditReference;
        private bool _mutationPossible;

        internal string ToolName { get; } = toolName;

        internal ProjectBindingSnapshot? OriginalBinding { get; } = originalBinding;

        internal WritePreviewDisposition Disposition { get; private set; } =
            WritePreviewDisposition.Retire;

        internal WriteAuditPreviewReference? AuditReference => _auditReference;

        internal bool CanDispatch() => claim is not null && requests.CanDispatch(claim);

        internal void CapturePreviewContext(ProjectBindingSnapshot binding)
        {
            if (claim is null)
            {
                var context = requests.CaptureContext();
                if (context.Binding.SameBinding(binding))
                    _previewContext = context;
            }
        }

        internal WritePreviewStore.Reservation? TryReserve() =>
            _previewContext is { } context
                ? requests.TryReserve(ToolName, previewArguments, context)
                : null;

        internal bool TryPublish(WritePreviewStore.Reservation reservation)
        {
            if (!requests.TryPublish(reservation))
                return false;

            _auditReference = new(reservation.Id, previewArguments);
            return true;
        }

        internal void Release(WritePreviewStore.Reservation reservation) =>
            requests.Release(reservation);

        internal void RecordRestoration(
            JsonElement invocationArguments,
            JsonElement restoredArguments
        ) =>
            _auditReference = new(claim!.Id, invocationArguments)
            {
                RestoredArguments = restoredArguments,
            };

        internal void MutationPossible()
        {
            _mutationPossible = true;
            Disposition = WritePreviewDisposition.Retire;
        }

        internal void ObserveResult(WorkerCallResult result, bool? mayHaveMutated)
        {
            if (
                claim is not null
                && (
                    result.Success
                    || result.DispatchState != WorkerDispatchState.NotSent
                    || mayHaveMutated == true
                )
            )
                MutationPossible();
        }

        internal void RecordCancellation()
        {
            if (!_mutationPossible)
                Disposition = WritePreviewDisposition.UnchangedDeclineOrCancel;
        }

        internal void RecordOutcome(bool success, bool declinedOrCancelled)
        {
            if (claim is not null)
            {
                Disposition =
                    success || _mutationPossible ? WritePreviewDisposition.Retire
                    : declinedOrCancelled ? WritePreviewDisposition.UnchangedDeclineOrCancel
                    : WritePreviewDisposition.NoChangeFailure;
            }
        }
    }

    private bool CanDispatch(WritePreviewStore.Claim claim) =>
        store.CanDispatch(claim, CaptureContext());

    private WritePreviewStore.Reservation? TryReserve(
        string toolName,
        JsonElement arguments,
        WritePreviewContext context
    ) =>
        context.SameContext(CaptureContext())
            ? store.TryReserve(toolName, Encoding.UTF8.GetBytes(arguments.GetRawText()), context)
            : null;

    private bool TryPublish(WritePreviewStore.Reservation reservation) =>
        store.TryPublish(reservation, CaptureContext());

    private void Release(WritePreviewStore.Reservation reservation) => store.Release(reservation);
}
